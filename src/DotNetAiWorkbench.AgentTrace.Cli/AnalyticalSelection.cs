using System.Globalization;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>
/// Session selection, contextual selection and listing predicates as SQL over the invocation-local analytical database. C#
/// contributes only the interval facts (<see cref="SessionIntervals"/>) for the sessions that SQL selected; they are written back to
/// the same connection, where every predefined report reads them. Parameters are always bound, never concatenated.
/// </summary>
internal static class AnalyticalSelection
{
    /// <summary>Every command and operation row as one span relation, with its anchor, identity and anomaly derived in SQL.</summary>
    private static readonly string ActivityView = $"""
        CREATE TEMP VIEW activity AS
        SELECT c.span_id, c.session, c.actor, c.source, c.pairing_status, c.start_event_id, c.end_event_id, c.start_utc, c.end_utc,
               COALESCE(c.start_utc, c.end_utc) AS anchor_utc, c.duration_ms, c.ambiguous, c.clock_invalid, c.recorded_status, c.status,
               c.exit_code, c.is_failure, 1 AS is_command, c.command_text, c.command_fingerprint AS fingerprint, c.sensitive, c.label,
               NULL AS kind, NULL AS name, c.invocation_id,
               CASE WHEN c.sensitive = 0 AND c.command_text IS NOT NULL THEN c.command_text
                    ELSE 'sha256:' || c.command_fingerprint || CASE WHEN c.sensitive = 1 THEN ' (sensitive)' ELSE '' END END AS identity,
               {Anomaly("c.")} AS anomaly
        FROM commands c
        UNION ALL
        SELECT o.span_id, o.session, o.actor, o.source, o.pairing_status, o.start_event_id, o.end_event_id, o.start_utc, o.end_utc,
               COALESCE(o.start_utc, o.end_utc), o.duration_ms, o.ambiguous, o.clock_invalid, o.recorded_status, o.status,
               o.exit_code, o.is_failure, 0, NULL, NULL, 0, o.label,
               o.kind, o.name, o.invocation_id,
               COALESCE(o.kind, '') || ':' || COALESCE(o.name, ''),
               {Anomaly("o.")}
        FROM operations o
        """;

    private static readonly string[] Ddl =
    [
        ActivityView,
        "CREATE TEMP TABLE scope_session (session TEXT PRIMARY KEY)",
        "CREATE TEMP TABLE ctx_event (event_id INTEGER PRIMARY KEY, session TEXT NOT NULL)",
        "CREATE TEMP TABLE ctx_span (span_id INTEGER PRIMARY KEY, session TEXT NOT NULL, is_command INTEGER NOT NULL)",
        "CREATE TEMP TABLE win_event (event_id INTEGER PRIMARY KEY, session TEXT NOT NULL)",
        "CREATE TEMP TABLE win_span (span_id INTEGER PRIMARY KEY, session TEXT NOT NULL, is_command INTEGER NOT NULL)",
        "CREATE TEMP TABLE list_event (event_id INTEGER PRIMARY KEY)",
        "CREATE TEMP TABLE list_span (span_id INTEGER PRIMARY KEY)",
        "CREATE TEMP TABLE shown_session (session TEXT PRIMARY KEY)",
        "CREATE TEMP TABLE fact_session (session TEXT PRIMARY KEY, window_start TEXT, window_end TEXT, window_ms REAL NOT NULL, "
            + "command_coverage_ms REAL NOT NULL, operation_coverage_ms REAL NOT NULL, combined_coverage_ms REAL NOT NULL, "
            + "paused_ms REAL NOT NULL, gap_ms REAL NOT NULL, ambiguous_pauses INTEGER NOT NULL)",
        "CREATE TEMP TABLE fact_actor (session TEXT NOT NULL, actor TEXT, command_coverage_ms REAL NOT NULL, "
            + "operation_coverage_ms REAL NOT NULL, paused_ms REAL NOT NULL)",
        "CREATE TEMP TABLE fact_gap (session TEXT NOT NULL, start_utc TEXT NOT NULL, end_utc TEXT NOT NULL, duration_ms REAL NOT NULL)"
    ];

    private static readonly string[] SelectionTables =
    [
        "scope_session", "ctx_event", "ctx_span", "win_event", "win_span", "list_event", "list_span", "shown_session",
        "fact_session", "fact_actor", "fact_gap"
    ];

    /// <summary>Creates the unified span view and the temporary selection and fact tables. Once per invocation.</summary>
    public static void CreateTables(AnalyticalDatabase database)
    {
        foreach (string statement in Ddl)
        {
            database.Run(statement);
        }
    }

    /// <summary>
    /// The named parameters of every predefined report. A report binds only the names its SQL mentions. A family filter is
    /// present when --command or --kind is given; annotations (lifecycle and mark rows) are listed only without a family,
    /// status or duration predicate.
    /// </summary>
    public static (string Name, object? Value)[] Parameters(ReportSelection selection, int? top = null, bool includeFailures = false) =>
    [
        ("@family", selection.HasFamilyFilter ? 1 : 0),
        ("@command", selection.Command),
        ("@kind", selection.Kind),
        ("@status", selection.Status),
        ("@minDuration", selection.MinDurationMs),
        ("@actor", selection.Actor),
        ("@source", selection.Source),
        ("@since", selection.Lower is { } lower ? CommandDisplay.Utc(lower) : null),
        ("@until", selection.Upper is { } upper ? CommandDisplay.Utc(upper) : null),
        ("@top", top ?? selection.Top),
        ("@annotations", !selection.HasFamilyFilter && selection.Status is null && selection.MinDurationMs is null ? 1 : 0),
        ("@includeFailures", includeFailures ? 1 : 0),
        ("@session", selection.SessionKey),
        ("@last", selection.LastCount)
    ];

    /// <summary>
    /// Selects sessions, contextual records, window records and listed records in SQL, then computes the interval facts of the
    /// sessions that remain (those with a record inside the window) and writes them back to the same connection.
    /// </summary>
    public static void Apply(AnalyticalDatabase database, TraceSnapshot snapshot, ReportSelection selection)
    {
        foreach (string table in SelectionTables)
        {
            database.Run($"DELETE FROM {table}");
        }

        (string Name, object? Value)[] parameters = Parameters(selection);
        database.Run(ScopeSql(selection), parameters);
        database.Run(ContextEvents, parameters);
        database.Run(ContextSpans, parameters);
        database.Run(WindowEvents, parameters);
        database.Run(WindowSpans, parameters);
        database.Run(ShownSessions);
        database.Run(ListedEvents, parameters);
        database.Run(ListedSpans, parameters);

        string[] shown = database.Query("shown", "SELECT session FROM shown_session ORDER BY session")
            .Rows.Select(row => (string)row[0]!).ToArray();
        foreach (string session in shown)
        {
            WriteFacts(database, snapshot.Sessions.Single(item => item.Session == session), selection);
        }
    }

    private static string ScopeSql(ReportSelection selection) => selection.Scope switch
    {
        SessionScopeKind.Explicit => "INSERT INTO scope_session SELECT session FROM sessions WHERE session = @session",
        SessionScopeKind.All => "INSERT INTO scope_session SELECT session FROM sessions",
        _ => "INSERT INTO scope_session SELECT session FROM sessions ORDER BY last_utc DESC, session LIMIT @last"
    };

    /// <summary>Contextual scope: session, actor and source. Actor and source compare exact recorded values.</summary>
    private const string ContextEvents = """
        INSERT INTO ctx_event (event_id, session)
        SELECT e.event_id, e.session FROM events e JOIN scope_session s ON s.session = e.session
        WHERE (@actor IS NULL OR e.actor = @actor) AND (@source IS NULL OR e.source = @source)
        """;

    private const string ContextSpans = """
        INSERT INTO ctx_span (span_id, session, is_command)
        SELECT a.span_id, a.session, a.is_command FROM activity a JOIN scope_session s ON s.session = a.session
        WHERE (@actor IS NULL OR a.actor = @actor) AND (@source IS NULL OR a.source = @source)
        """;

    /// <summary>Time window for events: half-open [since, until) on the fixed-width UTC text.</summary>
    private const string WindowEvents = """
        INSERT INTO win_event (event_id, session)
        SELECT c.event_id, c.session FROM ctx_event c JOIN events e ON e.event_id = c.event_id
        WHERE (@since IS NULL OR e.timestamp_utc >= @since) AND (@until IS NULL OR e.timestamp_utc < @until)
        """;

    /// <summary>
    /// Time window for spans: a positive matched span overlaps when start &lt; until and end &gt; since. Zero-duration, invalid-clock
    /// and unmatched spans are selected by their anchor (start, or the single endpoint).
    /// </summary>
    private const string WindowSpans = """
        INSERT INTO win_span (span_id, session, is_command)
        SELECT c.span_id, c.session, c.is_command FROM ctx_span c JOIN activity a ON a.span_id = c.span_id
        WHERE CASE WHEN a.duration_ms > 0
                   THEN (@until IS NULL OR a.start_utc < @until) AND (@since IS NULL OR a.end_utc > @since)
                   ELSE (@since IS NULL OR a.anchor_utc >= @since) AND (@until IS NULL OR a.anchor_utc < @until) END
        """;

    /// <summary>A session is shown only when it has a recorded event or an execution inside the window.</summary>
    private const string ShownSessions = """
        INSERT INTO shown_session (session)
        SELECT s.session FROM scope_session s
        WHERE EXISTS (SELECT 1 FROM win_event w WHERE w.session = s.session) OR EXISTS (SELECT 1 FROM win_span w WHERE w.session = s.session)
        """;

    /// <summary>Listing predicates for events: command, kind and effective status. Min-duration applies to spans only.</summary>
    private const string ListedEvents = """
        INSERT INTO list_event (event_id)
        SELECT w.event_id FROM win_event w JOIN events e ON e.event_id = w.event_id
        WHERE (@family = 0
               OR (e.type = 'command-start' AND @command IS NOT NULL AND instr(lower(e.command_text), lower(@command)) > 0)
               OR (e.type IN ('operation-start', 'operation-end') AND @kind IS NOT NULL AND e.kind = @kind))
          AND (@status IS NULL OR COALESCE(e.status, CASE WHEN e.exit_code IS NULL THEN NULL WHEN e.exit_code = 0 THEN 'reported success'
                                                          ELSE 'reported failure' END) = @status)
        """;

    /// <summary>Listing predicates for spans: command or kind family, effective status and minimum known duration.</summary>
    private const string ListedSpans = """
        INSERT INTO list_span (span_id)
        SELECT a.span_id FROM win_span w JOIN activity a ON a.span_id = w.span_id
        WHERE (@family = 0
               OR (a.is_command = 1 AND @command IS NOT NULL AND instr(lower(a.command_text), lower(@command)) > 0)
               OR (a.is_command = 0 AND @kind IS NOT NULL AND a.kind = @kind))
          AND (@status IS NULL OR a.status = @status)
          AND (@minDuration IS NULL OR (a.duration_ms IS NOT NULL AND a.duration_ms >= @minDuration))
        """;

    /// <summary>
    /// Writes the interval facts of one selected session: the observed window, coverage, pauses, gaps and per-actor figures.
    /// The window and gaps come from <see cref="SessionIntervals"/>, which only clips and subtracts intervals.
    /// </summary>
    private static void WriteFacts(AnalyticalDatabase database, SessionAnalysis session, ReportSelection selection)
    {
        HashSet<long> contextEvents = Ids(database, "SELECT event_id FROM ctx_event WHERE session = @session", ("@session", session.Session));
        HashSet<long> contextSpans = Ids(database, "SELECT span_id FROM ctx_span WHERE session = @session", ("@session", session.Session));
        HashSet<long> windowEvents = Ids(database, "SELECT event_id FROM win_event WHERE session = @session", ("@session", session.Session));
        HashSet<long> windowSpans = Ids(database, "SELECT span_id FROM win_span WHERE session = @session", ("@session", session.Session));

        SessionFacts facts = SessionIntervals.Compute(
            session,
            session.Events.Where(item => contextEvents.Contains(item.EventId)).ToArray(),
            session.Spans.Where(span => contextSpans.Contains(span.SpanId)).ToArray(),
            windowEvents,
            windowSpans,
            selection.Lower,
            selection.Upper);
        if (facts.WindowStart is not { } start || facts.WindowEnd is not { } end)
        {
            database.Run("DELETE FROM shown_session WHERE session = @session", ("@session", session.Session));
            return;
        }

        database.InsertRows("fact_session",
            [[facts.Session, CommandDisplay.Utc(start), CommandDisplay.Utc(end), facts.WindowMs, facts.CommandCoverageMs,
              facts.OperationCoverageMs, facts.CombinedCoverageMs, facts.PausedMs, facts.GapMs, facts.AmbiguousPauses ? 1 : 0]]);
        database.InsertRows("fact_actor", facts.Actors.Select(actor => new object?[]
        {
            facts.Session, actor.Actor, actor.CommandCoverageMs, actor.OperationCoverageMs, actor.PausedMs
        }).ToArray());
        database.InsertRows("fact_gap", facts.Gaps.Select(gap => new object?[]
        {
            facts.Session, CommandDisplay.Utc(gap.Start), CommandDisplay.Utc(gap.End), (gap.End - gap.Start).TotalMilliseconds
        }).ToArray());
    }

    private static HashSet<long> Ids(AnalyticalDatabase database, string sql, params (string Name, object? Value)[] parameters)
        => database.Query("ids", sql, parameters).Rows.Select(row => Convert.ToInt64(row[0], CultureInfo.InvariantCulture)).ToHashSet();

    /// <summary>
    /// The pairing anomaly of a span as text: unmatched-start, unmatched-end, ambiguous and clock-invalid, joined with semicolons;
    /// "none" for an ordinary valid pair. Failures are not anomalies.
    /// </summary>
    private static string Anomaly(string prefix) =>
        "COALESCE(NULLIF(RTRIM(CASE WHEN " + prefix + "pairing_status = 'unmatched-start' THEN 'unmatched-start;' ELSE '' END"
        + " || CASE WHEN " + prefix + "pairing_status = 'unmatched-end' THEN 'unmatched-end;' ELSE '' END"
        + " || CASE WHEN " + prefix + "ambiguous = 1 THEN 'ambiguous;' ELSE '' END"
        + " || CASE WHEN " + prefix + "clock_invalid = 1 THEN 'clock-invalid;' ELSE '' END, ';'), ''), 'none')";
}
