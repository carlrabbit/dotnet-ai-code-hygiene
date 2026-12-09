using DotNetAiWorkbench.AgentTrace;

namespace DotNetAiWorkbench.AgentTrace.Tests;

/// <summary>Deterministic fixed-clock window semantics (in-process) and JSONL/SQLite parity over identical recordings (CLI).</summary>
public sealed class AnalyticalWindowAndParityTests
{
    private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;

    private static DateTimeOffset At(string value) => DateTimeOffset.Parse(value, Invariant);

    private static StoredEvent Command(long sequence, string session, string actor, string type, string command, string timestamp, int? exitCode = null)
        => new(sequence, new TraceEvent
        {
            Session = session,
            Actor = actor,
            Type = type,
            TimestampUtc = At(timestamp),
            CommandText = command,
            CommandFingerprint = CommandFingerprint.Compute(command),
            ExitCode = exitCode,
        });

    private static ReportRequest Request(params string[] present)
    {
        var options = new HashSet<string>(present, StringComparer.Ordinal);
        return new ReportRequest(
            Report: "summary", Session: null, Last: null, All: options.Contains("--all"),
            Today: options.Contains("--today"), Yesterday: options.Contains("--yesterday"),
            Since: null, Until: null, Actor: null, Source: null, Command: null, Kind: null, Status: null,
            MinDuration: null, Top: null, Detailed: false, Format: "text", Present: options);
    }

    [Test]
    public async Task MidnightPairIsFullDurationButOnlyInWindowCoverageIsCountedForTheDay()
    {
        // The pair runs 2026-12-09T23:59Z to 2026-12-10T00:02Z. "Today" at 2026-12-10T12:00Z in UTC is the window
        // [2026-12-10T00:00Z, 2026-12-11T00:00Z): the pair keeps its full 180000 ms duration, while only
        // 00:00 to 00:02 (120000 ms) of it is in-window coverage.
        var stored = new[]
        {
            Command(1, "S", "a", "command-start", "midnight-build", "2026-12-09T23:59:00Z"),
            Command(2, "S", "a", "command-end", "midnight-build", "2026-12-10T00:02:00Z", exitCode: 0),
        };
        DateTimeOffset now = At("2026-12-10T12:00:00Z");
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportSelection selection = ReportPlanner.Plan(Request("--today"), now, TimeZoneInfo.Utc);

        SessionView view = TraceViews.Build(TraceViews.Choose(snapshot, selection).Single(), selection);
        AnalysisSpan span = view.Listed.Single(candidate => candidate.IsCommand);
        await Assert.That(span.DurationMs).IsEqualTo(180000d);
        await Assert.That(view.CommandCoverageMs).IsEqualTo(120000d);
        await Assert.That(view.Gaps.Count).IsEqualTo(0);
    }

    [Test]
    public async Task DefaultSelectionUsesTheMostRecentlyActiveSessionNotTheEarliestCreated()
    {
        var stored = new[]
        {
            Command(1, "older", "a", "command-start", "build", "2026-12-01T10:00:00Z"),
            Command(2, "older", "a", "command-end", "build", "2026-12-01T10:00:05Z", exitCode: 0),
            Command(3, "newer", "a", "command-start", "test", "2026-12-09T09:00:00Z"),
            Command(4, "newer", "a", "command-end", "test", "2026-12-09T09:00:03Z", exitCode: 0),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportSelection selection = ReportPlanner.Plan(Request(), At("2026-12-10T12:00:00Z"), TimeZoneInfo.Utc);

        IReadOnlyList<SessionAnalysis> chosen = TraceViews.Choose(snapshot, selection);
        await Assert.That(chosen.Count).IsEqualTo(1);
        await Assert.That(chosen[0].Session).IsEqualTo("newer");
    }

    [Test]
    public async Task TodayExcludesActivityOutsideTheLocalDayAndNeverSynthesizesCrossSessionGaps()
    {
        var stored = new[]
        {
            Command(1, "S", "a", "command-start", "yesterday-only", "2026-12-09T10:00:00Z"),
            Command(2, "S", "a", "command-end", "yesterday-only", "2026-12-09T10:00:02Z", exitCode: 0),
            Command(3, "S", "b", "command-start", "today-only", "2026-12-10T08:00:00Z"),
            Command(4, "S", "b", "command-end", "today-only", "2026-12-10T08:00:04Z", exitCode: 0),
            Command(5, "T", "a", "command-start", "other-session", "2026-12-10T08:00:01Z"),
            Command(6, "T", "a", "command-end", "other-session", "2026-12-10T08:00:03Z", exitCode: 0),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportSelection selection = ReportPlanner.Plan(Request("--all", "--today"), At("2026-12-10T12:00:00Z"), TimeZoneInfo.Utc);

        var views = TraceViews.Choose(snapshot, selection).Select(session => TraceViews.Build(session, selection)).ToArray();
        await Assert.That(views.Length).IsEqualTo(2);
        await Assert.That(views.Single(view => view.Session.Session == "S").Listed.Count(span => span.IsCommand)).IsEqualTo(1);
        await Assert.That(views.Single(view => view.Session.Session == "T").Listed.Count(span => span.IsCommand)).IsEqualTo(1);
        // S was observed yesterday too, so its in-window observed window starts at local midnight and the only gap is
        // midnight to its first in-window command. T's activity must not create or erase any of S's gap.
        (DateTimeOffset gapStart, DateTimeOffset gapEnd) = views.Single(view => view.Session.Session == "S").Gaps.Single();
        await Assert.That(gapStart).IsEqualTo(At("2026-12-10T00:00:00Z"));
        await Assert.That(gapEnd).IsEqualTo(At("2026-12-10T08:00:00Z"));
        await Assert.That(views.Single(view => view.Session.Session == "T").Gaps.Count).IsEqualTo(0);
    }

    [Test]
    public async Task IdenticalRecordingsProduceIdenticalAnalyticalCountsInJsonlAndSqlite()
    {
        using var jsonl = new TemporaryRepository();
        using var sqlite = new TemporaryRepository();
        string externalDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "agenttrace-parity-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(externalDirectory);
        sqlite.ExternalDirectory = externalDirectory;
        await sqlite.SetConfigAsync("sqlite", System.IO.Path.Combine(externalDirectory, "traces.db"));

        await RecordFixtureAsync(jsonl);
        await RecordFixtureAsync(sqlite);

        string[] jsonlRows = await CountsAsync(jsonl);
        string[] sqliteRows = await CountsAsync(sqlite);
        await Assert.That(string.Join("\n", sqliteRows)).IsEqualTo(string.Join("\n", jsonlRows));
        await Assert.That(jsonlRows.Length).IsGreaterThan(0);
    }

    private static async Task RecordFixtureAsync(TemporaryRepository repo)
    {
        // Identical overlapping starts pair first in, first out and are flagged ambiguous.
        await repo.Cli("command", "start", "--session", "P", "--actor", "a", "--command", "dotnet build");
        await repo.Cli("command", "start", "--session", "P", "--actor", "b", "--command", "dotnet build");
        await repo.Cli("command", "end", "--session", "P", "--actor", "a", "--command", "dotnet build", "--exit-code", "0");
        await repo.Cli("command", "end", "--session", "P", "--actor", "b", "--command", "dotnet build", "--exit-code", "3");
        await repo.Cli("command", "start", "--session", "P", "--actor", "a", "--command", "git push", "--sensitive", "--label", "release");
        await repo.Cli("command", "end", "--session", "P", "--actor", "a", "--command", "git push", "--sensitive", "--label", "release", "--exit-code", "0");
        await repo.Cli("command", "start", "--session", "P", "--actor", "a", "--command", "unmatched-step");
        await repo.Cli("operation", "end", "--session", "P", "--actor", "a", "--kind", "mcp", "--name", "tool.call", "--status", "complete");
    }

    private static async Task<string[]> CountsAsync(TemporaryRepository repo)
    {
        ProcessResult sessions = await repo.Cli("report", "sessions", "--session", "P", "--format", "json");
        ProcessResult commands = await repo.Cli("report", "commands", "--session", "P", "--format", "json");
        await Assert.That(sessions.ExitCode).IsEqualTo(0);
        await Assert.That(commands.ExitCode).IsEqualTo(0);

        var lines = new List<string>();
        foreach (IReadOnlyDictionary<string, string?> row in ReportTables.Rows(sessions.Stdout, "sessions"))
        {
            lines.Add(string.Join("|", "session", row["session"], row["events"], row["actors"], row["sources"], row["command_pairs"], row["operation_pairs"], row["failures"], row["anomalies"]));
        }

        foreach (IReadOnlyDictionary<string, string?> row in ReportTables.Rows(commands.Stdout, "commands"))
        {
            lines.Add(string.Join("|", "command", row["identity"], row["command_fingerprint"], row["executions"], row["known_executions"], row["failures"], row["ambiguous"], row["clock_invalid"]));
        }

        return lines.ToArray();
    }
}
