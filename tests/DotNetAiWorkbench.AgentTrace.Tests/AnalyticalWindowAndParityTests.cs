using System.Globalization;
using DotNetAiWorkbench.AgentTrace;

namespace DotNetAiWorkbench.AgentTrace.Tests;

/// <summary>
/// Deterministic fixed-clock window semantics checked through the SQL selection that every predefined report uses, and
/// JSONL/SQLite parity over identical recordings (CLI).
/// </summary>
public sealed class AnalyticalWindowAndParityTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static DateTimeOffset At(string value) => DateTimeOffset.Parse(value, Invariant);

    private static StoredEvent Command(long sequence, string session, string actor, string type, string command, string timestamp, int? exitCode = null, string? source = null)
        => new(sequence, new TraceEvent
        {
            Session = session,
            Actor = actor,
            Source = source,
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

    /// <summary>The selection engine for one invocation: the same calls that <see cref="TraceReports.Build"/> makes.</summary>
    private static AnalyticalDatabase Analyze(TraceSnapshot snapshot, ReportSelection selection)
    {
        var database = new AnalyticalDatabase(snapshot);
        AnalyticalSelection.Apply(database, snapshot, selection);
        return database;
    }

    private static StoredEvent Operation(long sequence, string session, string type, string name, string timestamp, string? status)
        => new(sequence, new TraceEvent
        {
            Session = session,
            Actor = "a",
            Type = "operation-" + type,
            TimestampUtc = At(timestamp),
            Kind = "mcp",
            Name = name,
            Status = status,
        });

    private static StoredEvent Hook(long sequence, string session, string actor, string type, string command, string timestamp, string invocation, int? exitCode = null)
        => new(sequence, new TraceEvent
        {
            Session = session,
            Actor = actor,
            Source = "claude",
            InvocationId = invocation,
            Type = type,
            TimestampUtc = At(timestamp),
            CommandText = command,
            CommandFingerprint = CommandFingerprint.Compute(command),
            ExitCode = exitCode,
        });

    private static StoredEvent Lifecycle(long sequence, string session, string actor, string type, string? source, string timestamp)
        => new(sequence, new TraceEvent
        {
            Session = session,
            Actor = actor,
            Source = source,
            Type = type,
            TimestampUtc = At(timestamp),
        });

    private static object? Column(ReportTable table, string name) => table.Rows.Single()[table.Columns.ToList().IndexOf(name)];

    private static object? Cell(AnalyticalDatabase database, string sql) => database.Query("probe", sql).Rows.Single()[0];

    private static double Num(AnalyticalDatabase database, string sql) => Convert.ToDouble(Cell(database, sql), Invariant);

    private static string? Text(AnalyticalDatabase database, string sql) => Cell(database, sql) as string;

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
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportSelection selection = ReportPlanner.Plan(Request("--today"), At("2026-12-10T12:00:00Z"), TimeZoneInfo.Utc);

        using AnalyticalDatabase database = Analyze(snapshot, selection);
        await Assert.That(Num(database, "SELECT duration_ms FROM commands")).IsEqualTo(180000d);
        await Assert.That(Num(database, "SELECT command_coverage_ms FROM fact_session")).IsEqualTo(120000d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM fact_gap")).IsEqualTo(0d);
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

        using AnalyticalDatabase database = Analyze(snapshot, selection);
        await Assert.That(Text(database, "SELECT group_concat(session) FROM shown_session")).IsEqualTo("newer");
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

        using AnalyticalDatabase database = Analyze(snapshot, selection);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM shown_session")).IsEqualTo(2d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = 'S' AND a.is_command = 1"))
            .IsEqualTo(1d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = 'T' AND a.is_command = 1"))
            .IsEqualTo(1d);

        // S was observed yesterday too, so its in-window observed window starts at local midnight and the only gap is
        // midnight to its first in-window command. T's activity must not create or erase any of S's gap.
        await Assert.That(Text(database, "SELECT start_utc || '|' || end_utc FROM fact_gap WHERE session = 'S'"))
            .IsEqualTo(CommandDisplay.Utc(At("2026-12-10T00:00:00Z")) + "|" + CommandDisplay.Utc(At("2026-12-10T08:00:00Z")));
        await Assert.That(Num(database, "SELECT COUNT(*) FROM fact_gap WHERE session = 'T'")).IsEqualTo(0d);
    }

    [Test]
    public async Task WindowBoundariesZeroDurationAndReversedClocksFollowTheDocumentedRules()
    {
        // Window [10:00, 12:00). Half-open: a command ending exactly at 10:00 is out, one starting exactly at 12:00 is out.
        // A positive span crossing the whole window is in with its full duration, and only its in-window part is coverage.
        // Zero-duration and reversed-clock spans are placed by their start; a reversed clock has no duration but keeps its failure.
        var stored = new[]
        {
            Command(1, "E", "a", "command-start", "boundary-early", "2026-12-10T09:00:00Z"),
            Command(2, "E", "a", "command-end", "boundary-early", "2026-12-10T10:00:00Z", exitCode: 0),
            Command(3, "E", "a", "command-start", "boundary-late", "2026-12-10T12:00:00Z"),
            Command(4, "E", "a", "command-end", "boundary-late", "2026-12-10T12:05:00Z", exitCode: 0),
            Command(5, "E", "a", "command-start", "crossing", "2026-12-10T09:30:00Z"),
            Command(6, "E", "a", "command-end", "crossing", "2026-12-10T13:00:00Z", exitCode: 0),
            Command(7, "E", "a", "command-start", "zero", "2026-12-10T11:00:00Z"),
            Command(8, "E", "a", "command-end", "zero", "2026-12-10T11:00:00Z", exitCode: 0),
            Command(9, "E", "a", "command-start", "reversed", "2026-12-10T11:30:00Z"),
            Command(10, "E", "a", "command-end", "reversed", "2026-12-10T11:20:00Z", exitCode: 3),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportRequest request = Request("--since", "--until") with
        {
            Since = "2026-12-10T10:00:00Z",
            Until = "2026-12-10T12:00:00Z",
        };
        ReportSelection selection = ReportPlanner.Plan(request, At("2026-12-10T23:00:00Z"), TimeZoneInfo.Utc);

        using AnalyticalDatabase database = Analyze(snapshot, selection);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.command_text = 'boundary-early'"))
            .IsEqualTo(0d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.command_text = 'boundary-late'"))
            .IsEqualTo(0d);
        await Assert.That(Num(database, "SELECT duration_ms FROM commands WHERE command_text = 'crossing'")).IsEqualTo(12600000d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM list_span")).IsEqualTo(3d);
        await Assert.That(Num(database, "SELECT window_ms FROM fact_session")).IsEqualTo(7200000d);
        await Assert.That(Num(database, "SELECT command_coverage_ms FROM fact_session")).IsEqualTo(7200000d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM fact_gap")).IsEqualTo(0d);

        await Assert.That(Num(database, "SELECT COUNT(*) FROM commands WHERE command_text = 'zero' AND duration_ms = 0")).IsEqualTo(1d);
        await Assert.That(Cell(database, "SELECT duration_ms FROM commands WHERE command_text = 'reversed'")).IsNull();
        await Assert.That(Text(database, "SELECT anomaly FROM activity WHERE identity = 'reversed'")).IsEqualTo("clock-invalid");
        await Assert.That(Num(database, "SELECT is_failure FROM activity WHERE identity = 'reversed'")).IsEqualTo(1d);
    }

    [Test]
    public async Task ActorSelectionWithoutMatchesOmitsEverySessionAndItsWindow()
    {
        var stored = new[]
        {
            Command(1, "idle", "a", "command-start", "build", "2026-12-10T08:00:00Z"),
            Command(2, "idle", "a", "command-end", "build", "2026-12-10T08:00:02Z", exitCode: 0),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportRequest request = Request("--all", "--actor") with { All = true, Actor = "nobody" };
        ReportSelection selection = ReportPlanner.Plan(request, At("2026-12-10T12:00:00Z"), TimeZoneInfo.Utc);

        using AnalyticalDatabase database = Analyze(snapshot, selection);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM shown_session")).IsEqualTo(0d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM fact_session")).IsEqualTo(0d);
    }

    [Test]
    public async Task CommandTotalsEqualAnIndependentSqlQueryOverTheSameFixture()
    {
        var stored = new[]
        {
            Command(1, "P", "a", "command-start", "dotnet build", "2026-12-10T10:00:00Z"),
            Command(2, "P", "a", "command-end", "dotnet build", "2026-12-10T10:02:00Z", exitCode: 0),
            Command(3, "P", "b", "command-start", "dotnet build", "2026-12-10T11:00:00Z"),
            Command(4, "P", "b", "command-end", "dotnet build", "2026-12-10T11:01:00Z", exitCode: 3),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportSelection selection = ReportPlanner.Plan(Request("--all"), At("2026-12-10T12:00:00Z"), TimeZoneInfo.Utc);

        ReportDocument document = TraceReports.Build("commands", snapshot, selection, "test-store");
        object?[] reported = document.Tables.Single().Rows.Single();
        using AnalyticalDatabase database = Analyze(snapshot, selection);
        object?[] independent = database.Query("independent",
            "SELECT COUNT(*), COUNT(duration_ms), SUM(duration_ms), AVG(duration_ms), MAX(duration_ms), SUM(is_failure) FROM commands WHERE command_text = 'dotnet build'").Rows.Single();

        // Manually known: 120000 + 60000 ms, average 90000, maximum 120000, one failure (exit code 3) and no anomalies.
        await Assert.That(Convert.ToInt64(reported[3], Invariant)).IsEqualTo(2L);
        await Assert.That(Convert.ToDouble(reported[5], Invariant)).IsEqualTo(180000d);
        await Assert.That(Convert.ToDouble(reported[6], Invariant)).IsEqualTo(90000d);
        await Assert.That(Convert.ToDouble(reported[7], Invariant)).IsEqualTo(120000d);
        await Assert.That(Convert.ToInt64(reported[8], Invariant)).IsEqualTo(1L);

        await Assert.That(Convert.ToInt64(independent[0], Invariant)).IsEqualTo(Convert.ToInt64(reported[3], Invariant));
        await Assert.That(Convert.ToDouble(independent[2], Invariant)).IsEqualTo(Convert.ToDouble(reported[5], Invariant));
        await Assert.That(Convert.ToDouble(independent[3], Invariant)).IsEqualTo(Convert.ToDouble(reported[6], Invariant));
        await Assert.That(Convert.ToDouble(independent[4], Invariant)).IsEqualTo(Convert.ToDouble(reported[7], Invariant));
        await Assert.That(Convert.ToInt64(independent[5], Invariant)).IsEqualTo(Convert.ToInt64(reported[8], Invariant));
    }

    [Test]
    public async Task OperationTotalsEqualAnIndependentSqlQueryOverTheSameFixture()
    {
        var stored = new[]
        {
            Operation(1, "O", "start", "tool.call", "2026-12-10T10:00:00Z", null),
            Operation(2, "O", "end", "tool.call", "2026-12-10T10:00:01Z", "complete"),
            Operation(3, "O", "start", "tool.call", "2026-12-10T11:00:00Z", null),
            Operation(4, "O", "end", "tool.call", "2026-12-10T11:00:03Z", "failed"),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportSelection selection = ReportPlanner.Plan(Request("--all"), At("2026-12-10T12:00:00Z"), TimeZoneInfo.Utc);

        ReportDocument document = TraceReports.Build("operations", snapshot, selection, "test-store");
        object?[] reported = document.Tables.Single().Rows.Single();
        using AnalyticalDatabase database = Analyze(snapshot, selection);
        object?[] independent = database.Query("independent",
            "SELECT COUNT(*), COUNT(duration_ms), SUM(duration_ms), AVG(duration_ms), MAX(duration_ms), SUM(is_failure) FROM operations WHERE kind = 'mcp' AND name = 'tool.call'").Rows.Single();

        // Manually known: 1000 ms and 3000 ms, sum 4000, average 2000, maximum 3000, one failed status and no anomalies.
        await Assert.That(Convert.ToInt64(reported[4], Invariant)).IsEqualTo(2L);
        await Assert.That(Convert.ToDouble(reported[6], Invariant)).IsEqualTo(4000d);
        await Assert.That(Convert.ToDouble(reported[7], Invariant)).IsEqualTo(2000d);
        await Assert.That(Convert.ToDouble(reported[8], Invariant)).IsEqualTo(3000d);
        await Assert.That(Convert.ToInt64(reported[9], Invariant)).IsEqualTo(1L);

        await Assert.That(Convert.ToInt64(independent[0], Invariant)).IsEqualTo(Convert.ToInt64(reported[4], Invariant));
        await Assert.That(Convert.ToDouble(independent[2], Invariant)).IsEqualTo(Convert.ToDouble(reported[6], Invariant));
        await Assert.That(Convert.ToDouble(independent[3], Invariant)).IsEqualTo(Convert.ToDouble(reported[7], Invariant));
        await Assert.That(Convert.ToDouble(independent[4], Invariant)).IsEqualTo(Convert.ToDouble(reported[8], Invariant));
        await Assert.That(Convert.ToInt64(independent[5], Invariant)).IsEqualTo(Convert.ToInt64(reported[9], Invariant));
    }

    [Test]
    public async Task CommandFilterMatchesUnicodeTextCaseInsensitivelyLikeOrdinalIgnoreCase()
    {
        // The captured text holds the uppercase letters A-umlaut, O-umlaut and U-umlaut; the filter uses their lowercase forms.
        // SQLite's lower() is ASCII-only and would not match them, so this discriminates the registered Unicode-aware predicate.
        string captured = "build ÄÖÜ";
        var stored = new[]
        {
            Command(1, "U", "a", "command-start", captured, "2026-12-10T10:00:00Z"),
            Command(2, "U", "a", "command-end", captured, "2026-12-10T10:00:01Z", exitCode: 0),
            Command(3, "U", "a", "command-start", "build aou", "2026-12-10T10:05:00Z"),
            Command(4, "U", "a", "command-end", "build aou", "2026-12-10T10:05:01Z", exitCode: 0),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportRequest request = Request("--all") with { All = true, Command = "äöü" };
        ReportSelection selection = ReportPlanner.Plan(request, At("2026-12-10T12:00:00Z"), TimeZoneInfo.Utc);

        using AnalyticalDatabase database = Analyze(snapshot, selection);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM list_event")).IsEqualTo(1d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.is_command = 1")).IsEqualTo(1d);
        await Assert.That(Text(database, "SELECT command_text FROM commands WHERE span_id IN (SELECT span_id FROM list_span)")).IsEqualTo(captured);
    }

    [Test]
    public async Task ExecutionOverlappingTheWindowDisclosesItsSourceWhenNeitherEndpointIsInside()
    {
        // A native hook execution runs 09:00 to 13:00. The window [11:00, 12:00) holds only a manual command, so the hook
        // execution overlaps the window with neither endpoint inside. Its source must still be disclosed.
        var stored = new[]
        {
            Hook(1, "H", "a", "command-start", "hook-long", "2026-12-10T09:00:00Z", "inv-1"),
            Hook(2, "H", "a", "command-end", "hook-long", "2026-12-10T13:00:00Z", "inv-1", exitCode: 0),
            Command(3, "H", "a", "command-start", "manual-build", "2026-12-10T11:30:00Z"),
            Command(4, "H", "a", "command-end", "manual-build", "2026-12-10T11:30:30Z", exitCode: 0),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportRequest request = Request("--all") with { All = true, Since = "2026-12-10T11:00:00Z", Until = "2026-12-10T12:00:00Z" };
        ReportSelection selection = ReportPlanner.Plan(request, At("2026-12-10T23:00:00Z"), TimeZoneInfo.Utc);

        using AnalyticalDatabase database = Analyze(snapshot, selection);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM win_event")).IsEqualTo(2d);
        await Assert.That(Num(database, "SELECT COUNT(*) FROM win_span w JOIN activity a ON a.span_id = w.span_id WHERE a.source = 'claude'")).IsEqualTo(1d);

        ReportDocument document = TraceReports.Build("sessions", snapshot, selection, "test-store");
        ReportTable table = document.Tables.Single();
        await Assert.That(Column(table, "sources") as string).IsEqualTo("manual=2");
        await Assert.That(Column(table, "execution_sources") as string).IsEqualTo("claude;manual");
        await Assert.That(document.Notes.Any(note => note.StartsWith("Hook-observed", StringComparison.Ordinal))).IsTrue();
        await Assert.That(document.Notes.Any(note => note.StartsWith("Manual command activity", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task ActorAndSourceFilteringBoundsObservedWindowByMatchingRecordsIncludingLifecycleAnnotations()
    {
        // Actor "a" has a native hook execution from 10:00 to 10:05, claude start and stop annotations at 09:00 and 13:00 that
        // extend past it, and manual activity from 10:10 to 10:11. Actor "b" is active at 15:00. Each scope must bound the
        // observed window only by its own records.
        var stored = new[]
        {
            Lifecycle(1, "C", "a", "start", "claude", "2026-12-10T09:00:00Z"),
            Hook(2, "C", "a", "command-start", "hook-build", "2026-12-10T10:00:00Z", "inv-2"),
            Hook(3, "C", "a", "command-end", "hook-build", "2026-12-10T10:05:00Z", "inv-2", exitCode: 0),
            Lifecycle(4, "C", "a", "stop", "claude", "2026-12-10T13:00:00Z"),
            Command(5, "C", "a", "command-start", "manual-test", "2026-12-10T10:10:00Z"),
            Command(6, "C", "a", "command-end", "manual-test", "2026-12-10T10:11:00Z", exitCode: 0),
            Command(7, "C", "b", "command-start", "other-actor", "2026-12-10T15:00:00Z"),
            Command(8, "C", "b", "command-end", "other-actor", "2026-12-10T15:01:00Z", exitCode: 0),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);

        ReportRequest claude = Request("--all") with { All = true, Actor = "a", Source = "claude" };
        using (AnalyticalDatabase database = Analyze(snapshot, ReportPlanner.Plan(claude, At("2026-12-10T23:00:00Z"), TimeZoneInfo.Utc)))
        {
            await Assert.That(Text(database, "SELECT window_start || '|' || window_end FROM fact_session"))
                .IsEqualTo(CommandDisplay.Utc(At("2026-12-10T09:00:00Z")) + "|" + CommandDisplay.Utc(At("2026-12-10T13:00:00Z")));
        }

        ReportRequest manual = Request("--all") with { All = true, Actor = "a", Source = "manual" };
        using (AnalyticalDatabase database = Analyze(snapshot, ReportPlanner.Plan(manual, At("2026-12-10T23:00:00Z"), TimeZoneInfo.Utc)))
        {
            await Assert.That(Text(database, "SELECT window_start || '|' || window_end FROM fact_session"))
                .IsEqualTo(CommandDisplay.Utc(At("2026-12-10T10:10:00Z")) + "|" + CommandDisplay.Utc(At("2026-12-10T10:11:00Z")));
        }
    }

    [Test]
    public async Task MinDurationFiltersExecutionCountsWhileRecordCountsAreLabelledAsUnfiltered()
    {
        // "unfinished" has no end, so it has no known duration: --min-duration leaves it out of the execution counts and of
        // the anomaly count, while the record count still includes every listed event.
        var stored = new[]
        {
            Command(1, "D", "a", "command-start", "quick", "2026-12-10T10:00:00Z"),
            Command(2, "D", "a", "command-end", "quick", "2026-12-10T10:00:01Z", exitCode: 0),
            Command(3, "D", "a", "command-start", "slow", "2026-12-10T10:01:00Z"),
            Command(4, "D", "a", "command-end", "slow", "2026-12-10T10:01:10Z", exitCode: 0),
            Command(5, "D", "a", "command-start", "unfinished", "2026-12-10T10:02:00Z"),
        };
        TraceSnapshot snapshot = TraceSnapshot.Build(stored);
        ReportRequest request = Request("--all") with { All = true, MinDuration = "5s" };
        ReportSelection selection = ReportPlanner.Plan(request, At("2026-12-10T12:00:00Z"), TimeZoneInfo.Utc);

        ReportDocument document = TraceReports.Build("sessions", snapshot, selection, "test-store");
        ReportTable table = document.Tables.Single();
        await Assert.That(Convert.ToInt64(Column(table, "events"), Invariant)).IsEqualTo(5L);
        await Assert.That(Convert.ToInt64(Column(table, "command_pairs"), Invariant)).IsEqualTo(1L);
        await Assert.That(Convert.ToInt64(Column(table, "anomalies"), Invariant)).IsEqualTo(0L);
        await Assert.That(document.Notes.Any(note => note.StartsWith("--min-duration applies to executions only", StringComparison.Ordinal))).IsTrue();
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
