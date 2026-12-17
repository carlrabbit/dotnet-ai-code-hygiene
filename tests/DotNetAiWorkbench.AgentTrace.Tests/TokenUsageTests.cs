using System.Security.Cryptography;
using System.Text;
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
    public async Task ClaudeReplayInLaterLexicalSessionKeepsNativeOwnerAndLatestSourceRevision()
    {
        using HookFixture fx = new();

        foreach (var (ownerId, copyId) in new[] { ("session-a", "session-z"), ("session-z", "session-a") })
        {
            string repo = fx.NewRepo("claude-origin-" + ownerId);
            string settings = Path.Combine(fx.Root, ownerId + "-" + copyId + "-settings.json");
            string ownerPath = Path.Combine(fx.Root, ownerId + ".jsonl");
            string copyPath = Path.Combine(fx.Root, copyId + ".jsonl");

            File.WriteAllText(ownerPath, string.Empty);
            File.WriteAllText(copyPath, string.Empty);

            foreach (var (sid, path) in new[] { (ownerId, ownerPath), (copyId, copyPath) })
            {
                JsonObject start = HookFixture.Payload("claude", "sessionStart", repo);

                start["session_id"] = sid;
                start["transcript_path"] = path;
                await Assert.That((await fx.Ingest("claude", start, repo, settings: settings)).ExitCode).IsEqualTo(0);
            }

            File.AppendAllText(
                ownerPath,
                ClaudeLine(
                    "req-origin",
                    "msg-origin",
                    10,
                    9,
                    "owner",
                    "2026-12-14T08:00:00Z",
                    originSessionId: ownerId,
                    model: "owner-model",
                    providerVersion: "2.1.9"
                ) + "\n"
            );

            JsonObject ownerStop = HookFixture.Payload("claude", "sessionStart", repo);

            ownerStop["session_id"] = ownerId;
            ownerStop["hook_event_name"] = "Stop";
            ownerStop["transcript_path"] = ownerPath;
            await Assert.That((await fx.Ingest("claude", ownerStop, repo, settings: settings)).ExitCode).IsEqualTo(0);

            File.AppendAllText(
                copyPath,
                ClaudeLine(
                    "req-origin",
                    "msg-origin",
                    10,
                    2,
                    "copy",
                    "2026-12-14T08:00:00Z",
                    originSessionId: ownerId,
                    model: "stale-model",
                    providerVersion: "2.1.0"
                ) + "\n"
            );

            JsonObject copyStop = HookFixture.Payload("claude", "sessionStart", repo);

            copyStop["session_id"] = copyId;
            copyStop["hook_event_name"] = "Stop";
            copyStop["transcript_path"] = copyPath;
            await Assert.That((await fx.Ingest("claude", copyStop, repo, settings: settings)).ExitCode).IsEqualTo(0);

            var store = TraceRepository.Open(repo).Store;
            TraceSnapshot snapshot = TraceSnapshot.Build(store.ReadAll());
            using AnalyticalDatabase db = new(snapshot);

            var effective = db.Query(
                "effective",
                "SELECT session,actor,model,provider_version,output_tokens,source_time_utc FROM claude_usage"
            ).Rows.Single();

            await Assert.That(effective[0]).IsEqualTo("claude:" + ownerId);
            await Assert.That(effective[1]).IsEqualTo("claude:" + ownerId);
            await Assert.That(effective[2]).IsEqualTo("owner-model");
            await Assert.That(effective[3]).IsEqualTo("2.1.9");
            await Assert.That(effective[4]).IsEqualTo(9L);
            await Assert.That(effective[5]).IsEqualTo("2026-12-14T08:00:00.0000000Z");

            ReportSelection ownerSelection = ReportSelection.Unfiltered with
            {
                Scope = SessionScopeKind.Explicit,
                SessionKey = "claude:" + ownerId,
                ScopeDescription = "owner session"
            };

            ReportSelection copySelection = ownerSelection with
            {
                SessionKey = "claude:" + copyId,
                ScopeDescription = "copy session"
            };

            ReportDocument unfiltered = TraceReports.Build("tokens", snapshot, ReportSelection.Unfiltered, "jsonl");
            ReportDocument ownerReport = TraceReports.Build("tokens", snapshot, ownerSelection, "jsonl");
            ReportDocument copyReport = TraceReports.Build("tokens", snapshot, copySelection, "jsonl");
            ReportTable usage = unfiltered.Tables.Single(x => x.Name == "claude_usage");

            await Assert.That(usage.Rows.Count).IsEqualTo(1);

            ReportTable quality = unfiltered.Tables.Single(x => x.Name == "capture_quality");
            int countColumn = quality.Columns.ToList().IndexOf("capture_records");
            int qualityStatus = quality.Columns.ToList().IndexOf("capture_status");
            int qualityVersion = quality.Columns.ToList().IndexOf("provider_version");

            await Assert.That(
                quality.Rows.Where(row => Equals(row[qualityStatus], "complete")).Sum(row => (long)row[countColumn]!)
            ).IsEqualTo(
                1L
            );

            await Assert.That(
                quality.Rows.Where(row => Equals(row[qualityStatus], "partial")).Sum(row => (long)row[countColumn]!)
            ).IsEqualTo(
                0L
            );

            await Assert.That(ownerReport.Tables.Single(x => x.Name == "claude_usage").Rows.Count).IsEqualTo(1);

            ReportTable ownerQuality = ownerReport.Tables.Single(x => x.Name == "capture_quality");

            await Assert.That(ownerQuality.Rows.Sum(row => (long)row[countColumn]!)).IsEqualTo(1L);
            await Assert.That(ownerQuality.Rows.Single()[qualityVersion]).IsEqualTo("2.1.9");
            await Assert.That(copyReport.Tables.Single(x => x.Name == "claude_usage").Rows.Count).IsEqualTo(0);

            await Assert.That(
                copyReport.Tables.Single(x => x.Name == "capture_quality").Rows.Sum(row => (long)row[countColumn]!)
            ).IsEqualTo(
                0L
            );

            ReportSelection sourceTime = ownerSelection with
            {
                Lower = DateTimeOffset.Parse("2026-12-14T07:59:00Z"),
                Upper = DateTimeOffset.Parse("2026-12-14T08:01:00Z"),
                Actor = "claude:" + ownerId
            };

            await Assert.That(
                TraceReports.Build("tokens", snapshot, sourceTime, "jsonl").Tables.Single(x => x.Name == "claude_usage").Rows.Count
            ).IsEqualTo(
                1
            );

            await Assert.That(
                TraceReports.Build(
                    "tokens",
                    snapshot,
                    sourceTime with
                    {
                        Actor = "claude:" + copyId
                    },
                    "jsonl"
                ).Tables.Single(
                    x => x.Name == "claude_usage"
                ).Rows.Count
            ).IsEqualTo(
                0
            );

            await Assert.That(
                db.Query("raw", "SELECT COUNT(*) FROM token_captures WHERE usage_identity LIKE '%req-origin'").Rows.Single()[0]
            ).IsEqualTo(
                2L
            );

            TraceEvent Unresolved(string session) => new()
            {
                Session = session,
                Actor = session,
                Source = "claude",
                Type = "token-usage",
                UsageIdentity = "claude:unresolved:request:shared",
                UsageRevision = 1,
                UsageJson = "{\"input_tokens\":4,\"output_tokens\":1}",
                CaptureStatus = "complete",
                TimestampUtc = DateTimeOffset.Parse("2026-12-14T08:02:00Z")
            };

            TraceEvent UnresolvedCapture(string session) => new()
            {
                Session = session,
                Actor = session,
                Source = "claude",
                Type = "token-capture",
                UsageIdentity = "claude:unresolved:request:shared",
                CaptureStatus = "complete",
                TimestampUtc = DateTimeOffset.Parse("2026-12-14T08:02:00Z")
            };

            TraceSnapshot unresolved = TraceSnapshot.Build(
                [
                    new StoredEvent(1, Unresolved("claude:session-a")),
                    new StoredEvent(2, UnresolvedCapture("claude:session-a")),
                    new StoredEvent(3, Unresolved("claude:session-z")),
                    new StoredEvent(4, UnresolvedCapture("claude:session-z"))
                ]
            );

            using AnalyticalDatabase unresolvedDb = new(unresolved);

            await Assert.That(unresolvedDb.Query("probe", "SELECT COUNT(*) FROM claude_usage").Rows.Single()[0]).IsEqualTo(
                0L
            );

            ReportTable unresolvedQuality = TraceReports.Build(
                "tokens",
                unresolved,
                ReportSelection.Unfiltered,
                "jsonl"
            )
                .Tables.Single(
                    x => x.Name == "capture_quality"
                );

            int unresolvedStatus = unresolvedQuality.Columns.ToList().IndexOf("capture_status");

            await Assert.That(unresolvedQuality.Rows.Single()[unresolvedStatus]).IsEqualTo("partial");
            await Assert.That(unresolvedQuality.Rows.Single()[countColumn]).IsEqualTo(1L);
        }
    }

    [Test]
    public async Task ClaudeQualityPreservesAuthoritativeNullProvenanceAcrossReplayCopies()
    {
        foreach (bool ownerFirst in new[] { true, false })
        {
            string ownerSession = "claude:session-a";
            string copySession = "claude:session-z";

            TraceEvent Owner() => new()
            {
                Session = ownerSession,
                Actor = ownerSession,
                Source = "claude",
                Type = "token-usage",
                UsageIdentity = "claude:request:provenance",
                UsageRevision = 1,
                UsageJson = "{\"input_tokens\":10,\"output_tokens\":9}",
                CaptureStatus = "complete",
                NativeOriginSessionId = "session-a",
                TimestampUtc = DateTimeOffset.Parse("2026-12-16T08:00:00Z")
            };

            TraceEvent Copy() => new()
            {
                Session = copySession,
                Actor = copySession,
                Source = "claude",
                Type = "token-usage",
                UsageIdentity = "claude:request:provenance",
                UsageRevision = 2,
                UsageJson = "{\"input_tokens\":10,\"output_tokens\":2}",
                CaptureStatus = "complete",
                NativeOriginSessionId = "session-a",
                UsageTimestampUtc = DateTimeOffset.Parse("2026-12-16T09:00:00Z"),
                ProviderVersion = "copy-version",
                AgentTraceVersion = "copy-agenttrace",
                TimestampUtc = DateTimeOffset.Parse("2026-12-16T10:00:00Z")
            };

            TraceEvent[] observations = ownerFirst ? [Owner(), Copy()] : [Copy(), Owner()];

            TraceSnapshot snapshot = TraceSnapshot.Build(
                observations.Select((e, i) => new StoredEvent(i + 1, e)).ToArray()
            );

            using AnalyticalDatabase db = new(snapshot);

            var usage = db.Query(
                "effective",
                "SELECT session,actor,provider_version,source_time_utc,captured_utc,output_tokens FROM claude_usage"
            ).Rows.Single();

            await Assert.That(usage[0]).IsEqualTo(ownerSession);
            await Assert.That(usage[1]).IsEqualTo(ownerSession);
            await Assert.That(usage[2]).IsNull();
            await Assert.That(usage[3]).IsNull();
            await Assert.That(usage[4]).IsEqualTo("2026-12-16T08:00:00.0000000Z");
            await Assert.That(usage[5]).IsEqualTo(9L);

            ReportSelection ownerScope = ReportSelection.Unfiltered with
            {
                Scope = SessionScopeKind.Explicit,
                SessionKey = ownerSession,
                ScopeDescription = "owner"
            };

            ReportSelection copyScope = ownerScope with
            {
                SessionKey = copySession,
                ScopeDescription = "copy"
            };

            ReportDocument ownerReport = TraceReports.Build("tokens", snapshot, ownerScope, "jsonl");
            ReportDocument copyReport = TraceReports.Build("tokens", snapshot, copyScope, "jsonl");
            ReportTable ownerQuality = ownerReport.Tables.Single(x => x.Name == "capture_quality");
            ReportTable copyQuality = copyReport.Tables.Single(x => x.Name == "capture_quality");
            int countIndex = ownerQuality.Columns.ToList().IndexOf("capture_records");
            int versionIndex = ownerQuality.Columns.ToList().IndexOf("provider_version");
            int traceVersionIndex = ownerQuality.Columns.ToList().IndexOf("agenttrace_version");

            await Assert.That(ownerQuality.Rows.Sum(row => (long)row[countIndex]!)).IsEqualTo(1L);
            await Assert.That(ownerQuality.Rows.Single()[versionIndex]).IsEqualTo("(unknown)");
            await Assert.That(ownerQuality.Rows.Single()[traceVersionIndex]).IsEqualTo("(unknown)");
            await Assert.That(copyQuality.Rows.Sum(row => (long)row[countIndex]!)).IsEqualTo(0L);

            foreach (var (lower, upper, expected) in new[]
            {
                ("2026-12-16T07:59:00Z", "2026-12-16T08:01:00Z", 1),
                ("2026-12-16T08:59:00Z", "2026-12-16T09:01:00Z", 0)
            })
            {
                ReportSelection window = ownerScope with
                {
                    Lower = DateTimeOffset.Parse(lower),
                    Upper = DateTimeOffset.Parse(upper)
                };

                ReportDocument report = TraceReports.Build("tokens", snapshot, window, "jsonl");

                await Assert.That(report.Tables.Single(x => x.Name == "claude_usage").Rows.Count).IsEqualTo(expected);

                await Assert.That(
                    report.Tables.Single(x => x.Name == "capture_quality").Rows.Sum(row => (long)row[countIndex]!)
                )
                    .IsEqualTo(
                        (long)expected
                    );
            }

            ReportSelection actorFilter = ownerScope with
            {
                Actor = copySession
            };

            await Assert.That(
                TraceReports.Build("tokens", snapshot, actorFilter, "jsonl").Tables.Single(
                    x => x.Name == "claude_usage"
                ).Rows.Count
            )
                .IsEqualTo(
                    0
                );

            await Assert.That(
                TraceReports.Build("tokens", snapshot, actorFilter, "jsonl").Tables.Single(
                    x => x.Name == "capture_quality"
                ).Rows.Sum(
                    row => (long)row[countIndex]!
                )
            )
                .IsEqualTo(
                    0L
                );
        }
    }

    [Test]
    public async Task ClaudeOwnershipExclusionsRemainUnattributedPartialQuality()
    {
        TraceEvent Usage(
            string session,
            string actor,
            string identity,
            string? origin
        ) => new()
        {
            Session = session,
            Actor = actor,
            Source = "claude",
            Type = "token-usage",
            UsageIdentity = identity,
            UsageRevision = 1,
            UsageJson = "{\"input_tokens\":4,\"output_tokens\":1}",
            CaptureStatus = "complete",
            NativeOriginSessionId = origin,
            TimestampUtc = DateTimeOffset.Parse("2026-12-16T08:02:00Z")
        };

        async Task AssertExcluded(params TraceEvent[] events)
        {
            TraceSnapshot snapshot = TraceSnapshot.Build(events.Select((e, i) => new StoredEvent(i + 1, e)).ToArray());
            using AnalyticalDatabase db = new(snapshot);

            ReportTable allQuality = TraceReports.Build("tokens", snapshot, ReportSelection.Unfiltered, "jsonl")
                .Tables.Single(
                    x => x.Name == "capture_quality"
                );

            int count = allQuality.Columns.ToList().IndexOf("capture_records");
            int status = allQuality.Columns.ToList().IndexOf("capture_status");

            await Assert.That(db.Query("probe", "SELECT COUNT(*) FROM claude_usage").Rows.Single()[0]).IsEqualTo(0L);
            await Assert.That(allQuality.Rows.Count).IsEqualTo(1);
            await Assert.That(allQuality.Rows.Single()[status]).IsEqualTo("partial");
            await Assert.That(allQuality.Rows.Single()[count]).IsEqualTo(1L);

            await Assert.That(db.Query("probe", "SELECT COUNT(*) FROM token_captures").Rows.Single()[0]).IsEqualTo(
                (long)events.Length
            );

            var decision = db.Query(
                "probe",
                "SELECT session,actor,source_time_utc,capture_time_utc,provider_version,agenttrace_version FROM effective_token_decisions"
            ).Rows.Single();

            await Assert.That(decision[0]).IsNull();
            await Assert.That(decision[1]).IsNull();
            await Assert.That(decision[2]).IsNull();
            await Assert.That(decision[3]).IsEqualTo("2026-12-16T08:02:00.0000000Z");
            await Assert.That(decision[4]).IsNull();
            await Assert.That(decision[5]).IsNull();

            var attributed = TraceReports.Build(
                "tokens",
                snapshot,
                ReportSelection.Unfiltered with
                {
                    Scope = SessionScopeKind.Explicit,
                    SessionKey = events[0].Session,
                    ScopeDescription = "observing session"
                },
                "jsonl"
            ).Tables.Single(
                x => x.Name == "capture_quality"
            );

            await Assert.That(attributed.Rows.Sum(row => (long)row[count]!)).IsEqualTo(0L);

            ReportSelection timestampWindow = ReportSelection.Unfiltered with
            {
                Lower = DateTimeOffset.Parse("2026-12-16T08:01:59Z"),
                Upper = DateTimeOffset.Parse("2026-12-16T08:02:01Z")
            };

            ReportTable timedQuality = TraceReports.Build("tokens", snapshot, timestampWindow, "jsonl")
                .Tables.Single(
                    x => x.Name == "capture_quality"
                );

            await Assert.That(timedQuality.Rows.Sum(row => (long)row[count]!)).IsEqualTo(1L);
            await Assert.That(timedQuality.Rows.Single()[status]).IsEqualTo("partial");
        }

        await AssertExcluded(Usage("claude:observer", "claude:observer", "claude:unmapped", "not-attached"));

        await AssertExcluded(
            Usage("claude:shared", "claude:shared:agent-a", "claude:multi-actor", null),
            Usage("claude:shared", "claude:shared:agent-b", "claude:multi-actor", null)
        );
    }

    [Test]
    public async Task ClaudeCaptureRecoveryFollowsTheAuthoritativeOwnerStream()
    {
        const string identity = "claude:request:owner-recovery";
        const string ownerSession = "claude:owner";

        TraceEvent Observation(
            string session,
            string actor,
            string status,
            long revision,
            string? origin,
            DateTimeOffset captured,
            DateTimeOffset? sourceTime = null
        ) => new()
        {
            Session = session,
            Actor = actor,
            Source = "claude",
            Type = "token-usage",
            UsageIdentity = identity,
            UsageRevision = revision,
            UsageJson = "{\"input_tokens\":10,\"output_tokens\":9}",
            CaptureStatus = status,
            NativeOriginSessionId = origin,
            TimestampUtc = captured,
            UsageTimestampUtc = sourceTime
        };

        async Task AssertCounts(
            TraceSnapshot snapshot,
            long partial,
            long complete,
            long recovered
        )
        {
            ReportTable quality = TraceReports.Build("tokens", snapshot, ReportSelection.Unfiltered, "jsonl")
                .Tables.Single(
                    x => x.Name == "capture_quality"
                );

            int statusColumn = quality.Columns.ToList().IndexOf("capture_status");
            int countColumn = quality.Columns.ToList().IndexOf("capture_records");
            var counts = quality.Rows.ToDictionary(row => (string)row[statusColumn]!, row => (long)row[countColumn]!);

            await Assert.That(quality.Rows.Sum(row => (long)row[countColumn]!)).IsEqualTo(1L);
            await Assert.That(counts.GetValueOrDefault("partial")).IsEqualTo(partial);
            await Assert.That(counts.GetValueOrDefault("complete")).IsEqualTo(complete);
            await Assert.That(counts.GetValueOrDefault("recovered")).IsEqualTo(recovered);
        }

        TraceEvent original = Observation(
            ownerSession,
            ownerSession,
            "complete",
            2,
            "owner",
            DateTimeOffset.Parse("2026-12-16T08:00:00Z"),
            DateTimeOffset.Parse("2026-12-16T08:00:00Z")
        );

        TraceSnapshot beforeReplay = TraceSnapshot.Build([new StoredEvent(1, original)]);

        await AssertCounts(beforeReplay, partial: 0, complete: 1, recovered: 0);

        TraceEvent copiedIncomplete = Observation(
            "claude:copy",
            "claude:copy:agent",
            "partial",
            1,
            "owner",
            DateTimeOffset.Parse("2026-12-16T08:01:00Z"),
            DateTimeOffset.Parse("2026-12-16T08:01:00Z")
        );

        TraceSnapshot afterIncompleteReplay = TraceSnapshot.Build(
            [new StoredEvent(1, original), new StoredEvent(2, copiedIncomplete)]
        );

        await AssertCounts(afterIncompleteReplay, partial: 0, complete: 1, recovered: 0);

        TraceEvent ownerIncomplete = Observation(
            ownerSession,
            ownerSession,
            "partial",
            1,
            "owner",
            DateTimeOffset.Parse("2026-12-16T07:59:00Z"),
            DateTimeOffset.Parse("2026-12-16T07:59:00Z")
        );

        TraceEvent ownerComplete = Observation(
            ownerSession,
            ownerSession,
            "complete",
            2,
            "owner",
            DateTimeOffset.Parse("2026-12-16T08:00:00Z"),
            DateTimeOffset.Parse("2026-12-16T08:00:00Z")
        );

        TraceSnapshot recoveredOwner = TraceSnapshot.Build(
            [new StoredEvent(1, ownerIncomplete), new StoredEvent(2, ownerComplete)]
        );

        await AssertCounts(recoveredOwner, partial: 0, complete: 0, recovered: 1);
    }

    [Test]
    public async Task CodexResponseRecordsAreAdditiveAndReplaySafe()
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
            CodexMeta() + "\n" + CodexResponse("r1", 100, 80, 10, 4, 110, 20, "model-a") + "\n" + CodexResponse(
                "r1",
                100,
                80,
                10,
                4,
                110,
                20,
                "model-a"
            ) + "\n" + CodexResponse("r2", 50, 20, 8, 2, 58, 5, "model-b") + "\n" + CodexResponse(
                "r3",
                10,
                10,
                1,
                0,
                11,
                0,
                null
            ) + "\n" + CodexContextGauge(999_999) + "\n"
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

        await Assert.That(rows.Count).IsEqualTo(3);
        await Assert.That(rows.Sum(row => int.Parse(row["input_tokens"]))).IsEqualTo(160);
        await Assert.That(rows.Sum(row => int.Parse(row["cached_input_tokens"]))).IsEqualTo(110);
        await Assert.That(rows.Sum(row => int.Parse(row["cache_write_input_tokens"]))).IsEqualTo(25);
        await Assert.That(rows.Sum(row => int.Parse(row["reasoning_output_tokens"]))).IsEqualTo(6);
        await Assert.That(rows.Sum(row => int.Parse(row["total_tokens"]))).IsEqualTo(179);
        await Assert.That(rows.Any(row => row["model"] == "model-a")).IsTrue();
        await Assert.That(rows.Any(row => row["model"] == "model-b")).IsTrue();
        await Assert.That(rows.Any(row => row["model"] == "(unknown)")).IsTrue();

        var context = ReportTables.Rows(tokens.Stdout, "codex_context_capacity").Single();

        await Assert.That(context["maximum_observed_context_window"]).IsEqualTo("999999");

        ProcessResult nativeIds = await fx.Cli(
            repo,
            "sql",
            "SELECT COUNT(*) AS n FROM codex_usage WHERE native_thread_id='codex-thread-1' AND native_session_id='root-thread' AND native_turn_id='turn-1' AND native_root_turn_id='turn-1' AND native_response_id='r2'",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(ReportTables.Rows(nativeIds.Stdout, "result-1").Single()["n"]).IsEqualTo("1");

        using JsonDocument export = await fx.Export(repo, "codex:codex-thread-1");

        await Assert.That(export.RootElement.GetProperty("events").GetArrayLength()).IsEqualTo(6);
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

        File.AppendAllText(
            transcript,
            ClaudeLine("stable-request", "stable-message", 10, 4, "private", "2026-12-14T08:01:00Z") + "\n"
        );

        await Assert.That((await fx.Ingest("claude", stop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult recovered = await fx.Cli(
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
            ReportTables.Rows(recovered.Stdout, "capture_quality").Any(row => row["capture_status"] == "recovered")
        ).IsTrue();

        ProcessResult history = await fx.Cli(
            repo,
            "sql",
            "SELECT COUNT(*) AS n FROM token_captures WHERE capture_status='partial' AND usage_identity LIKE '%stable-request'",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(ReportTables.Rows(history.Stdout, "result-1").Single()["n"]).IsEqualTo("1");
    }

    [Test]
    public async Task CompletedClaudeAssistantWithUnknownShapeCreatesSanitizedFailure()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("claude-unknown-completion");
        string transcript = Path.Combine(fx.Root, "unknown-shape.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("claude", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", start, repo)).ExitCode).IsEqualTo(0);

        File.AppendAllText(
            transcript,
            "{\"type\":\"assistant\",\"stopReason\":\"end_turn\",\"version\":\"2.1.0\",\"sessionId\":\"claude-sess-1\"}\n"
        );

        JsonObject stop = HookFixture.Payload("claude", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("claude", stop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult sql = await fx.Cli(
            repo,
            "sql",
            "SELECT capture_status,capture_reason,provider_version FROM token_captures",
            "--format",
            "json",
            "--repo",
            repo
        );

        var capture = ReportTables.Rows(sql.Stdout, "result-1").Single();

        await Assert.That(capture["capture_status"]).IsEqualTo("failed");
        await Assert.That(capture["capture_reason"]).IsEqualTo("completed-assistant-shape-unrecognized");
        await Assert.That(capture["provider_version"]).IsEqualTo("2.1.0");
    }

    [Test]
    public async Task SqlitePartialTailAndConcurrentRetryPersistOneEffectiveRequest()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("sqlite-tokens", gitignore: null);

        fx.ConfigureSqlite(repo, "claude-usage", Path.Combine(fx.Root, "trace.db"));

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

        await Assert.That(export.RootElement.GetProperty("events").GetArrayLength()).IsEqualTo(4);

        ProcessResult coverage = await fx.Cli(
            repo,
            "sql",
            "SELECT COUNT(DISTINCT capture_identity) AS identities,COUNT(*) AS observations FROM token_captures WHERE capture_identity LIKE 'backlog:%'",
            "--format",
            "json",
            "--repo",
            repo
        );

        var coverageRow = ReportTables.Rows(coverage.Stdout, "result-1").Single();

        await Assert.That(coverageRow["identities"]).IsEqualTo("1");
        await Assert.That(coverageRow["observations"]).IsEqualTo("2");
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

        subStart["agent_id"] = "agent-abc123";

        await Assert.That((await fx.Ingest("claude", subStart, repo)).ExitCode).IsEqualTo(0);

        File.AppendAllText(
            parentPath,
            ClaudeLine("req-unrelated-parent", "msg-parent-2", 99, 99, "not-for-child") + "\n"
        );

        File.AppendAllText(
            childPath,
            inherited + "\n" + ClaudeLine("req-child", "msg-child", 12, 8, "private-child", agentId: "agent-abc123") + "\n"
        );

        JsonObject subStop = HookFixture.Payload("claude", "subagentStop", repo);

        subStop["agent_id"] = "agent-abc123";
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
        stop.Remove("transcript_path");
        stop["turn_id"] = "turn-missing";
        await Assert.That((await fx.Ingest("codex", stop, repo)).ExitCode).IsEqualTo(0);

        ProcessResult sql = await fx.Cli(
            repo,
            "sql",
            "SELECT provider,provider_version,capture_status,capture_reason FROM token_captures WHERE capture_reason='transcript-path-missing'",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(sql.ExitCode).IsEqualTo(0);

        var capture = ReportTables.Rows(sql.Stdout, "result-1").Single();

        await Assert.That(capture["provider"]).IsEqualTo("codex");
        await Assert.That(capture["capture_status"]).IsEqualTo("failed");
        await Assert.That(capture["capture_reason"]).IsEqualTo("transcript-path-missing");

        File.AppendAllText(
            transcript,
            CodexResponse("late-response", 6, 2, 1, 0, 7, 0, "model-a", "turn-missing") + "\n"
        );

        stop["transcript_path"] = transcript;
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

        await Assert.That(
            ReportTables.Rows(tokens.Stdout, "capture_quality").Any(row => row["capture_status"] == "recovered")
        ).IsTrue();

        ProcessResult history = await fx.Cli(
            repo,
            "sql",
            "SELECT COUNT(*) AS n FROM token_captures WHERE capture_status='failed' AND capture_reason IN ('completed-turn-missing-response-usage','transcript-path-missing')",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(ReportTables.Rows(history.Stdout, "result-1").Single()["n"]).IsEqualTo("1");
    }

    [Test]
    public async Task CodexPendingSuffixResumesAfterBoundedStreamLockContention()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-bounded-progress");
        string transcript = Path.Combine(fx.Root, "codex-bounded.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("codex", start, repo)).ExitCode).IsEqualTo(0);

        JsonObject stop = HookFixture.Payload("codex", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        stop["turn_id"] = "turn-1";

        string session = "codex:codex-thread-1";
        string actor = session;

        string key = Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes("codex\n" + session + "\n" + actor + "\n" + Path.GetFullPath(transcript))
            )
        ).ToLowerInvariant();

        TraceService trace = new(repo);
        string lockDirectory = Path.Combine(trace.TokenStateDirectory, "response-cursors", "locks");

        Directory.CreateDirectory(lockDirectory);

        var timer = System.Diagnostics.Stopwatch.StartNew();

        using (new SessionLock(lockDirectory, key))
        {
            HookIngestOutcome contended = NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath);

            await Assert.That(contended.Warning).IsNull();
        }

        await Assert.That(timer.Elapsed < TimeSpan.FromSeconds(2)).IsTrue();

        StringBuilder suffix = new();

        for (int i = 0; i < 80; i++)
        {
            suffix.AppendLine(CodexResponse("bounded-" + i, 1, 0, 1, 0, 2, 0));
        }

        File.AppendAllText(transcript, CodexMeta() + "\n" + suffix);

        for (int attempt = 0; attempt < 6; attempt++)
        {
            await Assert.That((await fx.Ingest("codex", stop, repo)).ExitCode).IsEqualTo(0);
        }

        ProcessResult sql = await fx.Cli(
            repo,
            "sql",
            "SELECT SUM(input_tokens) AS n FROM codex_usage",
            "--format",
            "json",
            "--repo",
            repo
        );

        await Assert.That(ReportTables.Rows(sql.Stdout, "result-1").Single()["n"]).IsEqualTo("80");
    }

    [Test]
    public async Task CodexSqliteStoreLockContentionDefersCheckpointUntilDurableRetry()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-sqlite-lock", gitignore: null);

        string settings = fx.ConfigureSqlite(repo, "codex-lock", Path.Combine(fx.Root, "trace.db"));

        string transcript = Path.Combine(fx.Root, "codex-sqlite-lock.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That((await fx.Ingest("codex", start, repo)).ExitCode).IsEqualTo(0);

        File.AppendAllText(
            transcript,
            CodexMeta() + "\n" + CodexResponse("sqlite-lock-response", 5, 2, 1, 0, 6, 0) + "\n"
        );

        JsonObject stop = HookFixture.Payload("codex", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        stop["turn_id"] = "turn-1";

        string session = "codex:codex-thread-1";
        string storeLockDirectory = TraceRepository.Open(TraceRepository.Resolve(repo, settings)).Store.LockDirectory;
        var timer = System.Diagnostics.Stopwatch.StartNew();

        using (new SessionLock(storeLockDirectory, session))
        {
            HookIngestOutcome contended = NativeHookRecorder.Ingest("codex", stop.ToJsonString(), settings);

            await Assert.That(contended.Warning).IsNull();
        }

        await Assert.That(timer.Elapsed < TimeSpan.FromSeconds(2)).IsTrue();

        HookIngestOutcome retry = NativeHookRecorder.Ingest("codex", stop.ToJsonString(), settings);

        await Assert.That(retry.Warning).IsNull();

        ProcessResult sql = await fx.Cli(
            repo,
            "sql",
            "SELECT COUNT(*) AS n,SUM(input_tokens) AS tokens FROM codex_usage",
            "--format",
            "json",
            "--repo",
            repo
        );

        var row = ReportTables.Rows(sql.Stdout, "result-1").Single();

        await Assert.That(row["n"]).IsEqualTo("1");
        await Assert.That(row["tokens"]).IsEqualTo("5");
    }

    [Test]
    public async Task CodexUnknownMetricStaysNullAndIncompleteRevisionStaysPartial()
    {
        TraceEvent incomplete = new()
        {
            Session = "codex:thread",
            Actor = "codex:thread",
            Source = "codex",
            Type = "token-usage",
            UsageIdentity = "codex:response:thread:unknown",
            UsageRevision = 1,
            NativeThreadId = "thread",
            NativeResponseId = "unknown",
            UsageJson = "{\"input_tokens\":\"unknown\",\"output_tokens\":4}",
            CaptureStatus = "partial",
            TimestampUtc = DateTimeOffset.UtcNow
        };

        using AnalyticalDatabase db = new(TraceSnapshot.Build([new StoredEvent(1, incomplete)]));

        await Assert.That(db.Query("probe", "SELECT input_tokens FROM codex_usage").Rows.Single()[0]).IsNull();
        await Assert.That(db.Query("probe", "SELECT output_tokens FROM codex_usage").Rows.Single()[0]).IsEqualTo(4L);

        await Assert.That(db.Query("probe", "SELECT capture_status FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            "partial"
        );
    }

    [Test]
    public async Task CaptureQualityUsesLatestBacklogAndConflictingCodexDecision()
    {
        TraceEvent Capture(string status, long second) => new()
        {
            Session = "codex:thread",
            Actor = "codex:thread",
            Source = "codex",
            Type = "token-capture",
            CaptureIdentity = "backlog:stream",
            CaptureStatus = status,
            TimestampUtc = DateTimeOffset.Parse("2026-12-14T08:00:00Z").AddSeconds(second)
        };

        TraceEvent Usage(long seq, int input) => new()
        {
            Session = "codex:thread",
            Actor = "codex:thread",
            Source = "codex",
            Type = "token-usage",
            UsageIdentity = "codex:response:thread:conflict",
            UsageRevision = seq,
            NativeThreadId = "thread",
            NativeTurnId = "turn",
            NativeResponseId = "conflict",
            UsageJson = "{\"input_tokens\":" + input + ",\"cached_input_tokens\":0,\"output_tokens\":5,\"reasoning_output_tokens\":0,\"total_tokens\":15}",
            CaptureStatus = "complete",
            UsageModel = "model-a",
            TimestampUtc = DateTimeOffset.Parse("2026-12-14T08:00:00Z").AddSeconds(seq)
        };

        TraceSnapshot snapshot = TraceSnapshot.Build(
            [
                new StoredEvent(1, Capture("partial", 1)),
                new StoredEvent(2, Capture("complete", 2)),
                new StoredEvent(3, Capture("partial", 3)),
                new StoredEvent(4, Usage(1, 10)),
                new StoredEvent(5, Usage(2, 20))
            ]
        );

        ReportDocument report = TraceReports.Build("tokens", snapshot, ReportSelection.Unfiltered, "jsonl");
        ReportTable quality = report.Tables.Single(x => x.Name == "capture_quality");
        int statusColumn = quality.Columns.ToList().IndexOf("capture_status");
        int countColumn = quality.Columns.ToList().IndexOf("capture_records");

        await Assert.That(quality.Rows.Count).IsEqualTo(1);
        await Assert.That(quality.Rows.Single()[statusColumn]).IsEqualTo("partial");
        await Assert.That(quality.Rows.Single()[countColumn]).IsEqualTo(2L);

        using AnalyticalDatabase db = new(snapshot);

        await Assert.That(db.Query("probe", "SELECT capture_status FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            "partial"
        );

        TraceSnapshot drained = TraceSnapshot.Build(
            [
                new StoredEvent(1, Capture("partial", 1)),
                new StoredEvent(2, Capture("complete", 2)),
                new StoredEvent(3, Capture("partial", 3)),
                new StoredEvent(4, Usage(1, 10)),
                new StoredEvent(5, Usage(2, 20)),
                new StoredEvent(6, Capture("complete", 4))
            ]
        );

        ReportDocument afterDrain = TraceReports.Build("tokens", drained, ReportSelection.Unfiltered, "jsonl");
        ReportTable afterQuality = afterDrain.Tables.Single(x => x.Name == "capture_quality");
        var counts = afterQuality.Rows.ToDictionary(row => (string)row[statusColumn]!, row => (long)row[countColumn]!);

        await Assert.That(counts.GetValueOrDefault("partial")).IsEqualTo(1L);
        await Assert.That(counts.GetValueOrDefault("recovered")).IsEqualTo(1L);
        await Assert.That(counts.GetValueOrDefault("complete")).IsEqualTo(0L);

        using AnalyticalDatabase history = new(drained);

        await Assert.That(history.Query("probe", "SELECT COUNT(*) FROM token_captures").Rows.Single()[0]).IsEqualTo(6L);
    }

    [Test]
    public async Task CodexOversizedRecordDoesNotBlockFollowingUsage()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-oversized-progress");
        string transcript = Path.Combine(fx.Root, "oversized.jsonl");

        File.WriteAllText(transcript, string.Empty);

        JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That(NativeHookRecorder.Ingest("codex", start.ToJsonString(), fx.SettingsPath).Warning).IsNull();

        File.AppendAllText(
            transcript,
            "{\"type\":\"tool_output\",\"payload\":\"" + new string('x', 524288) + "\"}\n"
                + CodexResponse("after-oversized", 7, 0, 3, 0, 10, 0) + "\n"
        );

        JsonObject stop = HookFixture.Payload("codex", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        stop["turn_id"] = "turn-1";

        for (int i = 0; i < 5; i++)
        {
            await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();
        }

        var store = TraceRepository.Open(repo).Store;
        using AnalyticalDatabase db = new(TraceSnapshot.Build(store.ReadAll()));

        await Assert.That(db.Query("probe", "SELECT SUM(input_tokens) FROM codex_usage").Rows.Single()[0]).IsEqualTo(7L);

        await Assert.That(
            db.Query(
                "probe",
                "SELECT COUNT(*) FROM token_captures WHERE capture_reason='oversized-transcript-record-skipped'"
            ).Rows.Single()[0]
        ).IsNotEqualTo(
            0L
        );
    }

    [Test]
    public async Task CodexNormalIngestionKeepsCoveragePendingUntilTailAndSkipDrain()
    {
        using HookFixture fx = new();

        async Task Exercise(
            string name,
            string incompleteText,
            string completion,
            long partialBeforeDrain
        )
        {
            string repo = fx.NewRepo(name);
            string transcript = Path.Combine(fx.Root, name + ".jsonl");
            string settings = Path.Combine(fx.Root, name + "-settings.json");

            File.WriteAllText(transcript, string.Empty);

            JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

            start["transcript_path"] = transcript;
            await Assert.That(NativeHookRecorder.Ingest("codex", start.ToJsonString(), settings).Warning).IsNull();
            File.AppendAllText(transcript, incompleteText);

            JsonObject sessionEnd = HookFixture.Payload("codex", "sessionStart", repo);
            sessionEnd["hook_event_name"] = "SessionEnd";

            sessionEnd["hook_event_name"] = "SessionEnd";
            sessionEnd["transcript_path"] = transcript;
            await Assert.That(NativeHookRecorder.Ingest("codex", sessionEnd.ToJsonString(), settings).Warning).IsNull();

            var beforeStore = TraceRepository.Open(repo).Store;
            TraceSnapshot before = TraceSnapshot.Build(beforeStore.ReadAll());
            using AnalyticalDatabase beforeDb = new(before);

            ReportTable beforeQuality = TraceReports.Build("tokens", before, ReportSelection.Unfiltered, "jsonl")
                .Tables.Single(
                    x => x.Name == "capture_quality"
                );

            int beforeStatus = beforeQuality.Columns.ToList().IndexOf("capture_status");
            int beforeCount = beforeQuality.Columns.ToList().IndexOf("capture_records");

            var beforeCounts = beforeQuality.Rows.ToDictionary(
                row => (string)row[beforeStatus]!,
                row => (long)row[beforeCount]!
            );

            await Assert.That(beforeCounts.GetValueOrDefault("partial")).IsEqualTo(partialBeforeDrain);
            await Assert.That(beforeCounts.GetValueOrDefault("complete")).IsEqualTo(0L);
            await Assert.That(beforeCounts.GetValueOrDefault("recovered")).IsEqualTo(0L);

            var pendingIdentities = before.Sessions.SelectMany(session => session.Events)
                .Select(item => item.Event)
                .Where(
                    e => e.Type == "token-capture" && e.CaptureReason == "usage-backlog-pending"
                )
                .Select(
                    e => e.CaptureIdentity
                )
                .Distinct()
                .ToArray();

            await Assert.That(pendingIdentities.Length).IsEqualTo(1);
            await Assert.That(pendingIdentities[0]).IsNotNull();

            File.AppendAllText(transcript, completion);
            HookIngestOutcome recovered = NativeHookRecorder.Ingest("codex", sessionEnd.ToJsonString(), settings);
            await Assert.That(recovered.Recorded).IsTrue();
            await Assert.That(recovered.Warning).IsNull();

            var afterStore = TraceRepository.Open(repo).Store;
            TraceSnapshot after = TraceSnapshot.Build(afterStore.ReadAll());
            using AnalyticalDatabase afterDb = new(after);

            ReportTable afterQuality = TraceReports.Build("tokens", after, ReportSelection.Unfiltered, "jsonl")
                .Tables.Single(
                    x => x.Name == "capture_quality"
                );

            int afterStatus = afterQuality.Columns.ToList().IndexOf("capture_status");
            int afterCount = afterQuality.Columns.ToList().IndexOf("capture_records");

            var afterCounts = afterQuality.Rows.ToDictionary(
                row => (string)row[afterStatus]!,
                row => (long)row[afterCount]!
            );


            await Assert.That(afterCounts.GetValueOrDefault("partial")).IsEqualTo(partialBeforeDrain - 1);
            await Assert.That(afterCounts.GetValueOrDefault("complete")).IsEqualTo(1L);
            await Assert.That(afterCounts.GetValueOrDefault("recovered")).IsEqualTo(1L);
            await Assert.That(afterDb.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(1L);

            var coverage = after.Sessions.SelectMany(session => session.Events)
                .Select(item => item.Event)
                .Where(
                    e => e.Type == "token-capture" && e.CaptureIdentity == pendingIdentities[0]
                )
                .ToArray();

            await Assert.That(coverage.Any(e => e.CaptureStatus == "partial")).IsTrue();
            await Assert.That(coverage[^1].CaptureStatus).IsEqualTo("complete");
        }

        string response = CodexResponse("completed-tail", 6, 2, 1, 0, 7, 0);

        await Exercise("codex-incomplete-tail", response[..^3], response[^3..] + "\n", partialBeforeDrain: 1);

        string oversizedStart = "{\"type\":\"tool_output\",\"payload\":\"" + new string('x', 300_000);

        await Exercise(
            "codex-unfinished-skip",
            oversizedStart,
            "\"}\n" + CodexResponse("after-skip", 7, 0, 3, 0, 10, 0) + "\n",
            partialBeforeDrain: 2
        );
    }

    [Test]
    public async Task CodexBaselineFreezesAtAttachmentAndPendingCoverageResolvesOnDrain()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-frozen-baseline");
        string transcript = Path.Combine(fx.Root, "frozen.jsonl");

        File.WriteAllText(
            transcript,
            string.Concat(Enumerable.Range(0, 80).Select(i => CodexResponse("old-" + i, 50, 0, 1, 0, 51, 0) + "\n"))
        );

        JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That(NativeHookRecorder.Ingest("codex", start.ToJsonString(), fx.SettingsPath).Warning).IsNull();

        JsonObject stop = HookFixture.Payload("codex", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        stop["turn_id"] = "turn-1";

        // The first two bounded batches consume 64 inherited records; appending before the final batch must leave
        // the newly observed suffix visible as pending as soon as baseline initialization completes.
        for (int i = 0; i < 1; i++)
        {
            await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();
        }

        File.AppendAllText(transcript, CodexResponse("new-after-attach", 7, 0, 3, 0, 10, 0) + "\n");
        await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();

        using (AnalyticalDatabase pendingDb = new(TraceSnapshot.Build(TraceRepository.Open(repo).Store.ReadAll())))
        {
            await Assert.That(pendingDb.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(
                0L
            );

            await Assert.That(
                pendingDb.Query(
                    "probe",
                    "SELECT COUNT(DISTINCT capture_identity) FROM token_captures WHERE capture_reason='usage-backlog-pending' AND capture_status='partial'"
                ).Rows.Single()[0]
            ).IsEqualTo(
                1L
            );
        }

        for (int i = 0; i < 4; i++)
        {
            await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();
        }

        var store = TraceRepository.Open(repo).Store;
        using AnalyticalDatabase db = new(TraceSnapshot.Build(store.ReadAll()));

        await Assert.That(db.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(1L);
        await Assert.That(db.Query("probe", "SELECT SUM(input_tokens) FROM codex_usage").Rows.Single()[0]).IsEqualTo(7L);

        await Assert.That(db.Query("probe", "SELECT native_response_id FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            "new-after-attach"
        );

        var backlog = TraceSnapshot.Build(store.ReadAll()).Sessions.SelectMany(session => session.Events)
            .Select(
                item => item.Event
            )
            .Where(
                e => e.Type == "token-capture"
                    && e.CaptureIdentity?.StartsWith("backlog:", StringComparison.Ordinal) == true
            )
            .ToArray();

        await Assert.That(backlog.Select(e => e.CaptureIdentity).Distinct().Count()).IsEqualTo(1);
        await Assert.That(backlog[^1].CaptureStatus).IsEqualTo("complete");

        await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();

        var replay = TraceRepository.Open(repo).Store;
        using AnalyticalDatabase replayDb = new(TraceSnapshot.Build(replay.ReadAll()));

        await Assert.That(replayDb.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(1L);

        await Assert.That(replayDb.Query("probe", "SELECT SUM(input_tokens) FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            7L
        );
    }

    [Test]
    public async Task CodexBaselineCompletesStraddlingRecordThenCapturesNewUsage()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-baseline-straddle");
        string transcript = Path.Combine(fx.Root, "straddled.jsonl");
        string inherited = CodexResponse("inherited-partial", 500, 0, 1, 0, 501, 0);

        File.WriteAllText(
            transcript,
            string.Concat(Enumerable.Range(0, 40).Select(i => CodexResponse("old-" + i, 50, 0, 1, 0, 51, 0) + "\n"))
                + "{\"type\":\"session_meta\",\"payload\":{\"cli_version\":\"0.174.0\"}}\n"
                + inherited[..^5]
        );

        JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That(NativeHookRecorder.Ingest("codex", start.ToJsonString(), fx.SettingsPath).Warning).IsNull();

        const int continuationReadBudget = 262_144;
        const int oversizedContinuationBytes = continuationReadBudget * 2;

        File.AppendAllText(transcript, new string('x', oversizedContinuationBytes));

        JsonObject stop = HookFixture.Payload("codex", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;
        stop["turn_id"] = "turn-1";
        await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();

        var pendingStore = TraceRepository.Open(repo).Store;
        TraceSnapshot pending = TraceSnapshot.Build(pendingStore.ReadAll());
        using AnalyticalDatabase pendingDb = new(pending);

        await Assert.That(pendingDb.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(0L);

        await Assert.That(
            pendingDb.Query(
                "probe",
                "SELECT capture_status FROM token_captures WHERE capture_identity LIKE 'baseline:%' ORDER BY event_id DESC LIMIT 1"
            ).Rows.Single()[0]
        ).IsEqualTo(
            "partial"
        );

        ReportDocument pendingReport = TraceReports.Build("tokens", pending, ReportSelection.Unfiltered, "jsonl");
        ReportTable pendingQuality = pendingReport.Tables.Single(x => x.Name == "capture_quality");
        int pendingStatus = pendingQuality.Columns.ToList().IndexOf("capture_status");

        await Assert.That(pendingQuality.Rows.Any(row => Equals(row[pendingStatus], "partial"))).IsTrue();

        File.AppendAllText(
            transcript,
            inherited[^5..] + "\n" + CodexResponse("new-after-straddle", 9, 0, 2, 0, 11, 0) + "\n"
        );

        stop["hook_event_name"] = "SessionEnd";

        int callbackAllowance = (oversizedContinuationBytes / continuationReadBudget) + 2;
        bool delimiterConsumed = false;

        for (int i = 0; i < callbackAllowance && !delimiterConsumed; i++)
        {
            await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();

            var intermediate = TraceRepository.Open(repo).Store;

            delimiterConsumed = TraceSnapshot.Build(intermediate.ReadAll()).Sessions.SelectMany(
                session => session.Events
            )
                .Any(
                    item => item.Event.Source == "codex"
                        && item.Event.Type == "token-capture"
                        && item.Event.CaptureIdentity?.StartsWith("baseline:", StringComparison.Ordinal) == true
                        && item.Event.CaptureStatus == "complete"
                );
        }

        await Assert.That(delimiterConsumed).IsTrue();

        var afterDelimiterStore = TraceRepository.Open(repo).Store;
        TraceSnapshot afterDelimiter = TraceSnapshot.Build(afterDelimiterStore.ReadAll());
        using AnalyticalDatabase afterDelimiterDb = new(afterDelimiter);

        long immediatelyCaptured = Convert.ToInt64(
            afterDelimiterDb.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]
        );

        await Assert.That(immediatelyCaptured is 0L or 1L).IsTrue();

        if (immediatelyCaptured == 0)
        {
            var coverage = TraceSnapshot.Build(afterDelimiterStore.ReadAll()).Sessions.SelectMany(
                session => session.Events
            )
                .Select(
                    item => item.Event
                )
                .Where(
                    e => e.Type == "token-capture" && e.CaptureReason == "usage-backlog-pending"
                )
                .ToArray();

            await Assert.That(coverage.Length > 0).IsTrue();
            await Assert.That(coverage[^1].CaptureStatus).IsEqualTo("partial");
            await Assert.That(coverage.Select(e => e.CaptureIdentity).Distinct().Count()).IsEqualTo(1);
        }

        await Assert.That(
            Convert.ToInt64(
                afterDelimiterDb.Query("probe", "SELECT COUNT(*) FROM token_captures WHERE provider_version='0.174.0'").Rows.Single()[0]
            ) > 0L
        ).IsTrue();

        if (immediatelyCaptured == 0)
        {
            await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();
        }

        var store = TraceRepository.Open(repo).Store;
        using AnalyticalDatabase db = new(TraceSnapshot.Build(store.ReadAll()));

        await Assert.That(db.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(1L);

        await Assert.That(db.Query("probe", "SELECT native_response_id FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            "new-after-straddle"
        );

        await Assert.That(db.Query("probe", "SELECT SUM(input_tokens) FROM codex_usage").Rows.Single()[0]).IsEqualTo(9L);

        await Assert.That(db.Query("probe", "SELECT provider_version FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            "0.174.0"
        );

        var resolvedCoverage = TraceSnapshot.Build(store.ReadAll()).Sessions.SelectMany(session => session.Events)
            .Select(
                item => item.Event
            )
            .Where(
                e => e.Type == "token-capture"
                    && e.CaptureIdentity?.StartsWith("backlog:", StringComparison.Ordinal) == true
            )
            .ToArray();

        await Assert.That(resolvedCoverage.Select(e => e.CaptureIdentity).Distinct().Count()).IsEqualTo(1);
        await Assert.That(resolvedCoverage[^1].CaptureStatus).IsEqualTo("complete");
        await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();

        var replay = TraceRepository.Open(repo).Store;
        using AnalyticalDatabase replayDb = new(TraceSnapshot.Build(replay.ReadAll()));

        await Assert.That(replayDb.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(1L);

        await Assert.That(replayDb.Query("probe", "SELECT SUM(input_tokens) FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            9L
        );
    }

    [Test]
    public async Task CodexOversizedHistoricalBaselineRecordAllowsFollowingUsage()
    {
        using HookFixture fx = new();
        string repo = fx.NewRepo("codex-oversized-baseline");
        string transcript = Path.Combine(fx.Root, "oversized-history.jsonl");

        File.WriteAllText(transcript, new string('h', 300_000) + "\n");

        JsonObject start = HookFixture.Payload("codex", "sessionStart", repo);

        start["transcript_path"] = transcript;
        await Assert.That(NativeHookRecorder.Ingest("codex", start.ToJsonString(), fx.SettingsPath).Warning).IsNull();

        File.AppendAllText(transcript, CodexResponse("new-after-historical-oversize", 9, 0, 2, 0, 11, 0) + "\n");

        JsonObject stop = HookFixture.Payload("codex", "sessionStart", repo);

        stop["hook_event_name"] = "Stop";
        stop["transcript_path"] = transcript;

        for (int i = 0; i < 3; i++)
        {
            await Assert.That(NativeHookRecorder.Ingest("codex", stop.ToJsonString(), fx.SettingsPath).Warning).IsNull();
        }

        var store = TraceRepository.Open(repo).Store;
        using AnalyticalDatabase db = new(TraceSnapshot.Build(store.ReadAll()));

        await Assert.That(db.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(1L);

        await Assert.That(db.Query("probe", "SELECT native_response_id FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            "new-after-historical-oversize"
        );

        await Assert.That(db.Query("probe", "SELECT SUM(input_tokens) FROM codex_usage").Rows.Single()[0]).IsEqualTo(9L);
    }

    [Test]
    public async Task CodexEffectiveProjectionReconcilesPartialAndCompleteResponseRevisions()
    {
        TraceEvent Event(
            string identity,
            long sequence,
            string? input,
            string output,
            string status
        ) => new()
        {
            Session = "codex:thread",
            Actor = "codex:thread",
            Source = "codex",
            Type = "token-usage",
            UsageIdentity = identity,
            UsageRevision = sequence,
            NativeThreadId = "thread",
            NativeTurnId = "turn",
            NativeResponseId = identity.Split(':').Last(),
            UsageJson = "{\"input_tokens\":" + (input ?? "null") + ",\"output_tokens\":" + output + "}",
            CaptureStatus = status,
            UsageModel = "model-a",
            TimestampUtc = DateTimeOffset.Parse("2026-12-14T08:00:00Z").AddSeconds(sequence)
        };

        TraceSnapshot snapshot = TraceSnapshot.Build(
            [
                new StoredEvent(1, Event("codex:response:thread:R", 1, null, "10", "partial")),
                new StoredEvent(2, Event("codex:response:thread:R", 2, "100", "10", "complete")),
                new StoredEvent(3, Event("codex:response:thread:R", 3, "100", "10", "complete")),
                new StoredEvent(4, Event("codex:response:thread:S", 4, "100", "10", "complete"))
            ]
        );

        using AnalyticalDatabase db = new(snapshot);

        await Assert.That(db.Query("probe", "SELECT COUNT(*) FROM codex_usage").Rows.Single()[0]).IsEqualTo(2L);

        await Assert.That(db.Query("probe", "SELECT SUM(input_tokens) FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            200L
        );

        await Assert.That(db.Query("probe", "SELECT SUM(output_tokens) FROM codex_usage").Rows.Single()[0]).IsEqualTo(
            20L
        );

        await Assert.That(
            db.Query("probe", "SELECT capture_status FROM codex_usage WHERE native_response_id='R'").Rows.Single()[0]
        ).IsEqualTo(
            "complete"
        );
    }

    private static string ClaudeLine(
        string request,
        string message,
        long input,
        long output,
        string secret,
        string timestamp = "2026-12-14T08:00:00Z",
        string? agentId = null,
        string? originSessionId = "claude-sess-1",
        string model = "claude-opus-4",
        string providerVersion = "2.1.0"
    )
        =>
            new JsonObject
            {
                ["type"] = "assistant",
                ["timestamp"] = timestamp,
                ["version"] = providerVersion,
                ["requestId"] = request,
                ["sessionId"] = originSessionId,
                ["agentId"] = agentId,
                ["message"] = new JsonObject
                {
                    ["id"] = message,
                    ["model"] = model,
                    ["content"] = secret,
                    ["usage"] = new JsonObject
                    {
                        ["input_tokens"] = input,
                        ["output_tokens"] = output,
                        ["cache_creation_input_tokens"] = 3,
                        ["cache_read_input_tokens"] = 100
                    }
                }
            }.ToJsonString();

    private static string CodexMeta() => "{\"type\":\"session_meta\",\"payload\":{\"cli_version\":\"0.80.0\",\"model\":\"gpt-5.2-codex\"}}";

    private static string CodexContextGauge(long capacity) =>
        new JsonObject
        {
            ["type"] = "event_msg",
            ["payload"] = new JsonObject
            {
                ["type"] = "token_count",
                ["info"] = new JsonObject
                {
                    ["total_token_usage"] = new JsonObject { ["total_tokens"] = 999999 },
                    ["model_context_window"] = capacity
                }
            }
        }.ToJsonString();

    private static string CodexResponse(
        string response,
        long input,
        long cached,
        long output,
        long reasoning,
        long total,
        long cacheWrite,
        string? model = "gpt-model",
        string turnId = "turn-1"
    )
        =>
            new JsonObject
            {
                ["type"] = "token_usage_record",
                ["timestamp"] = "2026-12-14T08:00:00Z",
                ["payload"] = new JsonObject
                {
                    ["thread_id"] = "codex-thread-1",
                    ["session_id"] = "root-thread",
                    ["turn_id"] = turnId,
                    ["root_turn_id"] = "turn-1",
                    ["response_id"] = response,
                    ["model"] = model,
                    ["usage"] = new JsonObject
                    {
                        ["input_tokens"] = input,
                        ["cached_input_tokens"] = cached,
                        ["cache_write_input_tokens"] = cacheWrite,
                        ["output_tokens"] = output,
                        ["reasoning_output_tokens"] = reasoning,
                        ["total_tokens"] = total
                    }
                }
            }.ToJsonString();
}
