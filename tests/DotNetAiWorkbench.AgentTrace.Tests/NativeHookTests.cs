using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotNetAiWorkbench.AgentTrace;

namespace DotNetAiWorkbench.AgentTrace.Tests;

/// <summary>Deterministic documented-payload tests. They run the actual CLI over stdin in disposable Git fixtures; no runtime is launched.</summary>
public sealed class NativeHookTests
{
    [Test]
    public async Task ClaudeLifecycleShellOperationsAndCompactionAreObservedWithExactOutcomes()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("claude-app");

        string[] order = [
            "sessionStart",
            "preBashOk",
            "postBashOk",
            "preBashFail",
            "postBashFailure",
            "preRead",
            "postRead",
            "preMcp",
            "preCompact",
            "postCompact",
            "subagentStart",
            "subagentStop",
            "preUserPrompt",
            "sessionEnd"
        ];

        foreach (string name in order)
        {
            ProcessResult result = await fx.Ingest("claude", HookFixture.Payload("claude", name, repo), repo);

            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.Stdout).IsEqualTo("");
        }

        using JsonDocument export = await fx.Export(repo, "claude:claude-sess-1");
        JsonElement root = export.RootElement;
        JsonElement events = root.GetProperty("events");

        await Assert.That(events.GetArrayLength()).IsEqualTo(13);

        for (int i = 0; i < events.GetArrayLength(); i++)
        {
            await Assert.That(events[i].GetProperty("source").GetString()).IsEqualTo("claude");
            await Assert.That(events[i].TryGetProperty("exitCode", out _)).IsFalse();
        }

        await Assert.That(events[0].GetProperty("type").GetString()).IsEqualTo("start");
        await Assert.That(events[0].GetProperty("actor").GetString()).IsEqualTo("claude:claude-sess-1");
        await Assert.That(events[1].GetProperty("type").GetString()).IsEqualTo("command-start");
        await Assert.That(events[1].GetProperty("sensitive").GetBoolean()).IsTrue();
        await Assert.That(events[1].TryGetProperty("commandText", out _)).IsFalse();
        await Assert.That(events[2].GetProperty("type").GetString()).IsEqualTo("command-end");
        await Assert.That(events[2].GetProperty("status").GetString()).IsEqualTo("complete");

        await Assert.That(events[2].GetProperty("commandFingerprint").GetString()).IsEqualTo(
            CommandFingerprint.Compute("dotnet build")
        );

        await Assert.That(events[4].GetProperty("status").GetString()).IsEqualTo("failed");
        await Assert.That(events[5].GetProperty("kind").GetString()).IsEqualTo("file-read");
        await Assert.That(events[5].GetProperty("name").GetString()).IsEqualTo("Read");
        await Assert.That(events[7].GetProperty("kind").GetString()).IsEqualTo("mcp");
        await Assert.That(events[8].GetProperty("kind").GetString()).IsEqualTo("compaction");
        await Assert.That(events[9].GetProperty("status").GetString()).IsEqualTo("complete");
        await Assert.That(events[10].GetProperty("actor").GetString()).IsEqualTo("claude:claude-sess-1:agent-abc123");
        await Assert.That(events[11].GetProperty("type").GetString()).IsEqualTo("stop");
        await Assert.That(events[12].GetProperty("type").GetString()).IsEqualTo("stop");

        JsonElement derived = root.GetProperty("derived");
        JsonElement commands = derived.GetProperty("commands");

        await Assert.That(commands.GetArrayLength()).IsEqualTo(2);
        await Assert.That(commands[0].GetProperty("startIndex").GetInt32()).IsEqualTo(1);
        await Assert.That(commands[0].GetProperty("endIndex").GetInt32()).IsEqualTo(2);
        await Assert.That(commands[1].GetProperty("startIndex").GetInt32()).IsEqualTo(3);
        await Assert.That(commands[1].GetProperty("endIndex").GetInt32()).IsEqualTo(4);

        JsonElement operations = derived.GetProperty("operations");

        await Assert.That(operations.GetArrayLength()).IsEqualTo(2);
        await Assert.That(operations[0].GetProperty("startIndex").GetInt32()).IsEqualTo(5);
        await Assert.That(operations[1].GetProperty("startIndex").GetInt32()).IsEqualTo(8);
        await Assert.That(derived.GetProperty("unmatchedOperationStarts").GetArrayLength()).IsEqualTo(1);
        await Assert.That(derived.GetProperty("unmatchedOperationStarts")[0].GetInt32()).IsEqualTo(7);

        string raw = root.GetRawText();

        foreach (string secret in new[] {
            "SENTINEL-ERROR-TEXT",
            "SENTINEL-FILE-CONTENT",
            "SENTINEL-MCP-ARGUMENT",
            "SENTINEL-COMPACT-SUMMARY",
            "SENTINEL-ASSISTANT-MESSAGE",
            "SENTINEL-PROMPT-TEXT",
            "/example/.claude",
            "dotnet test"
        })
        {
            await Assert.That(raw.Contains(secret, StringComparison.Ordinal)).IsFalse();
        }
    }

    [Test]
    public async Task CodexShellAndPatchUseObservedResultsWithoutExitCodes()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-app");

        string[] order = [
            "sessionStart",
            "preShell",
            "postShell",
            "prePatch",
            "postPatch",
            "preCompact",
            "postCompact",
            "postToolUseFailureUnsupported"
        ];

        foreach (string name in order)
        {
            ProcessResult result = await fx.Ingest("codex", HookFixture.Payload("codex", name, repo), repo);

            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.Stdout).IsEqualTo("");
        }

        using JsonDocument export = await fx.Export(repo, "codex:codex-thread-1");
        JsonElement root = export.RootElement;
        JsonElement events = root.GetProperty("events");

        await Assert.That(events.GetArrayLength()).IsEqualTo(7);
        await Assert.That(events[0].GetProperty("actor").GetString()).IsEqualTo("codex:codex-thread-1");
        await Assert.That(events[2].GetProperty("type").GetString()).IsEqualTo("command-end");
        await Assert.That(events[2].GetProperty("status").GetString()).IsEqualTo("observed-result");
        await Assert.That(events[3].GetProperty("kind").GetString()).IsEqualTo("file-patch");
        await Assert.That(events[3].GetProperty("name").GetString()).IsEqualTo("apply_patch");
        await Assert.That(events[4].GetProperty("status").GetString()).IsEqualTo("observed-result");
        await Assert.That(events[5].GetProperty("kind").GetString()).IsEqualTo("compaction");
        await Assert.That(events[6].GetProperty("status").GetString()).IsEqualTo("complete");

        JsonElement derived = root.GetProperty("derived");

        await Assert.That(derived.GetProperty("commands").GetArrayLength()).IsEqualTo(1);
        await Assert.That(derived.GetProperty("operations").GetArrayLength()).IsEqualTo(2);
        await Assert.That(derived.GetProperty("unmatchedOperationStarts").GetArrayLength()).IsEqualTo(0);

        string raw = root.GetRawText();

        foreach (string secret in new[] {
            "SENTINEL-SHELL-OUTPUT",
            "SENTINEL-PATCH-TEXT",
            "SENTINEL-FAILURE-TEXT",
            "git status"
        })
        {
            await Assert.That(raw.Contains(secret, StringComparison.Ordinal)).IsFalse();
        }
    }

    [Test]
    public async Task NativeSessionStaysWithItsFirstAdoptedRootAcrossCwdChangesAndProcessBoundaries()
    {
        using HookFixture fx = new();
        string origin = fx.NewRepo("route-origin");
        string observed = fx.NewRepo("route-observed");
        string settings = fx.SettingsFile("route-settings.json");

        JsonObject start = HookFixture.Payload("codex", "sessionStart", origin);
        ProcessResult started = await fx.Ingest("codex", start, origin, settings: settings);
        await Assert.That(started.ExitCode).IsEqualTo(0);
        await Assert.That(started.Stdout).IsEqualTo("");

        JsonObject pre = HookFixture.Payload("codex", "preShell", origin);
        await Assert.That((await fx.Ingest("codex", pre, origin, settings: settings)).ExitCode).IsEqualTo(0);
        JsonObject post = HookFixture.Payload("codex", "postShell", observed);
        await Assert.That((await fx.Ingest("codex", post, observed, settings: settings)).ExitCode).IsEqualTo(0);
        JsonObject end = (JsonObject)start.DeepClone();
        end["hook_event_name"] = "SessionEnd";
        end["cwd"] = observed;
        end.Remove("cwd");
        await Assert.That((await fx.Ingest("codex", end, observed, settings: settings)).ExitCode).IsEqualTo(0);

        JsonObject unknown = HookFixture.Payload("codex", "preShell", observed);
        unknown["session_id"] = "unknown-route-session";
        ProcessResult skipped = await fx.Ingest("codex", unknown, observed, settings: settings);
        await Assert.That(skipped.ExitCode).IsEqualTo(0);
        await Assert.That(skipped.Stdout).IsEqualTo("");
        await Assert.That(skipped.Stderr).IsEqualTo("");

        using JsonDocument exported = await fx.Export(origin, "codex:codex-thread-1");
        JsonElement events = exported.RootElement.GetProperty("events");
        await Assert.That(events.GetArrayLength()).IsEqualTo(4);
        await Assert.That(events[2].GetProperty("cwdOutsideSessionRoot").GetBoolean()).IsTrue();
        await Assert.That(events[2].TryGetProperty("cwd", out _)).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(observed, ".agenttrace"))).IsFalse();

        ProcessResult sql = await fx.Cli(origin, "sql", "SELECT cwd_outside_session_root FROM events WHERE type='command-end'", "--format", "json", "--repo", origin);
        await Assert.That(sql.ExitCode).IsEqualTo(0);
        await Assert.That(ReportTables.Rows(sql.Stdout, "result-1").Single()["cwd_outside_session_root"]).IsEqualTo("1");
    }

    [Test]
    public async Task SessionDestinationChangesAreRefusedUntilRestoredWhileCapturePolicyReloads()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("route-mapping");
        string original = Path.Combine(fx.Root, "original.db");
        string replacement = Path.Combine(fx.Root, "replacement.db");
        string settings = fx.ConfigureSqlite(repo, "shared", original);

        JsonObject start = HookFixture.Payload("claude", "sessionStart", repo);
        start["session_id"] = "pinned-mapping-session";
        await Assert.That((await fx.Ingest("claude", start, repo, settings: settings)).ExitCode).IsEqualTo(0);

        ProcessResult remap = await fx.Cli(fx.Root, "config", "storage", "set", "shared", replacement);
        await Assert.That(remap.ExitCode).IsEqualTo(0);
        JsonObject pre = HookFixture.Payload("claude", "preBashOk", repo);
        pre["session_id"] = "pinned-mapping-session";
        ProcessResult refused = await fx.Ingest("claude", pre, repo, settings: settings);
        await Assert.That(refused.ExitCode).IsEqualTo(1);
        await Assert.That(File.Exists(replacement)).IsFalse();

        ProcessResult restore = await fx.Cli(fx.Root, "config", "storage", "set", "shared", original);
        await Assert.That(restore.ExitCode).IsEqualTo(0);
        File.WriteAllText(
            Path.Combine(repo, ".agenttrace.json"),
            """{"schemaVersion":2,"storage":{"provider":"sqlite","identifier":"shared"},"capture":{"commandCapture":"full"}}"""
        );
        pre["tool_input"]!.AsObject()["command"] = "echo POLICY-RELOADED";
        ProcessResult recorded = await fx.Ingest("claude", pre, repo, settings: settings);
        await Assert.That(recorded.ExitCode).IsEqualTo(0);

        using JsonDocument exported = await fx.Export(repo, "claude:pinned-mapping-session");
        JsonElement events = exported.RootElement.GetProperty("events");
        await Assert.That(events.GetArrayLength()).IsEqualTo(2);
        await Assert.That(events[1].GetProperty("commandText").GetString()).IsEqualTo("echo POLICY-RELOADED");
        await Assert.That(File.Exists(original)).IsTrue();
    }

    [Test]
    public async Task RouteSchemaAndKeyAreValidatedAndBindingContentionIsBounded()
    {
        using HookFixture fx = new();
        string origin = fx.NewRepo("route-version-origin");
        string other = fx.NewRepo("route-version-other");
        string route = AgentTraceSettings.RouteFile("codex", "route-version-session", fx.SettingsPath);
        JsonObject start = HookFixture.Payload("codex", "sessionStart", origin);
        start["session_id"] = "route-version-session";
        await Assert.That((await fx.Ingest("codex", start, origin, settings: fx.SettingsPath)).ExitCode).IsEqualTo(0);

        JsonObject stored = JsonNode.Parse(await File.ReadAllTextAsync(route))!.AsObject();
        await Assert.That(stored["schemaVersion"]!.GetValue<int>()).IsEqualTo(1);
        byte[] validRoute = await File.ReadAllBytesAsync(route);
        stored["schemaVersion"] = 2;
        await File.WriteAllTextAsync(route, stored.ToJsonString());
        byte[] corruptRoute = await File.ReadAllBytesAsync(route);

        JsonObject callback = HookFixture.Payload("codex", "preShell", other);
        callback["session_id"] = "route-version-session";
        ProcessResult rejected = await fx.Ingest("codex", callback, other, settings: fx.SettingsPath);
        await Assert.That(rejected.ExitCode).IsEqualTo(1);
        await Assert.That(rejected.Stderr).Contains("session route metadata is invalid");
        await Assert.That(rejected.Stderr).DoesNotContain(origin);
        await Assert.That(await File.ReadAllBytesAsync(route)).IsEquivalentTo(corruptRoute);
        await Assert.That(Directory.Exists(Path.Combine(other, ".agenttrace"))).IsFalse();

        stored["schemaVersion"] = 1;
        stored["nativeSession"] = "different-key";
        await File.WriteAllTextAsync(route, stored.ToJsonString());
        ProcessResult wrongKey = await fx.Ingest("codex", callback, other, settings: fx.SettingsPath);
        await Assert.That(wrongKey.ExitCode).IsEqualTo(1);
        await Assert.That(wrongKey.Stderr).Contains("session route metadata is invalid");
        await File.WriteAllBytesAsync(route, validRoute);
        stored = JsonNode.Parse(await File.ReadAllTextAsync(route))!.AsObject();
        stored.Remove("storePath");
        await File.WriteAllTextAsync(route, stored.ToJsonString());
        ProcessResult missingRequired = await fx.Ingest("codex", callback, other, settings: fx.SettingsPath);
        await Assert.That(missingRequired.ExitCode).IsEqualTo(1);
        await Assert.That(missingRequired.Stderr).Contains("session route metadata");

        await File.WriteAllBytesAsync(route, validRoute);
        stored = JsonNode.Parse(await File.ReadAllTextAsync(route))!.AsObject();
        stored.Remove("schemaVersion");
        await File.WriteAllTextAsync(route, stored.ToJsonString());
        ProcessResult missingVersion = await fx.Ingest("codex", callback, other, settings: fx.SettingsPath);
        await Assert.That(missingVersion.ExitCode).IsEqualTo(1);
        await Assert.That(missingVersion.Stderr).Contains("session route metadata");

        string contendedSession = "route-lock-contention";
        string contendedRoute = AgentTraceSettings.RouteFile("codex", contendedSession, fx.SettingsPath);
        Directory.CreateDirectory(AgentTraceSettings.RoutesDirectory(fx.SettingsPath));
        string originLog = Directory.EnumerateFiles(Path.Combine(origin, ".agenttrace", "sessions"), "*.jsonl").Single();
        byte[] originBytes = await File.ReadAllBytesAsync(originLog);
        using FileStream held = new(contendedRoute + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        JsonObject independentStart = HookFixture.Payload("codex", "sessionStart", other);
        independentStart["session_id"] = "independent-route-key";
        ProcessResult independent = await fx.Ingest("codex", independentStart, other, settings: fx.SettingsPath);
        await Assert.That(independent.ExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(AgentTraceSettings.RouteFile("codex", "independent-route-key", fx.SettingsPath))).IsTrue();

        JsonObject contendedStart = HookFixture.Payload("codex", "sessionStart", origin);
        contendedStart["session_id"] = contendedSession;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        ProcessResult busy = await fx.Ingest("codex", contendedStart, origin, settings: fx.SettingsPath);
        timer.Stop();
        await Assert.That(busy.ExitCode).IsEqualTo(1);
        await Assert.That(busy.Stderr).Contains("session route is busy; retry on a later callback");
        await Assert.That(timer.Elapsed < TimeSpan.FromSeconds(5)).IsTrue();
        await Assert.That(File.Exists(contendedRoute)).IsFalse();
        await Assert.That(await File.ReadAllBytesAsync(originLog)).IsEquivalentTo(originBytes);
        using JsonDocument independentEvents = await fx.Export(other, "codex:independent-route-key");
        await Assert.That(independentEvents.RootElement.GetProperty("events").GetArrayLength()).IsEqualTo(1);
    }

    [Test]
    public async Task ConcurrentSessionStartsKeepOneAtomicProviderSessionBinding()
    {
        using HookFixture fx = new();
        string firstRoot = fx.NewRepo("same-key-first-root");
        string secondRoot = fx.NewRepo("same-key-second-root");
        const string nativeSession = "same-key-race";
        JsonObject firstPayload = HookFixture.Payload("codex", "sessionStart", firstRoot);
        JsonObject secondPayload = HookFixture.Payload("codex", "sessionStart", secondRoot);
        firstPayload["session_id"] = nativeSession;
        secondPayload["session_id"] = nativeSession;

        ProcessResult[] starts = await Task.WhenAll(
            fx.Ingest("codex", firstPayload, firstRoot, settings: fx.SettingsPath),
            fx.Ingest("codex", secondPayload, secondRoot, settings: fx.SettingsPath)
        );
        await Assert.That(starts.Select(result => result.ExitCode)).IsEquivalentTo([0, 0]);

        string routePath = AgentTraceSettings.RouteFile("codex", nativeSession, fx.SettingsPath);
        JsonObject route = JsonNode.Parse(await File.ReadAllTextAsync(routePath))!.AsObject();
        string boundRoot = route["root"]!.GetValue<string>();
        await Assert.That(boundRoot == firstRoot || boundRoot == secondRoot).IsTrue();
        string otherRoot = boundRoot == firstRoot ? secondRoot : firstRoot;
        using JsonDocument exported = await fx.Export(boundRoot, "codex:" + nativeSession);
        JsonElement events = exported.RootElement.GetProperty("events");
        await Assert.That(events.GetArrayLength()).IsEqualTo(2);
        await Assert.That(events.EnumerateArray().Count(item => item.TryGetProperty("cwdOutsideSessionRoot", out JsonElement mismatch) && mismatch.GetBoolean())).IsEqualTo(1);
        await Assert.That(Directory.Exists(Path.Combine(otherRoot, ".agenttrace"))).IsFalse();
    }

    [Test]
    public async Task ConcurrentIdenticalCommandsPairByNativeInvocationNotArrivalOrder()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("ordering-app");
        await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", repo), repo);
        JsonObject preA = HookFixture.Payload("claude", "preBashOk", repo);

        preA["tool_use_id"] = "toolu_a";

        JsonObject preB = HookFixture.Payload("claude", "preBashOk", repo);

        preB["tool_use_id"] = "toolu_b";

        JsonObject postB = HookFixture.Payload("claude", "postBashOk", repo);

        postB["tool_use_id"] = "toolu_b";

        JsonObject postA = HookFixture.Payload("claude", "postBashOk", repo);

        postA["tool_use_id"] = "toolu_a";

        JsonObject preNoId = HookFixture.Payload("claude", "preBashOk", repo);

        preNoId.Remove("tool_use_id");

        JsonObject postNoId = HookFixture.Payload("claude", "postBashOk", repo);

        postNoId.Remove("tool_use_id");

        foreach (JsonObject payload in new[] { preA, preB, postB, postA, preNoId, postNoId })
        {
            ProcessResult result = await fx.Ingest("claude", payload, repo);

            await Assert.That(result.ExitCode).IsEqualTo(0);
        }

        using JsonDocument export = await fx.Export(repo, "claude:claude-sess-1");
        JsonElement derived = export.RootElement.GetProperty("derived");
        JsonElement commands = derived.GetProperty("commands");

        await Assert.That(commands.GetArrayLength()).IsEqualTo(2);
        await Assert.That(commands[0].GetProperty("startIndex").GetInt32()).IsEqualTo(1);
        await Assert.That(commands[0].GetProperty("endIndex").GetInt32()).IsEqualTo(4);
        await Assert.That(commands[1].GetProperty("startIndex").GetInt32()).IsEqualTo(2);
        await Assert.That(commands[1].GetProperty("endIndex").GetInt32()).IsEqualTo(3);
        await Assert.That(commands[0].GetProperty("ambiguous").GetBoolean()).IsFalse();
        await Assert.That(commands[1].GetProperty("ambiguous").GetBoolean()).IsFalse();
        await Assert.That(derived.GetProperty("unmatchedCommandStarts")[0].GetInt32()).IsEqualTo(5);
        await Assert.That(derived.GetProperty("unmatchedCommandEnds")[0].GetInt32()).IsEqualTo(6);
    }

    [Test]
    public async Task DefaultCaptureKeepsSecretsOutAndExplicitCaptureExposesOnlyCommandStartText()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("capture-app");
        JsonObject pre = HookFixture.Payload("claude", "preBashOk", repo);

        pre["transcript_path"] = "/example/SENTINEL-TRANSCRIPT-PATH";
        pre["tool_input"]!.AsObject()["command"] = "echo SENTINEL-COMMAND-TEXT";

        JsonObject post = HookFixture.Payload("claude", "postBashOk", repo);

        post["tool_input"]!.AsObject()["command"] = "echo SENTINEL-COMMAND-TEXT";
        post["tool_response"] = new JsonObject { ["stdout"] = "SENTINEL-RESPONSE-TEXT" };

        // Default repository: stale inherited capture variables are ignored, so only the fingerprint is stored.
        string defaultRepo = fx.NewRepo("capture-default");

        Dictionary<string, string?> staleEnv = new()
        { ["AGENTTRACE_CAPTURE_COMMANDS"] = "1", ["AGENTTRACE_SESSION"] = "stale-session" };

        string defaultSettings = fx.SettingsFile("absent-settings.json");
        await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", defaultRepo), defaultRepo, staleEnv, defaultSettings);

        JsonObject defaultPre = HookFixture.Payload("claude", "preBashOk", defaultRepo);

        defaultPre["tool_input"]!.AsObject()["command"] = "echo SENTINEL-COMMAND-TEXT";

        JsonObject defaultPost = HookFixture.Payload("claude", "postBashOk", defaultRepo);

        defaultPost["tool_input"]!.AsObject()["command"] = "echo SENTINEL-COMMAND-TEXT";
        defaultPost["tool_response"] = new JsonObject { ["stdout"] = "SENTINEL-RESPONSE-TEXT" };

        await Assert.That(
            (await fx.Ingest("claude", defaultPre, defaultRepo, staleEnv, defaultSettings)).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Ingest("claude", defaultPost, defaultRepo, staleEnv, defaultSettings)).ExitCode
        ).IsEqualTo(
            0
        );

        // Operator-authorized repository: the same payloads store the command text on the command start only.
        string capturedRepo = fx.NewRepo("capture-explicit");
        JsonObject capturedPre = HookFixture.Payload("claude", "preBashOk", capturedRepo);

        capturedPre["tool_input"]!.AsObject()["command"] = "echo SENTINEL-COMMAND-TEXT";

        JsonObject capturedPost = HookFixture.Payload("claude", "postBashOk", capturedRepo);

        capturedPost["tool_input"]!.AsObject()["command"] = "echo SENTINEL-COMMAND-TEXT";
        capturedPost["tool_response"] = new JsonObject { ["stdout"] = "SENTINEL-RESPONSE-TEXT" };

        string settings = fx.SettingsFile("full-settings.json", (capturedRepo, "full"));
        await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", capturedRepo), capturedRepo, staleEnv, settings);

        await Assert.That((await fx.Ingest("claude", capturedPre, capturedRepo, staleEnv, settings)).ExitCode).IsEqualTo(
            0
        );

        ProcessResult second = await fx.Ingest("claude", capturedPost, capturedRepo, staleEnv, settings);

        await Assert.That(second.ExitCode).IsEqualTo(0);
        await Assert.That(second.Stdout).IsEqualTo("");

        string store = fx.ReadStore(defaultRepo) + fx.ReadStore(capturedRepo);

        await Assert.That(CountOccurrences(store, "SENTINEL-COMMAND-TEXT")).IsEqualTo(1);
        await Assert.That(store.Contains("SENTINEL-RESPONSE-TEXT", StringComparison.Ordinal)).IsFalse();
        await Assert.That(store.Contains("SENTINEL-TRANSCRIPT-PATH", StringComparison.Ordinal)).IsFalse();

        using JsonDocument defaults = await fx.Export(defaultRepo, "claude:claude-sess-1");
        JsonElement defaultStart = defaults.RootElement.GetProperty("events")[1];

        await Assert.That(defaultStart.GetProperty("sensitive").GetBoolean()).IsTrue();
        await Assert.That(defaultStart.TryGetProperty("commandText", out _)).IsFalse();
        await Assert.That(defaults.RootElement.GetRawText().Contains("echo", StringComparison.Ordinal)).IsFalse();

        using JsonDocument captured = await fx.Export(capturedRepo, "claude:claude-sess-1");
        JsonElement capturedStart = captured.RootElement.GetProperty("events")[1];

        await Assert.That(capturedStart.GetProperty("commandText").GetString()).IsEqualTo("echo SENTINEL-COMMAND-TEXT");
        await Assert.That(capturedStart.GetProperty("sensitive").GetBoolean()).IsFalse();
        await Assert.That(captured.RootElement.GetProperty("events")[2].TryGetProperty("commandText", out _)).IsFalse();
    }

    [Test]
    public async Task RoutingUsesPayloadCwdAdoptionAndWorktreeRootsAndHonorsExplicitKeys()
    {
        using HookFixture fx = new();

        string plain = Path.Combine(fx.Root, "plain");

        Directory.CreateDirectory(plain);

        ProcessResult outside = await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", plain), fx.Root);

        await Assert.That(outside.ExitCode).IsEqualTo(0);
        await Assert.That(outside.Stdout).IsEqualTo("");
        await Assert.That(Directory.Exists(Path.Combine(plain, ".agenttrace"))).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(fx.Root, ".agenttrace"))).IsFalse();

        string unadopted = fx.NewRepo("unadopted", gitignore: null);

        ProcessResult skipped = await fx.Ingest(
            "claude",
            HookFixture.Payload("claude", "sessionStart", unadopted),
            fx.Root
        );

        await Assert.That(skipped.ExitCode).IsEqualTo(0);
        await Assert.That(Directory.Exists(Path.Combine(unadopted, ".agenttrace"))).IsFalse();

        string adopted = fx.NewRepo("adopted");
        string subdirectory = Path.Combine(adopted, "src", "deep");

        Directory.CreateDirectory(subdirectory);

        ProcessResult recorded = await fx.Ingest(
            "claude",
            HookFixture.Payload("claude", "sessionStart", subdirectory),
            fx.Root
        );

        await Assert.That(recorded.ExitCode).IsEqualTo(0);
        await Assert.That(Directory.Exists(Path.Combine(adopted, ".agenttrace", "sessions"))).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(subdirectory, ".agenttrace"))).IsFalse();

        string worktree = Path.Combine(fx.Root, "linked-worktree");

        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: C:/example/.git/worktrees/linked\n");
        File.WriteAllText(Path.Combine(worktree, ".gitignore"), ".agenttrace/\n");

        JsonObject linkedPayload = HookFixture.Payload("claude", "sessionStart", worktree);
        linkedPayload["session_id"] = "worktree-session";

        ProcessResult linked = await fx.Ingest(
            "claude",
            linkedPayload,
            fx.Root
        );

        await Assert.That(linked.ExitCode).IsEqualTo(0);
        await Assert.That(Directory.Exists(Path.Combine(worktree, ".agenttrace", "sessions"))).IsTrue();

        string configured = fx.NewRepo("configured", gitignore: null);

        File.WriteAllText(
            Path.Combine(configured, ".agenttrace.json"),
            """{"schemaVersion":2,"storage":{"provider":"jsonl","path":"custom-store"}}"""
        );

        JsonObject configuredStartPayload = HookFixture.Payload("claude", "sessionStart", configured);
        configuredStartPayload["session_id"] = "configured-session";

        // Stale inherited AgentTrace identity variables are ignored: identity is always the provider-native key.
        Dictionary<string, string?> stale = new()
        { ["AGENTTRACE_SESSION"] = "M0041-example", ["AGENTTRACE_ACTOR"] = "implementer-a" };

        ProcessResult configuredStart = await fx.Ingest(
            "claude",
            configuredStartPayload,
            fx.Root,
            stale
        );
        JsonObject configuredPre = HookFixture.Payload("claude", "preBashOk", configured);
        configuredPre["session_id"] = "configured-session";

        ProcessResult configuredResult = await fx.Ingest(
            "claude",
            configuredPre,
            fx.Root,
            stale
        );

        await Assert.That(configuredStart.ExitCode).IsEqualTo(0);
        await Assert.That(configuredResult.ExitCode).IsEqualTo(0);
        await Assert.That(Directory.Exists(Path.Combine(configured, "custom-store"))).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(configured, ".agenttrace"))).IsFalse();

        using JsonDocument nativeKeys = await fx.Export(configured, "claude:configured-session");

        await Assert.That(nativeKeys.RootElement.GetProperty("events")[0].GetProperty("actor").GetString()).IsEqualTo(
            "claude:configured-session"
        );

        await Assert.That(nativeKeys.RootElement.GetProperty("events")[0].GetProperty("session").GetString()).IsEqualTo(
            "claude:configured-session"
        );
    }

    [Test]
    public async Task MalformedAndUnsupportedPayloadsNeverBlockOrWriteUnexpectedly()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("malformed-app");

        ProcessResult notJson = await fx.Ingest("claude", "{not json SENTINEL-MALFORMED", repo);

        await Assert.That(notJson.ExitCode).IsEqualTo(1);
        await Assert.That(notJson.Stdout).IsEqualTo("");
        await Assert.That(notJson.Stderr.Contains("not valid JSON", StringComparison.Ordinal)).IsTrue();
        await Assert.That(notJson.Stderr.Contains("SENTINEL", StringComparison.Ordinal)).IsFalse();

        JsonObject missingSession = HookFixture.Payload("claude", "sessionStart", repo);

        missingSession.Remove("session_id");

        ProcessResult missing = await fx.Ingest("claude", missingSession, repo);

        await Assert.That(missing.ExitCode).IsEqualTo(1);
        await Assert.That(missing.Stderr.Contains("session_id", StringComparison.Ordinal)).IsTrue();

        JsonObject relative = HookFixture.Payload("claude", "sessionStart", repo);

        relative["cwd"] = "relative/path";

        ProcessResult relativeResult = await fx.Ingest("claude", relative, repo);

        await Assert.That(relativeResult.ExitCode).IsEqualTo(0);
        await Assert.That(relativeResult.Stdout).IsEqualTo("");
        await Assert.That(relativeResult.Stderr).IsEqualTo("");

        ProcessResult empty = await fx.Ingest("claude", "", repo);

        await Assert.That(empty.ExitCode).IsEqualTo(1);

        JsonObject unknown = HookFixture.Payload("claude", "sessionStart", repo);

        unknown["hook_event_name"] = "Notification";

        ProcessResult unknownResult = await fx.Ingest("claude", unknown, repo);

        await Assert.That(unknownResult.ExitCode).IsEqualTo(0);
        await Assert.That(unknownResult.Stdout).IsEqualTo("");
        await Assert.That(unknownResult.Stderr).IsEqualTo("");

        await Assert.That(Directory.Exists(Path.Combine(repo, ".agenttrace"))).IsFalse();
    }

    [Test]
    public async Task ManualAndHookObservationsStayUnpairedAcrossSourcesAndReportsStayTruthful()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("mixed-app");
        await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", repo), repo);
        // One logical session holds both manual records (caller keys) and hook observations (native keys) that must never pair.
        const string session = "claude:claude-sess-1";

        Dictionary<string, string?> stale = new()
        { ["AGENTTRACE_SESSION"] = "mixed", ["AGENTTRACE_ACTOR"] = "agent-x" };

        await Assert.That(
            (await fx.Cli(
                repo,
                "command",
                "start",
                "--session",
                session,
                "--actor",
                "agent-x",
                "--command",
                "dotnet build"
            )).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Ingest("claude", HookFixture.Payload("claude", "preBashOk", repo), repo, stale)).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Ingest("claude", HookFixture.Payload("claude", "postBashOk", repo), repo, stale)).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Cli(
                repo,
                "command",
                "end",
                "--session",
                session,
                "--actor",
                "agent-x",
                "--command",
                "dotnet build",
                "--exit-code",
                "0"
            )).ExitCode
        ).IsEqualTo(
            0
        );

        using JsonDocument export = await fx.Export(repo, session);
        JsonElement events = export.RootElement.GetProperty("events");

        await Assert.That(events[0].GetProperty("source").GetString()).IsEqualTo("claude");
        await Assert.That(events[1].TryGetProperty("source", out _)).IsFalse();
        await Assert.That(events[4].TryGetProperty("source", out _)).IsFalse();

        JsonElement commands = export.RootElement.GetProperty("derived").GetProperty("commands");

        await Assert.That(commands.GetArrayLength()).IsEqualTo(2);
        await Assert.That(commands[0].GetProperty("startIndex").GetInt32()).IsEqualTo(1);
        await Assert.That(commands[0].GetProperty("endIndex").GetInt32()).IsEqualTo(4);
        await Assert.That(commands[1].GetProperty("startIndex").GetInt32()).IsEqualTo(2);
        await Assert.That(commands[1].GetProperty("endIndex").GetInt32()).IsEqualTo(3);

        ProcessResult report = await fx.Cli(repo, "report", "--session", session, "--repo", repo);

        await Assert.That(report.ExitCode).IsEqualTo(0);
        await Assert.That(report.Stdout.Contains("claude=3;manual=2", StringComparison.Ordinal)).IsTrue();

        await Assert.That(
            report.Stdout.Contains("Manual command activity and outcomes are agent-reported", StringComparison.Ordinal)
        ).IsTrue();
    }

    [Test]
    public async Task RegistrationPreservesUnrelatedConfigurationIsIdempotentAndRemovesOnlyOwnedGroups()
    {
        using HookFixture fx = new();

        string[] claudeEvents = [
            "SessionStart",
            "SessionEnd",
            "SubagentStart",
            "SubagentStop",
            "Stop",
            "PreToolUse",
            "PostToolUse",
            "PostToolUseFailure",
            "PreCompact",
            "PostCompact"
        ];

        string[] codexEvents = [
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

        foreach (string runtime in new[] { "claude", "codex" })
        {
            string directory = Path.Combine(fx.Root, "reg-" + runtime);

            Directory.CreateDirectory(directory);

            string config = Path.Combine(directory, runtime == "claude" ? "settings.json" : "hooks.json");

            JsonObject original = (JsonObject)JsonNode.Parse(
                """{"model":"example","permissions":{"allow":["Bash(git status)"]},"hooks":{"PreToolUse":[{"matcher":"Bash","hooks":[{"type":"command","command":"example-guard","timeout":10}]}],"Stop":[{"hooks":[{"type":"command","command":"notify-done"}]}]}}"""
            )!;

            File.WriteAllText(config, original.ToJsonString());

            string[] events = runtime == "claude" ? claudeEvents : codexEvents;

            ProcessResult install = await fx.Cli(fx.Root, "hooks", "install", runtime, "--config", config);

            await Assert.That(install.ExitCode).IsEqualTo(0);

            byte[] afterInstall = File.ReadAllBytes(config);

            ProcessResult status = await fx.Cli(fx.Root, "hooks", "status", runtime, "--config", config);

            await Assert.That(status.ExitCode).IsEqualTo(0);

            await Assert.That(
                status.Stdout.Contains(
                    $"{runtime}: complete ({events.Length}/{events.Length} events registered)",
                    StringComparison.Ordinal
                )
            ).IsTrue();

            ProcessResult again = await fx.Cli(fx.Root, "hooks", "install", runtime, "--config", config);

            await Assert.That(again.ExitCode).IsEqualTo(0);
            await Assert.That(again.Stdout.Contains("already installed", StringComparison.Ordinal)).IsTrue();
            await Assert.That(File.ReadAllBytes(config).SequenceEqual(afterInstall)).IsTrue();

            var installed = (JsonObject)JsonNode.Parse(File.ReadAllText(config))!;
            JsonObject hooks = installed["hooks"]!.AsObject();

            foreach (string evt in events)
            {
                JsonArray groups = hooks[evt]!.AsArray();

                await Assert.That(groups.Count(group => JsonNode.DeepEquals(group, ExpectedGroup(runtime)))).IsEqualTo(
                    1
                );
            }

            await Assert.That(hooks.ContainsKey("PostToolUseFailure")).IsEqualTo(runtime == "claude");
            await Assert.That(JsonNode.DeepEquals(hooks["PreToolUse"]![0], original["hooks"]!["PreToolUse"]![0])).IsTrue();
            await Assert.That(hooks["PreToolUse"]!.AsArray().Count).IsEqualTo(2);

            ProcessResult uninstall = await fx.Cli(fx.Root, "hooks", "uninstall", runtime, "--config", config);

            await Assert.That(uninstall.ExitCode).IsEqualTo(0);

            string restoredText = File.ReadAllText(config);

            await Assert.That(restoredText.Contains("agenttrace ingest", StringComparison.Ordinal)).IsFalse();

            var restored = (JsonObject)JsonNode.Parse(restoredText)!;

            await Assert.That(JsonNode.DeepEquals(restored["model"], original["model"])).IsTrue();
            await Assert.That(JsonNode.DeepEquals(restored["permissions"], original["permissions"])).IsTrue();
            await Assert.That(JsonNode.DeepEquals(restored["hooks"]!["PreToolUse"], original["hooks"]!["PreToolUse"])).IsTrue();
            await Assert.That(JsonNode.DeepEquals(restored["hooks"]!["Stop"], original["hooks"]!["Stop"])).IsTrue();

            ProcessResult absent = await fx.Cli(fx.Root, "hooks", "status", runtime, "--config", config);

            await Assert.That(absent.Stdout.Contains($"{runtime}: absent", StringComparison.Ordinal)).IsTrue();
        }
    }

    [Test]
    public async Task CustomizedOrMalformedConfigurationIsReportedAndNeverOverwritten()
    {
        using HookFixture fx = new();
        string directory = Path.Combine(fx.Root, "conflicts");

        Directory.CreateDirectory(directory);

        Dictionary<string, string> scenarios = new()
        {
            ["customized.json"] = """{"hooks":{"PreToolUse":[{"matcher":"Bash","hooks":[{"type":"command","command":"agenttrace ingest claude","timeout":30}]}]}}""",
            ["invalid.json"] = "{ not json",
            ["non-object-hooks.json"] = """{"hooks":[]}"""
        };

        foreach ((string file, string text) in scenarios)
        {
            string config = Path.Combine(directory, file);

            File.WriteAllText(config, text);

            byte[] before = File.ReadAllBytes(config);

            ProcessResult install = await fx.Cli(fx.Root, "hooks", "install", "claude", "--config", config);

            await Assert.That(install.ExitCode).IsEqualTo(1);
            await Assert.That(File.ReadAllBytes(config).SequenceEqual(before)).IsTrue();

            ProcessResult uninstall = await fx.Cli(fx.Root, "hooks", "uninstall", "claude", "--config", config);

            await Assert.That(uninstall.ExitCode).IsEqualTo(1);
            await Assert.That(File.ReadAllBytes(config).SequenceEqual(before)).IsTrue();
        }

        string customized = Path.Combine(directory, "customized.json");
        ProcessResult conflict = await fx.Cli(fx.Root, "hooks", "status", "claude", "--config", customized);

        await Assert.That(conflict.ExitCode).IsEqualTo(1);
        await Assert.That(conflict.Stdout.Contains("claude: conflict", StringComparison.Ordinal)).IsTrue();

        ProcessResult relative = await fx.Cli(fx.Root, "hooks", "install", "claude", "--config", "relative.json");

        await Assert.That(relative.ExitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(fx.Root, "relative.json"))).IsFalse();
    }

    [Test]
    public async Task DefaultRegistrationLocationsHonorRuntimeConfigurationEnvironment()
    {
        using HookFixture fx = new();
        string claudeDirectory = Path.Combine(fx.Root, "claude-config");
        string codexHome = Path.Combine(fx.Root, "codex-home");

        Dictionary<string, string?> env = new()
        { ["CLAUDE_CONFIG_DIR"] = claudeDirectory, ["CODEX_HOME"] = codexHome };

        ProcessResult claude = await fx.CliWith(fx.Root, env, "hooks", "install", "claude");

        await Assert.That(claude.ExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(claudeDirectory, "settings.json"))).IsTrue();

        ProcessResult codex = await fx.CliWith(fx.Root, env, "hooks", "install", "codex");

        await Assert.That(codex.ExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(codexHome, "hooks.json"))).IsTrue();

        ProcessResult status = await fx.CliWith(fx.Root, env, "hooks", "status", "codex");

        await Assert.That(
            status.Stdout.Contains(Path.Combine(codexHome, "hooks.json"), StringComparison.OrdinalIgnoreCase)
        ).IsTrue();
    }

    [Test]
    public async Task DirectAgentTraceInvocationsAreSkippedOnEveryShellEdgeForBothProviders()
    {
        using HookFixture fx = new();
        string quotedPath = "\"" + Path.Combine(Path.GetTempPath(), "tools", "agenttrace.exe") + "\"";

        string[] direct = [
            "agenttrace report --session x",
            "agenttrace.exe status",
            quotedPath + " export --session x",
            "& agenttrace report",
            "'agenttrace' status",
            "  agenttrace status  "
        ];

        foreach (string runtime in new[] { "claude", "codex" })
        {
            string repo = fx.NewRepo("direct-" + runtime);
            string session = NativeSession(runtime);

            Dictionary<string, string?> env = new()
            { ["AGENTTRACE_SESSION"] = "direct-" + runtime };

            ProcessResult start = await fx.Ingest(
                runtime,
                HookFixture.Payload(runtime, "sessionStart", repo),
                repo,
                env
            );

            await Assert.That(start.ExitCode).IsEqualTo(0);

            for (int i = 0; i < direct.Length; i++)
            {
                JsonObject pre = ShellEdge(
                    runtime,
                    runtime == "claude" ? "preBashOk" : "preShell",
                    repo,
                    direct[i],
                    "toolu_direct_" + i
                );

                JsonObject post = ShellEdge(
                    runtime,
                    runtime == "claude" ? "postBashOk" : "postShell",
                    repo,
                    direct[i],
                    "toolu_direct_" + i
                );

                foreach (JsonObject payload in new[] { pre, post })
                {
                    ProcessResult result = await fx.Ingest(runtime, payload, repo, env);

                    await Assert.That(result.ExitCode).IsEqualTo(0);
                    await Assert.That(result.Stdout).IsEqualTo("");
                }
            }

            if (runtime == "claude")
            {
                ProcessResult failure = await fx.Ingest(
                    runtime,
                    ShellEdge(runtime, "postBashFailure", repo, direct[0], "toolu_direct_failure"),
                    repo,
                    env
                );

                await Assert.That(failure.ExitCode).IsEqualTo(0);
            }

            using JsonDocument export = await fx.Export(repo, session);
            JsonElement root = export.RootElement;

            await Assert.That(root.GetProperty("events").GetArrayLength()).IsEqualTo(1);
            await Assert.That(root.GetProperty("events")[0].GetProperty("type").GetString()).IsEqualTo("start");
            await Assert.That(root.GetProperty("derived").GetProperty("commands").GetArrayLength()).IsEqualTo(0);

            await Assert.That(root.GetProperty("derived").GetProperty("unmatchedCommandStarts").GetArrayLength()).IsEqualTo(
                0
            );
        }
    }

    [Test]
    public async Task ComparableOrCompoundShellTextStaysObservedOnBothProviders()
    {
        using HookFixture fx = new();
        string quotedPath = "\"" + Path.Combine(Path.GetTempPath(), "tools", "agenttrace.exe") + "\"";

        string[] observed =
        [
            "agenttrace-helper report",
            "git log -- agenttrace",
            "dotnet run agenttrace",
            "agenttrace.exe.bak status",
            "agenttrace report && dotnet build",
            "agenttrace report; dotnet build",
            "agenttrace report | more",
            "agenttrace report > out.txt",
            "agenttrace report\ndotnet build",
            "& agenttrace report && dotnet build",
            "&agenttrace report",
            "./agenttrace report",
            "tools/agenttrace.exe status",
            "\"relative/agenttrace.exe\" status",
            quotedPath + "x status"
        ];

        foreach (string runtime in new[] { "claude", "codex" })
        {
            string repo = fx.NewRepo("observed-" + runtime);
            string session = NativeSession(runtime);
            await fx.Ingest(runtime, HookFixture.Payload(runtime, "sessionStart", repo), repo);

            Dictionary<string, string?> env = new()
            { ["AGENTTRACE_SESSION"] = "observed-" + runtime };

            for (int i = 0; i < observed.Length; i++)
            {
                ProcessResult result = await fx.Ingest(
                    runtime,
                    ShellEdge(
                        runtime,
                        runtime == "claude" ? "preBashOk" : "preShell",
                        repo,
                        observed[i],
                        "toolu_observed_" + i
                    ),
                    repo,
                    env
                );

                await Assert.That(result.ExitCode).IsEqualTo(0);
            }

            using JsonDocument export = await fx.Export(repo, session);
            JsonElement events = export.RootElement.GetProperty("events");

            await Assert.That(events.GetArrayLength()).IsEqualTo(observed.Length + 1);

            await Assert.That(events[0].GetProperty("type").GetString()).IsEqualTo("start");

            for (int i = 1; i < events.GetArrayLength(); i++)
            {
                await Assert.That(events[i].GetProperty("type").GetString()).IsEqualTo("command-start");
            }

            await Assert.That(
                export.RootElement.GetProperty("derived").GetProperty("unmatchedCommandStarts").GetArrayLength()
            ).IsEqualTo(
                observed.Length
            );
        }

        string captureRepo = fx.NewRepo("observed-capture");
        string captureSettings = fx.SettingsFile("observed-settings.json", (captureRepo, "full"));

        await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", captureRepo), captureRepo, null, captureSettings);

        ProcessResult captured = await fx.Ingest(
            "claude",
            ShellEdge("claude", "preBashOk", captureRepo, "agenttrace report && dotnet build", "toolu_capture"),
            captureRepo,
            null,
            captureSettings
        );

        await Assert.That(captured.ExitCode).IsEqualTo(0);

        using JsonDocument capturedExport = await fx.Export(captureRepo, "claude:claude-sess-1");

        await Assert.That(capturedExport.RootElement.GetProperty("events")[1].GetProperty("commandText").GetString()).IsEqualTo(
            "agenttrace report && dotnet build"
        );
    }

    [Test]
    public async Task DirectInvocationSkipLeavesSurroundingCommandsPairedByInvocation()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("pairing-app");
        await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", repo), repo);

        Dictionary<string, string?> env = new()
        { ["AGENTTRACE_SESSION"] = "stale-session" };

        JsonObject[] sequence =
        [
            ShellEdge("claude", "preBashOk", repo, "dotnet build", "toolu_ordinary"),
            ShellEdge("claude", "preBashOk", repo, "agenttrace report", "toolu_direct"),
            ShellEdge("claude", "postBashFailure", repo, "agenttrace report", "toolu_direct"),
            ShellEdge("claude", "postBashOk", repo, "dotnet build", "toolu_ordinary")
        ];

        foreach (JsonObject payload in sequence)
        {
            ProcessResult result = await fx.Ingest("claude", payload, repo, env);

            await Assert.That(result.ExitCode).IsEqualTo(0);
        }

        using JsonDocument export = await fx.Export(repo, "claude:claude-sess-1");
        JsonElement root = export.RootElement;
        JsonElement events = root.GetProperty("events");

        await Assert.That(events.GetArrayLength()).IsEqualTo(3);
        await Assert.That(events[1].GetProperty("type").GetString()).IsEqualTo("command-start");
        await Assert.That(events[2].GetProperty("type").GetString()).IsEqualTo("command-end");

        JsonElement derived = root.GetProperty("derived");
        JsonElement commands = derived.GetProperty("commands");

        await Assert.That(commands.GetArrayLength()).IsEqualTo(1);
        await Assert.That(commands[0].GetProperty("startIndex").GetInt32()).IsEqualTo(1);
        await Assert.That(commands[0].GetProperty("endIndex").GetInt32()).IsEqualTo(2);
        await Assert.That(derived.GetProperty("unmatchedCommandStarts").GetArrayLength()).IsEqualTo(0);
        await Assert.That(derived.GetProperty("unmatchedCommandEnds").GetArrayLength()).IsEqualTo(0);
    }

    [Test]
    public async Task ReportAttributesHookObservedEntriesAndKeepsManualWordingUnchanged()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("attribution-app");
        const string session = "claude:claude-sess-1";
        string settings = fx.SettingsFile("attrib-settings.json", (repo, "full"));

        await Assert.That(
            (await fx.Ingest("claude", HookFixture.Payload("claude", "sessionStart", repo), repo, null, settings)).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Ingest(
                "claude",
                ShellEdge("claude", "preBashOk", repo, "hook-only-step", "toolu_h1"),
                repo,
                null,
                settings
            )).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Ingest(
                "claude",
                ShellEdge("claude", "postBashOk", repo, "hook-orphan-step", "toolu_h2"),
                repo,
                null,
                settings
            )).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Ingest("claude", HookFixture.Payload("claude", "preRead", repo), repo, null, settings)).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Cli(
                repo,
                "command",
                "start",
                "--session",
                session,
                "--actor",
                "agent-y",
                "--command",
                "dotnet build"
            )).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Cli(
                repo,
                "command",
                "end",
                "--session",
                session,
                "--actor",
                "agent-y",
                "--command",
                "dotnet test",
                "--exit-code",
                "0"
            )).ExitCode
        ).IsEqualTo(
            0
        );

        await Assert.That(
            (await fx.Cli(
                repo,
                "operation",
                "start",
                "--session",
                session,
                "--actor",
                "agent-y",
                "--kind",
                "external",
                "--name",
                "svc"
            )).ExitCode
        ).IsEqualTo(
            0
        );

        ProcessResult report = await fx.Cli(repo, "report", "--session", session, "--repo", repo);

        await Assert.That(report.ExitCode).IsEqualTo(0);
        await Assert.That(report.Stdout.Contains("claude=4;manual=3", StringComparison.Ordinal)).IsTrue();

        ProcessResult timelineJson = await fx.Cli(
            repo,
            "report",
            "timeline",
            "--session",
            session,
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(timelineJson.ExitCode).IsEqualTo(0);

        var rows = ReportTables.Rows(timelineJson.Stdout, "timeline");

        var unmatchedCommandStarts = rows.Where(row => row["family"] == "command" && row["entry"] == "unmatched-start").ToArray();

        await Assert.That(unmatchedCommandStarts.Length).IsEqualTo(2);

        await Assert.That(unmatchedCommandStarts.Single(row => row["identity"] == "hook-only-step")["source"]).IsEqualTo(
            "claude"
        );

        await Assert.That(unmatchedCommandStarts.Single(row => row["identity"] == "dotnet build")["source"]).IsEqualTo(
            "manual"
        );

        var unmatchedCommandEnds = rows.Where(row => row["family"] == "command" && row["entry"] == "unmatched-end").ToArray();

        await Assert.That(unmatchedCommandEnds.Length).IsEqualTo(2);
        await Assert.That(unmatchedCommandEnds.Count(row => row["source"] == "claude")).IsEqualTo(1);

        var unmatchedOperationStarts = rows.Where(
            row => row["family"] == "operation" && row["entry"] == "unmatched-start"
        ).ToArray();

        await Assert.That(unmatchedOperationStarts.Length).IsEqualTo(2);
        await Assert.That(unmatchedOperationStarts.Count(row => row["source"] == "claude")).IsEqualTo(1);
        await Assert.That(unmatchedOperationStarts.Count(row => row["source"] == "manual")).IsEqualTo(1);

        await Assert.That(
            rows.Any(
                row => row["family"] == "lifecycle"
                    && row["identity"] == "start"
                    && row["source"] == "claude"
            )
        ).IsTrue();
    }

    /// <summary>The automatic native session key the fixture payloads produce for each provider.</summary>
    private static string NativeSession(string runtime) =>
        runtime == "claude" ? "claude:claude-sess-1" : "codex:codex-thread-1";

    private static JsonObject ShellEdge(
        string runtime,
        string name,
        string repo,
        string command,
        string toolUseId
    )
    {
        JsonObject payload = HookFixture.Payload(runtime, name, repo);

        payload["tool_input"]!.AsObject()["command"] = command;
        payload["tool_use_id"] = toolUseId;
        return payload;
    }

    private static JsonObject ExpectedGroup(string runtime) => new()
    {
        ["hooks"] = new JsonArray(
            new JsonObject
            {
                ["type"] = JsonValue.Create("command"),
                ["command"] = JsonValue.Create("agenttrace ingest " + runtime),
                ["timeout"] = JsonValue.Create(5)
            }
        )
    };

    private static int CountOccurrences(string text, string value)
    {
        int count = 0, index = 0;

        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}

/// <summary>Disposable repositories and the actual CLI process. Sanitized documented payloads are read from the Fixtures folder.</summary>
internal sealed class HookFixture : IDisposable
{
    private static readonly string[] InheritedVariables = [
        "AGENTTRACE_SESSION",
        "AGENTTRACE_ACTOR",
        "AGENTTRACE_CAPTURE_COMMANDS",
        "CLAUDE_CONFIG_DIR",
        "CODEX_HOME"
    ];

    private readonly string _cli;

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "agenttrace-hooks-" + Guid.NewGuid().ToString("N"));
    public string SettingsPath => Path.Combine(Root, "operator-settings.json");

    public HookFixture()
    {
        Directory.CreateDirectory(Root);

        _cli = Path.Combine(
            WorkbenchRoot(),
            "src",
            "DotNetAiWorkbench.AgentTrace.Cli",
            "bin",
            "Release",
            "net11.0",
            "DotNetAiWorkbench.AgentTrace.Cli.dll"
        );

        if (!File.Exists(_cli))
        {
            throw new FileNotFoundException("Build AgentTrace before running its hook tests.", _cli);
        }
    }

    public string NewRepo(string name, string? gitignore = "**/.agenttrace/\n")
    {
        string repo = Path.Combine(Root, name);

        Directory.CreateDirectory(Path.Combine(repo, ".git"));

        if (gitignore is not null)
        {
            File.WriteAllText(Path.Combine(repo, ".gitignore"), gitignore);
        }

        return repo;
    }

    /// <summary>Returns a fresh copy of one named documented payload with the working directory placed in its cwd fields.</summary>
    public static JsonObject Payload(
        string provider,
        string name,
        string cwd
    )
    {
        string text = File.ReadAllText(
            Path.Combine(
                WorkbenchRoot(),
                "tests",
                "DotNetAiWorkbench.AgentTrace.Tests",
                "Fixtures",
                provider + "-hook-payloads.json"
            )
        );

        var all = (JsonObject)JsonNode.Parse(text.Replace("{{CWD}}", cwd.Replace('\\', '/')))!;

        return (JsonObject)all[name]!.DeepClone();
    }

    /// <summary>Runs the real ingest command. <paramref name="settings"/> is the disposable operator settings file (test seam; hooks never pass it).</summary>
    public Task<ProcessResult> Ingest(
        string source,
        string stdin,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? env = null,
        string? settings = null
    )
        => RunAsync(
            workingDirectory,
            env,
            stdin,
            "ingest",
            source,
            "--settings",
            settings ?? Path.Combine(Root, "operator-settings.json")
        );

    public Task<ProcessResult> Ingest(
        string source,
        JsonObject payload,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? env = null,
        string? settings = null
    )
        => Ingest(source, payload.ToJsonString(), workingDirectory, env, settings);

    /// <summary>
    /// Writes one operator settings file inside the disposable root. With no entries the path is returned and nothing is created,
    /// which models an absent operator file.
    /// </summary>
    public string SettingsFile(string name, params (string Repo, string Mode)[] entries)
    {
        string path = Path.Combine(Root, name);

        foreach ((string repo, string mode) in entries)
        {
            File.WriteAllText(
                Path.Combine(repo, ".agenttrace.json"),
                JsonSerializer.Serialize(new
                {
                    schemaVersion = 2,
                    storage = new { provider = "jsonl", path = ".agenttrace/sessions" },
                    capture = new { commandCapture = mode }
                })
            );
        }

        return path;
    }

    public string ConfigureSqlite(string repo, string identifier, string databasePath)
    {
        string settings = SettingsPath;
        JsonObject document = File.Exists(settings)
            ? JsonNode.Parse(File.ReadAllText(settings))!.AsObject()
            : new JsonObject { ["schemaVersion"] = 2, ["storageLocations"] = new JsonObject() };
        document["schemaVersion"] = 2;
        JsonObject locations = document["storageLocations"]?.AsObject() ?? new JsonObject();
        locations[identifier] = Path.GetFullPath(databasePath);
        document["storageLocations"] = locations;
        File.WriteAllText(settings, document.ToJsonString());
        File.WriteAllText(
            Path.Combine(repo, ".agenttrace.json"),
            JsonSerializer.Serialize(new { schemaVersion = 2, storage = new { provider = "sqlite", identifier }, capture = new { commandCapture = "fingerprint" } })
        );
        return settings;
    }

    public Task<ProcessResult> Cli(string workingDirectory, params string[] args) =>
        RunAsync(workingDirectory, null, null, AddSettings(args));

    public Task<ProcessResult> CliWith(
        string workingDirectory,
        IReadOnlyDictionary<string, string?> env,
        params string[] args
    ) => RunAsync(workingDirectory, env, null, AddSettings(args));

    private string[] AddSettings(string[] args) => args.Contains("--settings", StringComparer.Ordinal)
        || args.Length > 0 && args[0] is "hooks" or "ingest"
        || args.Length > 0 && args[0] is "--help" or "--version" or "--build-info"
        ? args
        : [.. args, "--settings", SettingsPath];

    public async Task<JsonDocument> Export(string repo, string session)
    {
        ProcessResult result = await Cli(repo, "export", "--session", session, "--repo", repo);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException("export failed: " + result.Stderr);
        }

        return JsonDocument.Parse(result.Stdout);
    }

    public string ReadStore(string repo)
    {
        string sessions = Path.Combine(repo, ".agenttrace", "sessions");
        StringBuilder text = new();

        if (Directory.Exists(sessions))
        {
            foreach (string file in Directory.GetFiles(sessions, "*.jsonl"))
            {
                text.Append(File.ReadAllText(file));
            }
        }

        return text.ToString();
    }

    private async Task<ProcessResult> RunAsync(
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? env,
        string? stdin,
        params string[] args
    )
    {
        ProcessStartInfo info = new("dotnet")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin is not null
        };

        info.ArgumentList.Add(_cli);

        foreach (string argument in args)
        {
            info.ArgumentList.Add(argument);
        }

        foreach (string variable in InheritedVariables)
        {
            info.Environment.Remove(variable);
        }

        info.Environment["LOCALAPPDATA"] = Path.Combine(Root, "LocalAppData");

        if (env is not null)
        {
            foreach (KeyValuePair<string, string?> pair in env)
            {
                if (pair.Value is null)
                {
                    info.Environment.Remove(pair.Key);
                }
                else
                {
                    info.Environment[pair.Key] = pair.Value;
                }
            }
        }

        using Process process = Process.Start(info) ?? throw new InvalidOperationException(
            "Could not start AgentTrace CLI."
        );

        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();

        if (stdin is not null)
        {
            await process.StandardInput.WriteAsync(stdin);
            process.StandardInput.Close();
        }

        await process.WaitForExitAsync();
        return new ProcessResult(process.ExitCode, await stdout, await stderr);
    }

    private static string WorkbenchRoot()
    {
        DirectoryInfo? current = new(Environment.CurrentDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DotNetAiWorkbench.slnx")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new DirectoryNotFoundException("Could not find workbench root.");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch
        {
        }
    }
}
