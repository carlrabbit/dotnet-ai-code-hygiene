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
    public async Task CaptureConfigurationIsReadOnlyWithoutCreatingFilesAndSetsAreIdempotentAcrossInvocations()
    {
        using var fx = new HookFixture();
        string repo = fx.NewRepo("policy-app");
        string settings = Path.Combine(fx.Root, "absent-directory", "agenttrace-settings.json");

        ProcessResult show = await fx.Cli(repo, "config", "capture", "--repo", repo, "--settings", settings);
        await Assert.That(show.ExitCode).IsEqualTo(0);
        await Assert.That(show.Stdout.Contains("command capture: fingerprint", StringComparison.Ordinal)).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(fx.Root, "absent-directory"))).IsFalse();

        ProcessResult noChange = await fx.Cli(repo, "config", "capture", "--mode", "fingerprint", "--repo", repo, "--settings", settings);
        await Assert.That(noChange.ExitCode).IsEqualTo(0);
        await Assert.That(noChange.Stdout.Contains("already fingerprint", StringComparison.Ordinal)).IsTrue();
        await Assert.That(Directory.Exists(Path.Combine(fx.Root, "absent-directory"))).IsFalse();

        ProcessResult set = await fx.Cli(repo, "config", "capture", "--mode", "full", "--repo", repo, "--settings", settings);
        await Assert.That(set.ExitCode).IsEqualTo(0);
        await Assert.That(set.Stdout.Contains("set to full", StringComparison.Ordinal)).IsTrue();
        string written = File.ReadAllText(settings);

        ProcessResult again = await fx.Cli(repo, "config", "capture", "--mode", "full", "--repo", repo, "--settings", settings);
        await Assert.That(again.Stdout.Contains("already full", StringComparison.Ordinal)).IsTrue();
        await Assert.That(File.ReadAllText(settings)).IsEqualTo(written);

        ProcessResult fresh = await fx.Cli(repo, "config", "capture", "--repo", repo, "--settings", settings);
        await Assert.That(fresh.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();

        ProcessResult reset = await fx.Cli(repo, "config", "capture", "--mode", "fingerprint", "--repo", repo, "--settings", settings);
        await Assert.That(reset.Stdout.Contains("set to fingerprint", StringComparison.Ordinal)).IsTrue();
        using JsonDocument afterReset = JsonDocument.Parse(File.ReadAllText(settings));
        await Assert.That(afterReset.RootElement.GetProperty("commandCapture").GetArrayLength()).IsEqualTo(0);

        ProcessResult invalid = await fx.Cli(repo, "config", "capture", "--mode", "everything", "--repo", repo, "--settings", settings);
        await Assert.That(invalid.ExitCode).IsNotEqualTo(0);
        await Assert.That(invalid.Stderr.Contains("full or fingerprint", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task CaptureMatchesExactCanonicalRootsWithoutPrefixesAndKeepsOtherRootsWhenChanged()
    {
        using var fx = new HookFixture();
        string app = fx.NewRepo("app");
        string similar = fx.NewRepo("app-tools");
        string worktree = Path.Combine(fx.Root, "app-worktree");
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: C:/example/.git/worktrees/app-worktree\n");
        File.WriteAllText(Path.Combine(worktree, ".gitignore"), ".agenttrace/\n");
        string settings = Path.Combine(fx.Root, "roots-settings.json");

        await Assert.That((await fx.Cli(app, "config", "capture", "--mode", "full", "--repo", app, "--settings", settings)).ExitCode).IsEqualTo(0);
        await Assert.That((await fx.Cli(worktree, "config", "capture", "--mode", "full", "--repo", worktree, "--settings", settings)).ExitCode).IsEqualTo(0);

        ProcessResult appShow = await fx.Cli(app, "config", "capture", "--repo", app, "--settings", settings);
        await Assert.That(appShow.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
        ProcessResult similarShow = await fx.Cli(similar, "config", "capture", "--repo", similar, "--settings", settings);
        await Assert.That(similarShow.Stdout.Contains("command capture: fingerprint", StringComparison.Ordinal)).IsTrue();

        if (OperatingSystem.IsWindows())
        {
            ProcessResult caseVariant = await fx.Cli(app, "config", "capture", "--repo", app.ToUpperInvariant(), "--settings", settings);
            await Assert.That(caseVariant.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
        }

        await Assert.That((await fx.Cli(similar, "config", "capture", "--mode", "fingerprint", "--repo", similar, "--settings", settings)).Stdout.Contains("already fingerprint", StringComparison.Ordinal)).IsTrue();
        ProcessResult stillApp = await fx.Cli(app, "config", "capture", "--repo", app, "--settings", settings);
        await Assert.That(stillApp.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();

        ProcessResult worktreeShow = await fx.Cli(worktree, "config", "capture", "--repo", worktree, "--settings", settings);
        await Assert.That(worktreeShow.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
        await Assert.That((await fx.Cli(app, "config", "capture", "--mode", "fingerprint", "--repo", app, "--settings", settings)).ExitCode).IsEqualTo(0);
        ProcessResult worktreeAfter = await fx.Cli(worktree, "config", "capture", "--repo", worktree, "--settings", settings);
        await Assert.That(worktreeAfter.Stdout.Contains("command capture: full", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task MalformedDuplicateOrUnknownSettingsFailClosedForIngestionAndAreNeverOverwritten()
    {
        using var fx = new HookFixture();
        string repo = fx.NewRepo("failclosed-app");
        string settings = Path.Combine(fx.Root, "failclosed-settings.json");
        string[] invalidDocuments =
        [
            "{not json",
            $$"""{"schemaVersion":1,"commandCapture":[{"repositoryRoot":"{{Path.GetFullPath(repo).Replace("\\", "\\\\")}}","mode":"full"},{"repositoryRoot":"{{Path.GetFullPath(repo).Replace("\\", "\\\\")}}","mode":"fingerprint"}]}""",
            $$"""{"schemaVersion":1,"commandCapture":[{"repositoryRoot":"{{Path.GetFullPath(repo).Replace("\\", "\\\\")}}","mode":"everything"}]}""",
            """{"schemaVersion":2,"commandCapture":[]}""",
        ];

        foreach (string document in invalidDocuments)
        {
            File.WriteAllText(settings, document);
            ProcessResult set = await fx.Cli(repo, "config", "capture", "--mode", "full", "--repo", repo, "--settings", settings);
            await Assert.That(set.ExitCode).IsNotEqualTo(0);
            await Assert.That(File.ReadAllText(settings)).IsEqualTo(document);

            ProcessResult show = await fx.Cli(repo, "config", "capture", "--repo", repo, "--settings", settings);
            await Assert.That(show.ExitCode).IsNotEqualTo(0);

            const string secret = "SENTINEL-FAILCLOSED-COMMAND";
            JsonObject payload = HookFixture.Payload("claude", "preBashOk", repo);
            payload["tool_input"]!.AsObject()["command"] = "echo " + secret;
            ProcessResult ingest = await fx.Ingest("claude", payload, repo, null, settings);
            await Assert.That(ingest.ExitCode).IsEqualTo(0);
            await Assert.That(ingest.Stdout).IsEqualTo("");
            await Assert.That(ingest.Stderr.Contains("unusable", StringComparison.Ordinal)).IsTrue();
            await Assert.That(ingest.Stderr.Contains(secret, StringComparison.Ordinal)).IsFalse();
            await Assert.That(fx.ReadStore(repo).Contains(secret, StringComparison.Ordinal)).IsFalse();
            await Assert.That(File.ReadAllText(settings)).IsEqualTo(document);
            File.Delete(settings);
            Directory.Delete(Path.Combine(repo, ".agenttrace"), recursive: true);
        }
    }

    [Test]
    public async Task OnlyTheExplicitOperatorSettingsEnableFullCaptureNotStaleEnvironmentOrRepositoryFiles()
    {
        using var fx = new HookFixture();
        string repo = fx.NewRepo("no-env-app");
        File.WriteAllText(Path.Combine(repo, ".agenttrace.json"), """{"schemaVersion":1,"storage":{"provider":"jsonl","path":".agenttrace/sessions"},"commandCapture":"full"}""");
        string settings = fx.SettingsFile("empty-settings.json");
        var stale = new Dictionary<string, string?> { ["AGENTTRACE_CAPTURE_COMMANDS"] = "1" };
        JsonObject payload = HookFixture.Payload("claude", "preBashOk", repo);
        payload["tool_input"]!.AsObject()["command"] = "echo SENTINEL-ENV-COMMAND";
        ProcessResult result = await fx.Ingest("claude", payload, repo, stale, settings);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(fx.ReadStore(repo).Contains("SENTINEL-ENV-COMMAND", StringComparison.Ordinal)).IsFalse();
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
        File.WriteAllText(Path.Combine(repo, ".agenttrace.json"), """{"schemaVersion":1,"storage":{"provider":"sqlite","path":"trace.db"}}""");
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
