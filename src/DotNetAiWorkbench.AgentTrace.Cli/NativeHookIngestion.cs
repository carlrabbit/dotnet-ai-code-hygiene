using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>Malformed supported input or a recorder failure. The CLI reports it on stderr and exits 1; it never blocks the runtime.</summary>
internal sealed class HookIngestException(string message) : Exception(message);

/// <summary>
/// The result of one accepted payload: whether an event was appended, and an optional sanitized warning for the operator
/// (for example unusable capture settings). A quiet skip is not recorded and carries no warning.
/// </summary>
internal readonly record struct HookIngestOutcome(bool Recorded, string? Warning);

/// <summary>Documented native hook vocabulary shared by the Claude Code and Codex registrations.</summary>
internal static class NativeHooks
{
    public const string Claude = "claude";
    public const string Codex = "codex";
    public const int HookTimeoutSeconds = 5;

    private static readonly string[] SharedEvents = [
        "SessionStart",
        "SessionEnd",
        "SubagentStart",
        "SubagentStop",
        "Stop",
        "PreToolUse",
        "PostToolUse",
        "PreCompact",
        "PostCompact"
    ];

    public static bool IsSupported(string source) => source is Claude or Codex;

    /// <summary>Events registered for a runtime. PostToolUseFailure is a documented Claude Code event only.</summary>
    public static IReadOnlyList<string> Events(string source) =>
        source == Claude ? [.. SharedEvents, "PostToolUseFailure"] : SharedEvents;

    public static string Command(string source) => "agenttrace ingest " + source;
}

/// <summary>Turns one documented native hook payload into at most one normalized AgentTrace event.</summary>
internal static class NativeHookRecorder
{
    private static readonly string[] IgnoredIdentities = [
        ".agenttrace/",
        "/.agenttrace/",
        ".agenttrace/sessions/",
        "/.agenttrace/sessions/",
        "**/.agenttrace/"
    ];

    /// <summary>
    /// The one-line sanitized stderr form of a warning. Hooks never print to stdout, so this is the only non-empty output on success.
    /// </summary>
    public static string WarningLine(string source, string warning) => $"AgentTrace ingest {source}: {warning}";

    /// <summary>
    /// Records one payload. Identity is always provider-native: the session is <c>provider:native session_id</c> and the actor adds
    /// <c>:agent_id</c> when the payload names a subagent. No inherited AgentTrace variable is read. Command capture follows the
    /// operator-local policy for the payload's Git root; <paramref name="settingsPath"/> is null for the installed default.
    /// Quiet skips (unsupported event, no repository, unadopted repository) return Recorded = false.
    /// </summary>
    public static HookIngestOutcome Ingest(
        string source,
        string payloadText,
        string? settingsPath = null
    )
    {
        JsonObject payload = ParsePayload(payloadText);
        string eventName = RequiredString(payload, "hook_event_name");

        if (!NativeHooks.Events(source).Contains(eventName, StringComparer.Ordinal))
        {
            return new HookIngestOutcome(false, null);
        }

        string nativeSession = RequiredString(payload, "session_id");
        string? cwd = OptionalString(payload, "cwd");
        string? observedRoot = UsableCwd(cwd) ? FindGitRoot(cwd!) : null;
        bool isStart = eventName == "SessionStart";
        SessionRoute? route = AgentTraceSettings.ReadRoute(source, nativeSession, settingsPath);
        RepositoryPolicy? initialPolicy = null;

        if (route is null)
        {
            if (!isStart || observedRoot is null || !IsAdopted(observedRoot, settingsPath))
            {
                return new HookIngestOutcome(false, null);
            }
            initialPolicy = ReadPolicy(observedRoot, settingsPath);
            route = AgentTraceSettings.Bind(source, nativeSession, observedRoot, initialPolicy, settingsPath);
        }

        string root = route.Root;
        if (!Directory.Exists(root))
        {
            throw new HookIngestException("the original session repository is unavailable; restore it and its configuration.");
        }
        if (!IsAdopted(root, settingsPath))
        {
            throw new HookIngestException("the original session repository is no longer adopted; restore its AgentTrace configuration before resuming.");
        }
        RepositoryPolicy policy = initialPolicy is not null
            && PathComparer.Equals(Canonical(root), Canonical(observedRoot!))
                ? initialPolicy
                : ReadPolicy(root, settingsPath);
        if (!AgentTraceSettings.SameDestination(route, policy))
        {
            throw new HookIngestException("the session destination changed; restore the original storage mapping or start a new session.");
        }

        string session = $"{source}:{nativeSession}";
        string? agentId = OptionalString(payload, "agent_id");
        string actor = agentId is null ? session : $"{session}:{agentId}";
        string boundStorePath = route.StorePath; // Preserve the original normalized spelling used by M0053 cursor identity.
        ResolvedTrace resolved = new(root, route.Provider, boundStorePath, route.Identifier, policy.CaptureMode, AgentTraceSettings.ResolveSettingsPath(settingsPath));
        bool cwdOutside = observedRoot is null ? UsableCwd(cwd) && Directory.Exists(cwd) : !PathComparer.Equals(Canonical(observedRoot), Canonical(root));

        TraceEvent? item = Translate(
            source,
            eventName,
            payload,
            nativeSession,
            agentId,
            session,
            actor,
            policy.CaptureMode == CommandCaptureMode.Full,
            cwdOutside
        );

        bool usageBoundary = eventName is "SessionStart"
            or "SubagentStart"
            or "Stop"
            or "SubagentStop"
            or "PreCompact"
            or "PostCompact"
            or "SessionEnd";

        if (item is null && !usageBoundary)
        {
            return new HookIngestOutcome(false, null);
        }

        TraceService service = new(resolved);

        if (item is not null)
        {
            service.RecordHookEvent(item);
        }

        try
        {
            TokenUsageCollector.Collect(source, eventName, payload, root, session, actor, service);
        }
        catch (Exception)
        {
        // Usage capture is opportunistic; the lifecycle/operation event above remains recorded and the host hook stays quiet.
        }

        return new HookIngestOutcome(true, null);
    }

    private static RepositoryPolicy ReadPolicy(string root, string? settingsPath)
    {
        try { return AgentTraceSettings.ReadRepository(root, settingsPath); }
        catch (TraceException ex) { throw new HookIngestException(ex.Message); }
    }

    private static bool UsableCwd(string? cwd) => !string.IsNullOrWhiteSpace(cwd) && Path.IsPathFullyQualified(cwd) && Directory.Exists(cwd);

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static string Canonical(string path)
    { string full = Path.GetFullPath(path); string trim = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); return trim.Length == 0 ? full : trim; }

    private static TraceEvent? Translate(
        string source,
        string eventName,
        JsonObject payload,
        string nativeSession,
        string? agentId,
        string session,
        string actor,
        bool capture,
        bool cwdOutside
    )
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        TraceEvent Base(string type) => new()
        {
            Session = session,
            Actor = actor,
            Type = type,
            TimestampUtc = now,
            Source = source,
            CwdOutsideSessionRoot = cwdOutside ? true : null
        };

        switch (eventName)
        {
            case "SessionStart":
            case "SubagentStart":
                return Base("start");
            case "SessionEnd":
            case "SubagentStop":
                return Base("stop");
            case "Stop":
                // Stop is a usage flush trigger; it is not a session lifecycle stop.
                return null;
            case "PreCompact":
                return Base("operation-start") with
                {
                    Kind = "compaction",
                    Name = "context",
                    InvocationId = Scope(nativeSession, agentId)
                };
            case "PostCompact":
                return Base("operation-end") with
                {
                    Kind = "compaction",
                    Name = "context",
                    InvocationId = Scope(nativeSession, agentId),
                    Status = "complete"
                };
            case "PreToolUse":
            case "PostToolUse":
            case "PostToolUseFailure":
                break;
            default:
                return null;
        }

        string toolName = RequiredString(payload, "tool_name");
        string? toolUseId = OptionalString(payload, "tool_use_id");
        string? invocation = toolUseId is null ? null : Invocation(nativeSession, agentId, toolUseId);
        string? command = ShellCommand(source, toolName, payload["tool_input"] as JsonObject);

        if (command is not null && IsDirectAgentTraceInvocation(command))
        {
            // The agent's own bookkeeping through the CLI is not product work; every shell edge skips it before fingerprinting.
            return null;
        }

        if (eventName == "PreToolUse")
        {
            return command is null
                ? Base("operation-start") with
                {
                    Kind = OperationKind(toolName),
                    Name = toolName,
                    InvocationId = invocation
                }
                : Base("command-start") with
                {
                    InvocationId = invocation,
                    CommandText = capture
                        ? command
                        : null,
                    CommandFingerprint = CommandFingerprint.Compute(command),
                    Sensitive = !capture
                };
        }

        // Claude PostToolUse reports observed completion; Codex PostToolUse reports that a result arrived. Failures carry an interrupt flag.
        string status = eventName == "PostToolUseFailure"
            ? (IsTrue(payload, "is_interrupt")
                ? "interrupted"
                : "failed")
            : (source == NativeHooks.Claude
                ? "complete"
                : "observed-result");

        return command is null
            ? Base("operation-end") with
            {
                Kind = OperationKind(toolName),
                Name = toolName,
                InvocationId = invocation,
                Status = status
            }
            : Base("command-end") with
            {
                InvocationId = invocation,
                CommandFingerprint = CommandFingerprint.Compute(command),
                Sensitive = !capture,
                Status = status
            };
    }

    /// <summary>Shell text is taken only from a string tool_input.command of a shell tool; anything else is a generic tool operation.</summary>
    private static string? ShellCommand(
        string source,
        string toolName,
        JsonObject? toolInput
    )
    {
        bool shell = toolName == "Bash"
            || (source == NativeHooks.Claude && toolName == "PowerShell");

        if (!shell || toolInput is null)
        {
            return null;
        }

        string? text = OptionalRaw(toolInput, "command");

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>
    /// Recognizes only a straightforward direct invocation of the AgentTrace executable: an optional leading PowerShell call operator,
    /// then a bare or quoted executable name, or a fully qualified path ending in agenttrace/agenttrace.exe. Any compound, redirected,
    /// piped, substituted or multi-line text is ambiguous and stays observed. Arguments are never inspected.
    /// </summary>
    private static bool IsDirectAgentTraceInvocation(string command)
    {
        string text = command.Trim();

        if (text.StartsWith('&'))
        {
            if (text.Length < 2 || !char.IsWhiteSpace(text[1]))
            {
                return false;
            }

            text = text[1..].TrimStart();
        }

        if (text.Length == 0
            || text.IndexOfAny([';', '&', '|', '<', '>', '`', '\n', '\r']) >= 0
            || text.Contains("$(", StringComparison.Ordinal))
        {
            return false;
        }

        string executable;

        if (text[0] is '"' or '\'')
        {
            int close = text.IndexOf(text[0], 1);

            if (close < 0
                || (close + 1 < text.Length && !char.IsWhiteSpace(text[close + 1])))
            {
                return false;
            }

            executable = text[1..close];
        }
        else
        {
            int space = text.IndexOfAny([' ', '\t']);

            executable = space < 0 ? text : text[..space];
        }

        return IsAgentTraceExecutable(executable);
    }

    private static bool IsAgentTraceExecutable(string executable)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        string name = executable.Split(['\\', '/']).Last();
        bool named = name.Equals("agenttrace", comparison) || name.Equals("agenttrace.exe", comparison);

        return named
            && (executable == name || Path.IsPathFullyQualified(executable));
    }

    private static string OperationKind(string toolName) => toolName switch
    {
        "Read" => "file-read",
        "Edit"
            or "Write"
            or "MultiEdit" => "file-edit",
        "apply_patch" => "file-patch",
        _ when toolName.StartsWith("mcp__", StringComparison.Ordinal) => "mcp",
        _ => "tool"
    };

    private static string Invocation(
        string nativeSession,
        string? agentId,
        string toolUseId
    )
        => JsonSerializer.Serialize(new[] { nativeSession, agentId ?? "", toolUseId }, TraceJsonContext.Default.StringArray);

    private static string Scope(string nativeSession, string? agentId) =>
        JsonSerializer.Serialize(new[] { nativeSession, agentId ?? "" }, TraceJsonContext.Default.StringArray);

    private static JsonObject ParsePayload(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject ?? throw new HookIngestException(
                "payload must be one JSON object on stdin."
            );
        }
        catch (JsonException)
        {
            throw new HookIngestException("payload is not valid JSON.");
        }
    }

    private static string RequiredString(JsonObject payload, string name)
        => OptionalString(payload, name) ?? throw new HookIngestException(
            $"payload field '{name}' is missing or is not a nonempty string."
        );

    private static string? OptionalString(JsonObject payload, string name)
    {
        string? text = OptionalRaw(payload, name);

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? OptionalRaw(JsonObject payload, string name)
        =>
            payload.TryGetPropertyValue(name, out JsonNode? node)
                && node is JsonValue value
                && value.TryGetValue(out string? text)
                ? text
                : null;

    private static bool IsTrue(JsonObject payload, string name)
        =>
            payload.TryGetPropertyValue(name, out JsonNode? node)
                && node is JsonValue value
                && value.TryGetValue(out bool flag)
                && flag;

    /// <summary>Nearest ancestor of the payload cwd holding a .git directory or worktree .git file; the recorder's own directory is never consulted.</summary>
    private static string? FindGitRoot(string cwd)
    {
        DirectoryInfo? directory = new(cwd);

        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ".git"))
                || File.Exists(Path.Combine(directory.FullName, ".git")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }

    /// <summary>A repository is adopted by a valid root .agenttrace.json or a root .gitignore entry that covers the default store.</summary>
    internal static bool IsAdopted(string root, string? settingsPath = null)
    {
        if (File.Exists(Path.Combine(root, ".agenttrace.json")))
        {
            return true;
        }

        string ignore = Path.Combine(root, ".gitignore");

        return File.Exists(ignore)
            && File.ReadLines(ignore).Any(line => IgnoredIdentities.Contains(line.Trim(), StringComparer.Ordinal));
    }
}
