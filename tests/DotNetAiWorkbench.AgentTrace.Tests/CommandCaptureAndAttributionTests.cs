using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAiWorkbench.AgentTrace.Tests;

/// <summary>
/// Operator-local command-capture policy, automatic native attribution across concurrent sessions and subagents in one
/// SQLite sink, and the report selectors. Every test runs the real CLI in disposable Git fixtures with an explicit disposable
/// settings path; no actual operator settings, runtime configuration or trace database is read or written.
/// </summary>
public sealed class CommandCaptureTests
{
    [Test]
    public async Task ObsoleteOperatorCaptureCommandIsRemovedAndConfigShowReadsRepositoryPolicy()
    {
        using var fx = new HookFixture();
        string repo = fx.NewRepo("policy-app");
        string settings = Path.Combine(fx.Root, "absent-directory", "agenttrace-settings.json");
        File.WriteAllText(Path.Combine(repo, ".agenttrace.json"), """{"schemaVersion":2,"storage":{"provider":"jsonl"},"capture":{"commandCapture":"full"}}""");

        ProcessResult show = await fx.Cli(repo, "config", "show", "--repo", repo, "--settings", settings);
        await Assert.That(show.ExitCode).IsEqualTo(0);
        await Assert.That(show.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
        await Assert.That(File.Exists(settings)).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(fx.Root, "absent-directory"))).IsFalse();

        ProcessResult obsolete = await fx.Cli(repo, "config", "capture", "--repo", repo, "--settings", settings);
        await Assert.That(obsolete.ExitCode).IsNotEqualTo(0);
    }

    [Test]
    public async Task CapturePolicyIsSourceLocalPerWorktreeAndDoesNotUseRootPrefixMatching()
    {
        using var fx = new HookFixture();
        string app = fx.NewRepo("app");
        string similar = fx.NewRepo("app-tools");
        string worktree = Path.Combine(fx.Root, "app-worktree");
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: C:/example/.git/worktrees/app-worktree\n");
        File.WriteAllText(Path.Combine(worktree, ".gitignore"), ".agenttrace/\n");
        string settings = Path.Combine(fx.Root, "roots-settings.json");
        File.WriteAllText(Path.Combine(app, ".agenttrace.json"), """{"schemaVersion":2,"storage":{"provider":"jsonl"},"capture":{"commandCapture":"full"}}""");
        File.WriteAllText(Path.Combine(worktree, ".agenttrace.json"), """{"schemaVersion":2,"storage":{"provider":"jsonl"},"capture":{"commandCapture":"full"}}""");

        ProcessResult appShow = await fx.Cli(app, "config", "show", "--repo", app, "--settings", settings);
        await Assert.That(appShow.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
        ProcessResult similarShow = await fx.Cli(similar, "config", "show", "--repo", similar, "--settings", settings);
        await Assert.That(similarShow.Stdout.Contains("command capture: fingerprint", StringComparison.Ordinal)).IsTrue();

        if (OperatingSystem.IsWindows())
        {
            ProcessResult caseVariant = await fx.Cli(app, "config", "show", "--repo", app.ToUpperInvariant(), "--settings", settings);
            await Assert.That(caseVariant.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
        }

        ProcessResult stillApp = await fx.Cli(app, "config", "show", "--repo", app, "--settings", settings);
        await Assert.That(stillApp.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();

        ProcessResult worktreeShow = await fx.Cli(worktree, "config", "show", "--repo", worktree, "--settings", settings);
        await Assert.That(worktreeShow.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
        ProcessResult worktreeAfter = await fx.Cli(worktree, "config", "show", "--repo", worktree, "--settings", settings);
        await Assert.That(worktreeAfter.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task InvalidRepositoryAndCentralConfigurationFailClosedWithoutCreatingFallbackStores()
    {
        using var fx = new HookFixture();
        string settings = Path.Combine(fx.Root, "failclosed-settings.json");
        string[] invalidDocuments = [
            "{not json",
            """{"schemaVersion":1,"storageLocations":{}}""",
            """{"schemaVersion":2,"storageLocations":{"bad/name":"C:/trace.db"}}"""
        ];
        for (int i = 0; i < invalidDocuments.Length; i++)
        {
            string repo = fx.NewRepo("failclosed-app-" + i, gitignore: null);
            File.WriteAllText(Path.Combine(repo, ".agenttrace.json"), """{"schemaVersion":2,"storage":{"provider":"sqlite","identifier":"development"}}""");
            string document = invalidDocuments[i];
            File.WriteAllText(settings, document);
            ProcessResult set = await fx.Cli(fx.Root, "config", "storage", "set", "development", Path.Combine(fx.Root, "trace.db"), "--settings", settings);
            await Assert.That(set.ExitCode).IsNotEqualTo(0);
            await Assert.That(File.ReadAllText(settings)).IsEqualTo(document);
            ProcessResult ingest = await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", repo), repo, null, settings);
            await Assert.That(ingest.ExitCode).IsEqualTo(1);
            await Assert.That(ingest.Stdout).IsEqualTo("");
            await Assert.That(Directory.Exists(Path.Combine(repo, ".agenttrace"))).IsFalse();
            await Assert.That(File.ReadAllText(settings)).IsEqualTo(document);
        }
    }

    [Test]
    public async Task TrustedSourceConfigurationEnablesFullCaptureAndStaleEnvironmentHasNoEffect()
    {
        using var fx = new HookFixture();
        string repo = fx.NewRepo("no-env-app");
        File.WriteAllText(Path.Combine(repo, ".agenttrace.json"), """{"schemaVersion":2,"storage":{"provider":"jsonl"},"capture":{"commandCapture":"full"}}""");
        string settings = fx.SettingsFile("empty-settings.json");
        var stale = new Dictionary<string, string?> { ["AGENTTRACE_CAPTURE_COMMANDS"] = "1" };
        await Assert.That((await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", repo), repo, stale, settings)).ExitCode).IsEqualTo(0);
        JsonObject payload = HookFixture.Payload("claude", "preBashOk", repo);
        payload["tool_input"]!.AsObject()["command"] = "echo SOURCE-FULL-COMMAND";
        ProcessResult result = await fx.Ingest("claude", payload, repo, stale, settings);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(fx.ReadStore(repo).Contains("SOURCE-FULL-COMMAND", StringComparison.Ordinal)).IsTrue();
    }
}

public sealed class M0054ConfigurationTests
{
    [Test]
    public async Task NamedStorageAdministrationAndShowAreNonDestructiveUntilARecordOpensTheStore()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("configured-sqlite", gitignore: null);
        string settings = Path.Combine(fx.Root, "settings", "agenttrace-settings.json");
        string database = Path.Combine(fx.Root, "operator", "development.db");
        ProcessResult set = await fx.Cli(fx.Root, "config", "storage", "set", "development", database, "--settings", settings);
        await Assert.That(set.ExitCode).IsEqualTo(0);
        File.WriteAllText(Path.Combine(repo, ".agenttrace.json"), """{"schemaVersion":2,"storage":{"provider":"sqlite","identifier":"development"},"capture":{"commandCapture":"fingerprint"}}""");

        ProcessResult show = await fx.Cli(fx.Root, "config", "show", "--repo", repo, "--settings", settings);
        await Assert.That(show.ExitCode).IsEqualTo(0);
        await Assert.That(show.Stdout.Contains(database, StringComparison.OrdinalIgnoreCase)).IsTrue();
        await Assert.That(File.Exists(database)).IsFalse();

        ProcessResult record = await fx.Cli(repo, "start", "--session", "cfg-session", "--repo", repo, "--settings", settings);
        await Assert.That(record.ExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(database)).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(repo, ".agenttrace"))).IsFalse();

        ProcessResult listed = await fx.Cli(fx.Root, "config", "storage", "list", "--settings", settings);
        await Assert.That(listed.Stdout.Contains("development:", StringComparison.Ordinal)).IsTrue();
        ProcessResult removed = await fx.Cli(fx.Root, "config", "storage", "remove", "development", "--settings", settings);
        await Assert.That(removed.ExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(database)).IsTrue();
    }

    [Test]
    public async Task ManualAndNativeCommandCaptureShareSourcePolicyAndSensitiveCanOnlyReduceCapture()
    {
        using HookFixture fx = new();
        string full = fx.NewRepo("full-policy");
        File.WriteAllText(Path.Combine(full, ".agenttrace.json"), """{"schemaVersion":2,"storage":{"provider":"jsonl"},"capture":{"commandCapture":"full"}}""");

        await Assert.That((await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", full), full)).ExitCode).IsEqualTo(0);
        JsonObject native = HookFixture.Payload("claude", "preBashOk", full);
        native["tool_input"]!.AsObject()["command"] = "echo FULL-POLICY";
        await Assert.That((await fx.Ingest("claude", native, full)).ExitCode).IsEqualTo(0);
        await Assert.That((await fx.Cli(full, "command", "start", "--session", "manual-full", "--command", "echo MANUAL-FULL")).ExitCode).IsEqualTo(0);
        await Assert.That((await fx.Cli(full, "command", "start", "--session", "manual-sensitive", "--command", "echo SENSITIVE-FULL", "--sensitive")).ExitCode).IsEqualTo(0);

        using JsonDocument nativeExport = await fx.Export(full, "claude:claude-sess-1");
        JsonElement nativeStart = nativeExport.RootElement.GetProperty("events")[1];
        await Assert.That(nativeStart.GetProperty("commandText").GetString()).IsEqualTo("echo FULL-POLICY");
        await Assert.That(nativeStart.GetProperty("sensitive").GetBoolean()).IsFalse();
        string store = fx.ReadStore(full);
        await Assert.That(store.Contains("echo MANUAL-FULL", StringComparison.Ordinal)).IsTrue();
        await Assert.That(store.Contains("echo SENSITIVE-FULL", StringComparison.Ordinal)).IsFalse();

        string fingerprint = fx.NewRepo("fingerprint-policy");
        await Assert.That((await fx.Cli(fingerprint, "command", "start", "--session", "manual-default", "--command", "echo DEFAULT-FINGERPRINT")).ExitCode).IsEqualTo(0);
        string defaultStore = fx.ReadStore(fingerprint);
        await Assert.That(defaultStore.Contains("DEFAULT-FINGERPRINT", StringComparison.Ordinal)).IsFalse();
        using JsonDocument fingerprintExport = await fx.Export(fingerprint, "manual-default");
        JsonElement manualStart = fingerprintExport.RootElement.GetProperty("events")[0];
        await Assert.That(manualStart.GetProperty("sensitive").GetBoolean()).IsTrue();
        await Assert.That(manualStart.TryGetProperty("commandText", out _)).IsFalse();
    }
}

/// <summary>Concurrent native sessions, a subagent and manual records in one SQLite sink, with exact per-session pairing and report selection.</summary>
public sealed class NativeAttributionTests
{
    private const string FirstClaude = "claude:claude-sess-1";
    private const string SecondClaude = "claude:claude-sess-2";
    private const string Codex = "codex:codex-thread-1";
    private const string Subagent = "claude:claude-sess-1:agent-abc123";

    [Test]
    public async Task ConcurrentSessionsAndSubagentsAttributeAutomaticallyWithIdenticalToolIdsAndCommands()
    {
        using var fx = new HookFixture();
        string repo = fx.NewRepo("concurrent-app", gitignore: null);
        fx.ConfigureSqlite(repo, "shared", Path.Combine(fx.Root, "trace.db"));
        var stale = new Dictionary<string, string?> { ["AGENTTRACE_SESSION"] = "shared", ["AGENTTRACE_ACTOR"] = "one" };
        const string command = "dotnet build";

        JsonObject start1 = HookFixture.Payload("claude", "sessionStart", repo);
        JsonObject start2 = HookFixture.Payload("claude", "sessionStart", repo);
        start2["session_id"] = "claude-sess-2";
        JsonObject codexStart = HookFixture.Payload("codex", "sessionStart", repo);

        // Interleaved arrival: the two Claude sessions and the Codex session reuse the same tool-use ID and command text.
        (string Source, JsonObject Payload)[] arrivals =
        [
            ("claude", start1),
            ("claude", start2),
            ("codex", codexStart),
            ("claude", Edge("claude", "claude-sess-1", "PreToolUse", command, "toolu_shared", repo)),
            ("claude", Edge("claude", "claude-sess-2", "PreToolUse", command, "toolu_shared", repo)),
            ("codex", Edge("codex", "codex-thread-1", "PreToolUse", command, "toolu_shared", repo)),
            ("claude", Edge("claude", "claude-sess-2", "PostToolUse", command, "toolu_shared", repo)),
            ("claude", Edge("claude", "claude-sess-1", "PreToolUse", "dotnet test", "toolu_subagent", repo, "agent-abc123")),
            ("claude", Edge("claude", "claude-sess-1", "PostToolUse", "dotnet test", "toolu_subagent", repo, "agent-abc123")),
            ("claude", Edge("claude", "claude-sess-1", "PostToolUse", command, "toolu_shared", repo)),
            ("codex", Edge("codex", "codex-thread-1", "PostToolUse", command, "toolu_shared", repo)),
        ];
        foreach ((string source, JsonObject payload) in arrivals)
        {
            ProcessResult result = await fx.Ingest(source, payload, repo, stale);
            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.Stdout).IsEqualTo("");
        }

        ProcessResult manualStart = await fx.Cli(repo, "command", "start", "--session", FirstClaude, "--actor", "manual-a", "--command", command);
        ProcessResult manualEnd = await fx.Cli(repo, "command", "end", "--session", FirstClaude, "--actor", "manual-a", "--command", command, "--exit-code", "0");
        await Assert.That(manualStart.ExitCode).IsEqualTo(0);
        await Assert.That(manualEnd.ExitCode).IsEqualTo(0);

        ProcessResult sessions = await fx.Cli(repo, "sessions", "--repo", repo);
        await Assert.That(sessions.ExitCode).IsEqualTo(0);
        string[] keys = sessions.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\t')[0]).ToArray();
        await Assert.That(keys.Length).IsEqualTo(3);
        await Assert.That(keys.Contains(FirstClaude)).IsTrue();
        await Assert.That(keys.Contains(SecondClaude)).IsTrue();
        await Assert.That(keys.Contains(Codex)).IsTrue();

        using JsonDocument first = await fx.Export(repo, FirstClaude);
        JsonElement firstEvents = first.RootElement.GetProperty("events");
        await Assert.That(firstEvents.EnumerateArray().Any(e => e.GetProperty("actor").GetString() == Subagent)).IsTrue();
        JsonElement firstCommands = first.RootElement.GetProperty("derived").GetProperty("commands");
        await Assert.That(firstCommands.GetArrayLength()).IsEqualTo(3);
        await Assert.That(first.RootElement.GetProperty("derived").GetProperty("unmatchedCommandStarts").GetArrayLength()).IsEqualTo(0);
        await Assert.That(first.RootElement.GetProperty("derived").GetProperty("unmatchedCommandEnds").GetArrayLength()).IsEqualTo(0);

        using JsonDocument second = await fx.Export(repo, SecondClaude);
        JsonElement secondCommands = second.RootElement.GetProperty("derived").GetProperty("commands");
        await Assert.That(secondCommands.GetArrayLength()).IsEqualTo(1);
        await Assert.That(second.RootElement.GetProperty("events").GetArrayLength()).IsEqualTo(3);
        await Assert.That(second.RootElement.GetProperty("events")[1].GetProperty("actor").GetString()).IsEqualTo(SecondClaude);

        using JsonDocument codex = await fx.Export(repo, Codex);
        await Assert.That(codex.RootElement.GetProperty("derived").GetProperty("commands").GetArrayLength()).IsEqualTo(1);
        await Assert.That(codex.RootElement.GetProperty("events")[1].GetProperty("source").GetString()).IsEqualTo("codex");

        ProcessResult combined = await fx.Cli(repo, "report", "--all", "--repo", repo);
        await Assert.That(combined.ExitCode).IsEqualTo(0);
        ProcessResult sessionsJson = await fx.Cli(repo, "report", "sessions", "--all", "--format", "json", "--repo", repo);
        await Assert.That(sessionsJson.ExitCode).IsEqualTo(0);
        var sessionRows = ReportTables.Rows(sessionsJson.Stdout, "sessions");
        await Assert.That(sessionRows.Count).IsEqualTo(3);
        await Assert.That(sessionRows.Any(row => row["session"] == FirstClaude)).IsTrue();
        await Assert.That(sessionRows.Any(row => row["session"] == SecondClaude && row["events"] == "3")).IsTrue();
        await Assert.That(sessionRows.Any(row => row["session"] == Codex)).IsTrue();
        await Assert.That(combined.Stdout.Contains("never spanning independent sessions", StringComparison.Ordinal)).IsTrue();

        ProcessResult subagentReport = await fx.Cli(repo, "report", "timeline", "--session", FirstClaude, "--actor", Subagent, "--format", "json", "--repo", repo);
        await Assert.That(subagentReport.ExitCode).IsEqualTo(0);
        var subagentRows = ReportTables.Rows(subagentReport.Stdout, "timeline");
        await Assert.That(subagentRows.All(row => row["actor"] == Subagent)).IsTrue();
        await Assert.That(subagentRows.Count(row => row["family"] == "command" && row["entry"] == "matched")).IsEqualTo(1);

        ProcessResult manualFree = await fx.Cli(repo, "report", "--session", FirstClaude, "--actor", "manual-a", "--repo", repo);
        await Assert.That(manualFree.ExitCode).IsEqualTo(0);
        await Assert.That(manualFree.Stdout.Contains("actor=manual-a", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task ReportSelectionErrorsAreExplicitAndEmptyStoresAreReportedClearly()
    {
        using var fx = new HookFixture();
        string repo = fx.NewRepo("selection-app");
        await Assert.That((await fx.Cli(repo, "command", "start", "--session", "manual-only", "--actor", "a", "--command", "dotnet build")).ExitCode).IsEqualTo(0);

        ProcessResult neither = await fx.Cli(repo, "report", "--repo", repo);
        await Assert.That(neither.ExitCode).IsEqualTo(0);
        await Assert.That(neither.Stdout.Contains("Sessions selected: 1", StringComparison.Ordinal)).IsTrue();

        ProcessResult both = await fx.Cli(repo, "report", "--all", "--session", "manual-only", "--repo", repo);
        await Assert.That(both.ExitCode).IsNotEqualTo(0);
        await Assert.That(both.Stderr.Contains("accepts only one of --session, --last or --all", StringComparison.Ordinal)).IsTrue();

        ProcessResult actorAlone = await fx.Cli(repo, "report", "--all", "--actor", "a", "--repo", repo);
        await Assert.That(actorAlone.ExitCode).IsEqualTo(0);
        await Assert.That(actorAlone.Stdout.Contains("actor=a", StringComparison.Ordinal)).IsTrue();

        ProcessResult absentSession = await fx.Cli(repo, "report", "--session", "missing", "--repo", repo);
        await Assert.That(absentSession.ExitCode).IsEqualTo(0);
        await Assert.That(absentSession.Stdout.Contains("Sessions selected: 0", StringComparison.Ordinal)).IsTrue();

        ProcessResult absentActor = await fx.Cli(repo, "report", "--session", "manual-only", "--actor", "nobody", "--repo", repo);
        await Assert.That(absentActor.ExitCode).IsEqualTo(0);
        await Assert.That(absentActor.Stdout.Contains("actor=nobody", StringComparison.Ordinal)).IsTrue();

        string empty = fx.NewRepo("empty-app");
        ProcessResult emptyAll = await fx.Cli(empty, "report", "--all", "--repo", empty);
        await Assert.That(emptyAll.ExitCode).IsEqualTo(0);
        await Assert.That(emptyAll.Stdout.Contains("No recorded events matched the selection", StringComparison.Ordinal)).IsTrue();

        ProcessResult export = await fx.Cli(repo, "export", "--session", "manual-only", "--repo", repo);
        await Assert.That(export.ExitCode).IsEqualTo(0);
        using JsonDocument document = JsonDocument.Parse(export.Stdout);
        await Assert.That(document.RootElement.GetProperty("schemaVersion").GetInt32()).IsEqualTo(1);
    }

    private static JsonObject Edge(string provider, string nativeSession, string eventName, string command, string toolUseId, string repo, string? agentId = null)
    {
        JsonObject payload = HookFixture.Payload(provider, provider == "claude" ? "preBashOk" : "preShell", repo);
        payload["session_id"] = nativeSession;
        payload["hook_event_name"] = eventName;
        payload["tool_input"]!.AsObject()["command"] = command;
        payload["tool_use_id"] = toolUseId;
        if (agentId is not null)
        {
            payload["agent_id"] = agentId;
        }

        return payload;
    }
}
