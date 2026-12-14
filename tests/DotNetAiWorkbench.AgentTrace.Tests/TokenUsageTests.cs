using System.Text.Json;
using System.Text.Json.Nodes;
using DotNetAiWorkbench.AgentTrace;

namespace DotNetAiWorkbench.AgentTrace.Tests;

public sealed class TokenUsageTests
{
    [Test]
    public async Task ClaudeRequestSnapshotsReplaceByIdentityAndStopDoesNotStopSession()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("claude-tokens");
        string transcript = Path.Combine(fx.Root, "claude.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("claude", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", start, repo)).ExitCode).IsEqualTo(0);

        string first = ClaudeLine("req-1", "msg-1", 10, 2, "SENTINEL-RESPONSE", "2026-12-13T23:59:00Z");
        string revision = ClaudeLine("req-1", "msg-1", 10, 9, "SENTINEL-RESPONSE", "2026-12-14T08:00:00Z");
        string separate = ClaudeLine("req-2", "msg-2", 10, 9, "SENTINEL-RESPONSE");

        File.AppendAllText(transcript, first + "\n" + revision + "\n" + separate + "\n");

        JsonObject stop = HookFixture.Payload("claude", "sessionEnd", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", stop, repo)).ExitCode).IsEqualTo(0);
        await Assert.That((await fx.Ingest("claude", stop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult tokens = await fx.Cli(
            repo,
            "report",
            "tokens",
            "--session",
            "claude:claude-sess-1",
            "--source",
            "claude",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(tokens.Stderr).IsEqualTo(string.Empty);
        await Assert.That(tokens.ExitCode).IsEqualTo(0);

        var rows = ReportTables.Rows(tokens.Stdout, "claude_usage");

        await Assert.That(rows.Count).IsEqualTo(1);
        await Assert.That(rows.Single()["input_tokens"]).IsEqualTo("20");
        await Assert.That(rows.Single()["output_tokens"]).IsEqualTo("18");

        ProcessResult yesterday = await fx.Cli(
            repo,
            "report",
            "tokens",
            "--session",
            "claude:claude-sess-1",
            "--source",
            "claude",
            "--since",
            "2026-12-13T00:00:00Z",
            "--until",
            "2026-12-14T00:00:00Z",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(yesterday.ExitCode).IsEqualTo(0);
        await Assert.That(ReportTables.Rows(yesterday.Stdout, "claude_usage").Single()["output_tokens"]).IsEqualTo("9");

        using JsonDocument export = await fx.Export(repo, "claude:claude-sess-1");

        await Assert.That(export.RootElement.GetProperty("events").GetArrayLength()).IsEqualTo(4);
        await Assert.That(export.RootElement.GetRawText().Contains("SENTINEL-RESPONSE", StringComparison.Ordinal)).IsFalse();
        await Assert.That(export.RootElement.GetRawText().Contains(transcript, StringComparison.Ordinal)).IsFalse();

        ProcessResult sql = await fx.Cli(
            repo,
            "sql",
            "SELECT SUM(output_tokens) AS n FROM claude_usage",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(ReportTables.Rows(sql.Stdout, "result-1").Single()["n"]).IsEqualTo("18");
    }

    [Test]
    public async Task CodexCumulativeCountersBecomeDeltasAndRepeatDoesNotInflateUsage()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-tokens");
        string transcript = Path.Combine(fx.Root, "codex.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("codex", start, repo)).ExitCode).IsEqualTo(0);

        File.AppendAllText(
            transcript,
            CodexMeta() + "\n" + CodexCount(100, 80, 10, 4, 110, 0, 20) + "\n" + CodexCount(100, 80, 10, 4, 110, 7, 20) + "\n" + CodexCount(
                150,
                100,
                18,
                6,
                168,
                8,
                25
            ) + "\n"
        );

        JsonObject stop = HookFixture.Payload("codex", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("codex", stop, repo)).ExitCode).IsEqualTo(0);
        await Assert.That((await fx.Ingest("codex", stop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult tokens = await fx.Cli(
            repo,
            "report",
            "tokens",
            "--session",
            "codex:codex-thread-1",
            "--source",
            "codex",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(tokens.ExitCode).IsEqualTo(0);

        var rows = ReportTables.Rows(tokens.Stdout, "codex_usage");

        await Assert.That(rows.Count).IsEqualTo(1);
        await Assert.That(rows.Single()["input_tokens"]).IsEqualTo("150");
        await Assert.That(rows.Single()["cached_input_tokens"]).IsEqualTo("100");
        await Assert.That(rows.Single()["cache_write_input_tokens"]).IsEqualTo("25");
        await Assert.That(rows.Single()["reasoning_output_tokens"]).IsEqualTo("6");
        await Assert.That(rows.Single()["total_tokens"]).IsEqualTo("168");

        using JsonDocument export = await fx.Export(repo, "codex:codex-thread-1");

        await Assert.That(export.RootElement.GetProperty("events").GetArrayLength()).IsEqualTo(4);
    }

    [Test]
    public async Task ResumedUntrackedTranscriptBaselinesWithoutCreditingPrefixAndReportsGap()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("claude-resumed-tokens");
        string transcript = Path.Combine(fx.Root, "resumed-claude.jsonl");

        File.WriteAllText(transcript, ClaudeLine("old", "old-message", 500, 300, "old-content") + "\n");

        JsonObject start = HookFixture.Payload("claude", "sessionStart", repo);

        start["transcript_path"] = transcript;
        start["source"] = "resume";
        await Assert.That((await fx.Ingest("claude", start, repo)).ExitCode).IsEqualTo(0);
        File.AppendAllText(transcript, ClaudeLine("new", "new-message", 7, 3, "new-content") + "\n");

        JsonObject stop = HookFixture.Payload("claude", "sessionEnd", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", stop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult tokens = await fx.Cli(
            repo,
            "report",
            "tokens",
            "--session",
            "claude:claude-sess-1",
            "--source",
            "claude",
            "--format",
            "json",
            "--repo",
            repo
        );

        var usage = ReportTables.Rows(tokens.Stdout, "claude_usage");

        await Assert.That(usage.Count).IsEqualTo(1);
        await Assert.That(usage.Single()["input_tokens"]).IsEqualTo("7");

        var quality = ReportTables.Rows(tokens.Stdout, "capture_quality");

        await Assert.That(quality.Any(row => row["capture_status"] == "partial")).IsTrue();
        await Assert.That(tokens.Stdout.Contains("old-content", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task InvalidLaterClaudeRevisionKeepsEarlierKnownMetricsAndMarksPartial()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("claude-partial-revision");
        string transcript = Path.Combine(fx.Root, "partial-revision.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("claude", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", start, repo)).ExitCode).IsEqualTo(0);

        JsonObject invalid = (JsonObject)JsonNode.Parse(
            ClaudeLine("stable-request", "stable-message", 10, 2, "private")
        )!;

        invalid["message"]!["usage"]!["output_tokens"] = "unavailable";

        File.AppendAllText(
            transcript,
            ClaudeLine("stable-request", "stable-message", 10, 2, "private") + "\n" + invalid.ToJsonString() + "\n"
        );

        JsonObject stop = HookFixture.Payload("claude", "sessionEnd", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", stop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult tokens = await fx.Cli(
            repo,
            "report",
            "tokens",
            "--session",
            "claude:claude-sess-1",
            "--source",
            "claude",
            "--format",
            "json",
            "--repo",
            repo
        );

        var row = ReportTables.Rows(tokens.Stdout, "claude_usage").Single();

        await Assert.That(row["input_tokens"]).IsEqualTo("10");
        await Assert.That(row["output_tokens"]).IsEqualTo("2");
        await Assert.That(row["capture_statuses"]).IsEqualTo("partial");

        using JsonDocument export = await fx.Export(repo, "claude:claude-sess-1");

        await Assert.That(export.RootElement.GetRawText().Contains("private", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task SqlitePartialTailAndConcurrentRetryPersistOneEffectiveRequest()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("sqlite-tokens", gitignore: null);

        File.WriteAllText(
            Path.Combine(repo, ".agenttrace.json"),
            "{\"schemaVersion\":1,\"storage\":{\"provider\":\"sqlite\",\"path\":\"trace.db\"}}"
        );

        string transcript = Path.Combine(fx.Root, "sqlite-claude.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("claude", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", start, repo)).ExitCode).IsEqualTo(0);

        string line = ClaudeLine("req-sqlite", "msg-sqlite", 7, 3, "content");

        File.AppendAllText(transcript, line[..(line.Length / 2)]);

        JsonObject stop = HookFixture.Payload("claude", "sessionEnd", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", stop, repo)).ExitCode).IsEqualTo(0);
        File.AppendAllText(transcript, line[(line.Length / 2)..] + "\n");

        ProcessResult[] concurrent = await Task.WhenAll(
            fx.Ingest("claude", stop, repo),
            fx.Ingest("claude", stop, repo)
        );

        await Assert.That(concurrent.All(result => result.ExitCode == 0)).IsTrue();

        ProcessResult sql = await fx.Cli(
            repo,
            "sql",
            "SELECT COUNT(*) AS n,SUM(input_tokens) AS tokens FROM claude_usage",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(sql.ExitCode).IsEqualTo(0);

        var row = ReportTables.Rows(sql.Stdout, "result-1").Single();

        await Assert.That(row["n"]).IsEqualTo("1");
        await Assert.That(row["tokens"]).IsEqualTo("7");

        using JsonDocument export = await fx.Export(repo, "claude:claude-sess-1");

        await Assert.That(export.RootElement.GetProperty("events").GetArrayLength()).IsEqualTo(2);
    }

    [Test]
    public async Task ClaudeSubagentUsesItsOwnTranscriptAndDoesNotRecreditInheritedParentRequest()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("claude-subagent-tokens");
        string parentPath = Path.Combine(fx.Root, "parent.jsonl");
        string childPath = Path.Combine(fx.Root, "child.jsonl");

        File.WriteAllText(parentPath, string.Empty);
        File.WriteAllText(childPath, string.Empty);

        JsonObject start = HookFixture.Payload("claude", "sessionStart", repo);

        start["transcript_path"] = parentPath;
        await Assert.That((await fx.Ingest("claude", start, repo)).ExitCode).IsEqualTo(0);

        string inherited = ClaudeLine("req-parent", "msg-parent", 10, 2, "private-parent");

        File.AppendAllText(parentPath, inherited + "\n");

        JsonObject stop = HookFixture.Payload("claude", "sessionEnd", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = parentPath;
        await Assert.That((await fx.Ingest("claude", stop, repo)).ExitCode).IsEqualTo(0);

        JsonObject subStart = HookFixture.Payload("claude", "subagentStart", repo);

        await Assert.That((await fx.Ingest("claude", subStart, repo)).ExitCode).IsEqualTo(0);

        File.AppendAllText(
            parentPath,
            ClaudeLine("req-unrelated-parent", "msg-parent-2", 99, 99, "not-for-child") + "\n"
        );

        File.AppendAllText(
            childPath,
            inherited + "\n" + ClaudeLine("req-child", "msg-child", 12, 8, "private-child") + "\n"
        );

        JsonObject subStop = HookFixture.Payload("claude", "subagentStop", repo);

        subStop["transcript_path"] = parentPath;
        subStop["agent_transcript_path"] = childPath;
        await Assert.That((await fx.Ingest("claude", subStop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult sql = await fx.Cli(
            repo,
            "sql",
            "SELECT actor,SUM(output_tokens) AS output FROM claude_usage GROUP BY actor ORDER BY actor",
            "--format",
            "json",
            "--repo",
            repo
        );

        var rows = ReportTables.Rows(sql.Stdout, "result-1");

        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That(rows[0]["actor"]).IsEqualTo("claude:claude-sess-1");
        await Assert.That(rows[0]["output"]).IsEqualTo("2");
        await Assert.That(rows[1]["actor"]).IsEqualTo("claude:claude-sess-1:agent-abc123");
        await Assert.That(rows[1]["output"]).IsEqualTo("8");

        ProcessResult tokens = await fx.Cli(
            repo,
            "report",
            "tokens",
            "--session",
            "claude:claude-sess-1",
            "--source",
            "claude",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(
            ReportTables.Rows(tokens.Stdout, "capture_quality").Any(row => row["capture_status"] == "partial")
        ).IsTrue();
    }

    [Test]
    public async Task CodexCompletedTurnWithoutTokenRecordCreatesSanitizedCaptureFailure()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-token-gap");
        string transcript = Path.Combine(fx.Root, "codex-gap.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("codex", start, repo)).ExitCode).IsEqualTo(0);

        File.AppendAllText(
            transcript,
            CodexMeta() + "\n{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\"}}\n{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\"}}\n"
        );

        JsonObject stop = HookFixture.Payload("codex", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("codex", stop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult sql = await fx.Cli(
            repo,
            "sql",
            "SELECT provider,provider_version,capture_status,capture_reason FROM token_captures",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(sql.ExitCode).IsEqualTo(0);

        var capture = ReportTables.Rows(sql.Stdout, "result-1").Single();

        await Assert.That(capture["provider"]).IsEqualTo("codex");
        await Assert.That(capture["provider_version"]).IsEqualTo("0.80.0");
        await Assert.That(capture["capture_status"]).IsEqualTo("failed");
        await Assert.That(capture["capture_reason"]).IsEqualTo("completed-turn-missing-token-count");
    }

    private static string ClaudeLine(
        string request,
        string message,
        long input,
        long output,
        string secret,
        string timestamp = "2026-12-14T08:00:00Z"
    )
        =>
            new JsonObject
        {
            ["type"] = "assistant",
            ["timestamp"] = timestamp,
            ["version"] = "2.1.0",
            ["requestId"] = request,
            ["message"] = new JsonObject
            {
                ["id"] = message,
                ["model"] = "claude-opus-4",
                ["content"] = secret,
                ["usage"] = new JsonObject {
                    ["input_tokens"] = input,
                    ["output_tokens"] = output,
                    ["cache_creation_input_tokens"] = 3,
                    ["cache_read_input_tokens"] = 100
                }
            }
        }.ToJsonString();

    private static string CodexMeta() => "{\"type\":\"session_meta\",\"payload\":{\"cli_version\":\"0.80.0\",\"model\":\"gpt-5.2-codex\"}}";

    private static string CodexCount(
        long input,
        long cached,
        long output,
        long reasoning,
        long total,
        long last,
        long? cacheWrite = null
    )
    {
        JsonObject counters = new()
        {
            ["input_tokens"] = input,
            ["cached_input_tokens"] = cached,
            ["output_tokens"] = output,
            ["reasoning_output_tokens"] = reasoning,
            ["total_tokens"] = total
        };

        if (cacheWrite is long value)
        {
            counters["cache_write_input_tokens"] = value;
        }

        return new JsonObject
        {
            ["type"] = "event_msg",
            ["timestamp"] = "2026-12-14T08:00:00Z",
            ["payload"] = new JsonObject
            {
                ["type"] = "token_count",
                ["info"] = new JsonObject
                {
                    ["total_token_usage"] = counters,
                    ["last_token_usage"] = new JsonObject {
                        ["input_tokens"] = last,
                        ["cached_input_tokens"] = 0,
                        ["output_tokens"] = 0,
                        ["reasoning_output_tokens"] = 0,
                        ["total_tokens"] = last
                    },
                    ["model_context_window"] = 128000
                }
            }
        }.ToJsonString();
    }
}
