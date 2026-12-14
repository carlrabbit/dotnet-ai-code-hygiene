using System.Globalization;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>
/// Builds every predefined report by SQL on one invocation-local analytical database, the engine that ad hoc sql also uses.
/// Session selection, listing predicates, grouping, aggregates, ordering and ranking are SQL. C# supplies the CLI selection,
/// the interval facts that <see cref="AnalyticalSelection"/> writes, the header and the contextual notes.
/// </summary>
internal static class TraceReports
{
    private const int DefaultSummaryTop = 10;

    public static ReportDocument Build(
        string report,
        TraceSnapshot snapshot,
        ReportSelection selection,
        string store
    )
    {
        using AnalyticalDatabase database = new(snapshot);

        AnalyticalSelection.Apply(database, snapshot, selection);

        long sessions = report == "tokens"
            ? Convert.ToInt64(
                database.Query(
                    "selected token sessions",
                    "SELECT COUNT(DISTINCT session) FROM token_captures WHERE session IN (SELECT session FROM scope_session) " +
                        "AND (@actor IS NULL OR actor=@actor) AND (@source IS NULL OR provider=@source) " +
                        "AND (@since IS NULL OR COALESCE(source_time_utc,capture_time_utc)>=@since) AND (@until IS NULL OR COALESCE(source_time_utc,capture_time_utc)<@until)",
                    ("@actor", selection.Actor),
                    ("@source", selection.Source),
                    ("@since", selection.Lower is { } tokenLower
                        ? CommandDisplay.Utc(tokenLower)
                        : null),
                    ("@until", selection.Upper is { } tokenUpper
                        ? CommandDisplay.Utc(tokenUpper)
                        : null)
                ).Rows[0][0],
                CultureInfo.InvariantCulture
            )
            : Convert.ToInt64(
                database.Query("selected", "SELECT COUNT(*) FROM shown_session").Rows[0][0],
                CultureInfo.InvariantCulture
            );

        List<string> header = [
            $"Store: {store}.",
            $"Sessions selected: {sessions} ({selection.ScopeDescription}).",
            $"Time window: {selection.WindowDescription}.",
            $"Filters: {selection.FilterDescription}."
        ];

        IReadOnlyList<ReportTable> tables = report switch
        {
            "summary" => SummaryTables(database, selection),
            "commands" => new[] { Commands("commands", database, selection, selection.Top, byFrequency: false) },
            "operations" => new[] { Operations("operations", database, selection, selection.Top) },
            "timeline" => new[] { Timeline(database, selection) },
            "failures" => new[] { Anomalies("failures", database, selection, includeFailures: true) },
            "sessions" => new[] { Sessions(database, selection) },
            "gaps" => new[] { Gaps(database) },
            "raw" => new[] { Raw(database, selection) },
            "tokens" => TokenTables(database, selection),
            _ => throw new TraceException($"Unknown report '{report}'.")
        };

        IReadOnlyList<string> notes = Notes(database, selection, sessions, store, report);

        if (report == "tokens")
        {
            var tokenNotes = notes.ToList();

            tokenNotes.Add(
                "Claude rows use the latest reliable request snapshot; Codex rows sum deltas of cumulative counters. Cache and reasoning fields are provider-native subsets and are not added into total_tokens."
            );

            tokenNotes.Add(
                "Partial capture status marks incomplete coverage. Known counts remain visible; NULL means unknown. Capture-time fallback rows use collection time because transcript time was absent."
            );

            tokenNotes.Add(
                "Context capacity is shown separately as the maximum observed gauge, never summed. Provider totals are kept separate."
            );

            notes = tokenNotes;
        }

        return new ReportDocument($"AgentTrace {report} report", header, tables, notes);
    }

    /// <summary>Compact by default: one row per session, actors, and the top commands by duration and by frequency.</summary>
    private static ReportTable[] SummaryTables(AnalyticalDatabase database, ReportSelection selection)
    {
        int top = selection.Top ?? DefaultSummaryTop;

        List<ReportTable> tables = [
            Sessions(database, selection),
            Actors(database, selection),
            Commands("top_commands_by_duration", database, selection, top, byFrequency: false),
            Commands("top_commands_by_frequency", database, selection, top, byFrequency: true)
        ];

        if (selection.Detailed)
        {
            tables.Add(Timeline(database, selection));
            tables.Add(RepeatedIdentities(database, selection));
            tables.Add(Anomalies("anomalies", database, selection, includeFailures: false));
            tables.Add(Gaps(database));
        }

        return tables.ToArray();
    }

    private const string SessionsSql = """
        SELECT s.session AS session,
               ss.last_utc AS latest_utc,
               (SELECT COUNT(*) FROM list_event l JOIN events e ON e.event_id = l.event_id WHERE e.session = s.session) AS events,
               (SELECT COUNT(*) FROM win_event w WHERE w.session = s.session) AS context_events,
               (SELECT COALESCE(group_concat(actor_key, ';'), 'none') FROM (
                    SELECT COALESCE(e.actor, '(unspecified)') AS actor_key FROM win_event w JOIN events e ON e.event_id = w.event_id WHERE w.session = s.session
                    UNION
                    SELECT COALESCE(a.actor, '(unspecified)') FROM win_span w JOIN activity a ON a.span_id = w.span_id WHERE w.session = s.session
                    ORDER BY actor_key)) AS actors,
               (SELECT COALESCE(group_concat(part, ';'), 'none') FROM (
                    SELECT e.source || '=' || COUNT(*) AS part FROM win_event w JOIN events e ON e.event_id = w.event_id
                    WHERE w.session = s.session GROUP BY e.source ORDER BY e.source)) AS sources,
               (SELECT COALESCE(group_concat(src, ';'), 'none') FROM (
                    SELECT DISTINCT a.source AS src FROM win_span w JOIN activity a ON a.span_id = w.span_id
                    WHERE w.session = s.session ORDER BY a.source)) AS execution_sources,
               (SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = s.session AND a.is_command = 1 AND a.pairing_status = 'matched') AS command_pairs,
               (SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = s.session AND a.is_command = 0 AND a.pairing_status = 'matched') AS operation_pairs,
               (SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = s.session AND a.is_failure = 1) AS failures,
               (SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = s.session AND a.anomaly <> 'none') AS anomalies,
               f.window_start AS observed_start_utc,
               f.window_end AS observed_end_utc,
               f.window_ms AS observed_ms,
               f.command_coverage_ms,
               f.operation_coverage_ms,
               f.combined_coverage_ms,
               f.gap_ms,
               f.paused_ms
        FROM shown_session s
        JOIN sessions ss ON ss.session = s.session
        JOIN fact_session f ON f.session = s.session
        ORDER BY ss.last_utc DESC, s.session
        """;

    private static ReportTable Sessions(AnalyticalDatabase database, ReportSelection selection)
        => database.Query("sessions", SessionsSql, AnalyticalSelection.Parameters(selection));

    private const string ActorsSql = """
        SELECT k.session AS session,
               COALESCE(k.actor, '(unspecified)') AS actor,
               (SELECT COUNT(*) FROM list_event l JOIN events e ON e.event_id = l.event_id WHERE e.session = k.session AND e.actor IS k.actor) AS events,
               (SELECT COUNT(*) FROM win_event w JOIN events e ON e.event_id = w.event_id WHERE e.session = k.session AND e.actor IS k.actor) AS context_events,
               (SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = k.session AND a.actor IS k.actor AND a.is_command = 1 AND a.pairing_status = 'matched') AS command_pairs,
               (SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = k.session AND a.actor IS k.actor AND a.is_command = 0 AND a.pairing_status = 'matched') AS operation_pairs,
               (SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = k.session AND a.actor IS k.actor AND a.is_failure = 1) AS failures,
               (SELECT COUNT(*) FROM list_span l JOIN activity a ON a.span_id = l.span_id WHERE a.session = k.session AND a.actor IS k.actor AND a.anomaly <> 'none') AS anomalies,
               f.command_coverage_ms,
               f.operation_coverage_ms,
               f.paused_ms
        FROM (SELECT w.session AS session, e.actor AS actor FROM win_event w JOIN events e ON e.event_id = w.event_id
              UNION
              SELECT w.session, a.actor FROM win_span w JOIN activity a ON a.span_id = w.span_id) k
        JOIN fact_actor f ON f.session = k.session AND f.actor IS k.actor
        JOIN sessions ss ON ss.session = k.session
        ORDER BY ss.last_utc DESC, k.session, k.actor IS NOT NULL, k.actor
        """;

    private static ReportTable Actors(AnalyticalDatabase database, ReportSelection selection)
        => database.Query("actors", ActorsSql, AnalyticalSelection.Parameters(selection));

    private const string GapsSql = """
        SELECT g.session, g.start_utc, g.end_utc, g.duration_ms
        FROM fact_gap g
        JOIN sessions ss ON ss.session = g.session
        ORDER BY g.duration_ms DESC, g.session, g.start_utc
        """;

    private static ReportTable Gaps(AnalyticalDatabase database) => database.Query("gaps", GapsSql);

    /// <summary>
    /// Command ranking over matched executions grouped by exact fingerprint. The identity is the captured text when available,
    /// otherwise the fingerprint label; sums ignore unknown durations and sort them last.
    /// </summary>
    private const string CommandsSql = """
        WITH listed AS (
            SELECT a.* FROM list_span l JOIN activity a ON a.span_id = l.span_id
            WHERE a.is_command = 1 AND a.pairing_status = 'matched'),
        groups AS (
            SELECT fingerprint,
                   COALESCE(MAX(command_text), 'sha256:' || fingerprint || CASE WHEN MAX(sensitive) = 1 THEN ' (sensitive)' ELSE '' END) AS identity,
                   COUNT(*) AS executions,
                   COUNT(duration_ms) AS known_executions,
                   SUM(duration_ms) AS sum_ms,
                   AVG(duration_ms) AS avg_ms,
                   MAX(duration_ms) AS max_ms,
                   SUM(is_failure) AS failures,
                   SUM(ambiguous) AS ambiguous,
                   SUM(clock_invalid) AS clock_invalid,
                   COUNT(DISTINCT session) AS sessions,
                   COUNT(DISTINCT COALESCE(actor, '(unspecified)')) AS actors
            FROM listed
            GROUP BY fingerprint)
        SELECT ROW_NUMBER() OVER (ORDER BY {ORDER}) AS rank,
               g.identity,
               g.fingerprint AS command_fingerprint,
               g.executions, g.known_executions, g.sum_ms, g.avg_ms, g.max_ms, g.failures, g.ambiguous, g.clock_invalid,
               g.sessions, g.actors,
               (SELECT group_concat(src, ';') FROM (SELECT DISTINCT x.source AS src FROM listed x WHERE x.fingerprint IS g.fingerprint ORDER BY src)) AS sources
        FROM groups g
        ORDER BY {ORDER}
        LIMIT COALESCE(@top, -1)
        """;

    private const string DurationOrder = "g.sum_ms IS NULL, g.sum_ms DESC, g.executions DESC, g.fingerprint";
    private const string FrequencyOrder = "g.executions DESC, g.sum_ms IS NULL, g.sum_ms DESC, g.fingerprint";

    private static ReportTable Commands(
        string name,
        AnalyticalDatabase database,
        ReportSelection selection,
        int? top,
        bool byFrequency
    )
        =>
            database.Query(
                name,
                CommandsSql.Replace("{ORDER}", byFrequency ? FrequencyOrder : DurationOrder, StringComparison.Ordinal),
                AnalyticalSelection.Parameters(selection, top)
            );

    /// <summary>Operation ranking over matched executions grouped by source, kind and name.</summary>
    private const string OperationsSql = """
        WITH listed AS (
            SELECT a.* FROM list_span l JOIN activity a ON a.span_id = l.span_id
            WHERE a.is_command = 0 AND a.pairing_status = 'matched'),
        groups AS (
            SELECT source, COALESCE(kind, '') AS kind, COALESCE(name, '') AS name,
                   COUNT(*) AS executions,
                   COUNT(duration_ms) AS known_executions,
                   SUM(duration_ms) AS sum_ms,
                   AVG(duration_ms) AS avg_ms,
                   MAX(duration_ms) AS max_ms,
                   SUM(is_failure) AS failures,
                   SUM(ambiguous) AS ambiguous,
                   SUM(clock_invalid) AS clock_invalid,
                   COUNT(DISTINCT session) AS sessions,
                   COUNT(DISTINCT COALESCE(actor, '(unspecified)')) AS actors
            FROM listed
            GROUP BY source, COALESCE(kind, ''), COALESCE(name, ''))
        SELECT ROW_NUMBER() OVER (ORDER BY g.sum_ms IS NULL, g.sum_ms DESC, g.executions DESC, g.source, g.kind, g.name) AS rank,
               g.source, g.kind, g.name, g.executions, g.known_executions, g.sum_ms, g.avg_ms, g.max_ms, g.failures,
               g.ambiguous, g.clock_invalid, g.sessions, g.actors
        FROM groups g
        ORDER BY g.sum_ms IS NULL, g.sum_ms DESC, g.executions DESC, g.source, g.kind, g.name
        LIMIT COALESCE(@top, -1)
        """;

    private static ReportTable Operations(
        string name,
        AnalyticalDatabase database,
        ReportSelection selection,
        int? top
    )
        => database.Query(name, OperationsSql, AnalyticalSelection.Parameters(selection, top));

    private const string RepeatedSql = """
        SELECT a.session AS session,
               COALESCE(a.actor, '(unspecified)') AS actor,
               NULLIF(COALESCE(a.label, ''), '') AS label,
               COALESCE(MAX(a.command_text), 'sha256:' || a.fingerprint || CASE WHEN MAX(a.sensitive) = 1 THEN ' (sensitive)' ELSE '' END) AS identity,
               COUNT(*) AS executions,
               COALESCE(SUM(a.duration_ms), 0) AS known_ms
        FROM list_span l JOIN activity a ON a.span_id = l.span_id
        WHERE a.is_command = 1 AND a.pairing_status = 'matched'
        GROUP BY a.session, COALESCE(a.actor, '(unspecified)'), COALESCE(a.label, ''), COALESCE(a.fingerprint, '')
        HAVING COUNT(*) > 1
        ORDER BY executions DESC, a.session, COALESCE(a.fingerprint, '')
        """;

    private static ReportTable RepeatedIdentities(AnalyticalDatabase database, ReportSelection selection)
        => database.Query("repeated_identities", RepeatedSql, AnalyticalSelection.Parameters(selection));

    /// <summary>
    /// Timeline of listed executions and, only without a family, status or duration predicate, lifecycle and mark annotations.
    /// Rows are ordered by time, session and the start (or end) event sequence.
    /// </summary>
    private const string TimelineSql = """
        WITH timeline_rows AS (
            SELECT a.anchor_utc AS at_utc, a.pairing_status AS entry,
                   CASE WHEN a.is_command = 1 THEN 'command' ELSE 'operation' END AS family,
                   a.session AS session, COALESCE(a.actor, '(unspecified)') AS actor, a.source AS source, a.identity AS identity,
                   a.end_utc AS end_utc, a.duration_ms AS duration_ms, a.status AS status, a.exit_code AS exit_code,
                   a.label AS label, a.anomaly AS anomaly, NULL AS note, COALESCE(a.start_event_id, a.end_event_id, 0) AS sort_id
            FROM list_span l JOIN activity a ON a.span_id = l.span_id
            UNION ALL
            SELECT e.timestamp_utc, 'annotation', CASE WHEN e.type = 'mark' THEN 'mark' ELSE 'lifecycle' END,
                   e.session, COALESCE(e.actor, '(unspecified)'), e.source, e.type,
                   NULL, NULL, NULL, NULL, e.label, 'none', e.note, e.event_id
            FROM win_event w JOIN events e ON e.event_id = w.event_id
            WHERE @annotations = 1 AND e.type NOT IN ('command-start', 'command-end', 'operation-start', 'operation-end'))
        SELECT at_utc, entry, family, session, actor, source, identity, end_utc, duration_ms, status, exit_code, label, anomaly, note
        FROM timeline_rows
        ORDER BY at_utc, session, sort_id
        """;

    private static ReportTable Timeline(AnalyticalDatabase database, ReportSelection selection)
        => database.Query("timeline", TimelineSql, AnalyticalSelection.Parameters(selection));

    /// <summary>
    /// Actual failures (recorded failed, interrupted or incomplete, or a nonzero exit code) and pairing anomalies (unmatched,
    /// ambiguous or clock-invalid). The category column keeps them apart; a row can be both.
    /// </summary>
    private const string AnomaliesSql = """
        SELECT a.anchor_utc AS at_utc,
               CASE WHEN a.is_failure = 1 AND a.anomaly <> 'none' THEN 'failure+anomaly' WHEN a.is_failure = 1 THEN 'failure' ELSE 'anomaly' END AS category,
               CASE WHEN a.is_command = 1 THEN 'command' ELSE 'operation' END AS family,
               a.session AS session, COALESCE(a.actor, '(unspecified)') AS actor, a.source AS source, a.identity AS identity,
               a.pairing_status AS pairing_status, a.status AS status, a.exit_code AS exit_code, a.duration_ms AS duration_ms,
               a.anomaly AS anomaly, a.start_event_id AS start_event_id, a.end_event_id AS end_event_id
        FROM list_span l JOIN activity a ON a.span_id = l.span_id
        WHERE a.anomaly <> 'none' OR (@includeFailures = 1 AND a.is_failure = 1)
        ORDER BY a.anchor_utc, a.session, COALESCE(a.start_event_id, a.end_event_id, 0)
        """;

    private static ReportTable Anomalies(
        string name,
        AnalyticalDatabase database,
        ReportSelection selection,
        bool includeFailures
    )
        =>
            database.Query(
                name,
                AnomaliesSql,
                AnalyticalSelection.Parameters(selection, includeFailures: includeFailures)
            );

    private const string RawSql = """
        SELECT e.event_id, e.session, e.session_seq AS session_sequence, e.actor, e.source, e.timestamp_utc, e.type,
               e.command_text, e.command_fingerprint, e.sensitive, e.label, e.kind, e.name, e.exit_code, e.status, e.note, e.invocation_id,
               e.usage_identity, e.usage_revision, e.provider_version, e.agenttrace_version, e.capture_status, e.capture_reason,
               e.usage_model, e.usage_json, e.usage_timestamp_utc
        FROM list_event l JOIN events e ON e.event_id = l.event_id
        ORDER BY e.timestamp_utc, e.session, e.session_seq
        """;

    private static ReportTable Raw(AnalyticalDatabase database, ReportSelection selection)
        => database.Query("events", RawSql, AnalyticalSelection.Parameters(selection));

    private static ReportTable[] TokenTables(AnalyticalDatabase database, ReportSelection selection)
    {
        List<ReportTable> result = new();

        (string Name, object? Value)[] args = [
            ("@actor", selection.Actor),
            ("@source", selection.Source),
            ("@since", selection.Lower is { } lower ? CommandDisplay.Utc(lower) : null),
            ("@until", selection.Upper is { } upper ? CommandDisplay.Utc(upper) : null)
        ];

        const string time = " AND (@since IS NULL OR COALESCE(source_time_utc,captured_utc) >= @since) AND (@until IS NULL OR COALESCE(source_time_utc,captured_utc) < @until)";

        if (selection.Source is null or "claude")
        {
            result.Add(
                database.Query(
                    "claude_usage",
                    "SELECT session,COALESCE(actor,'(unknown)') AS actor,COALESCE(model,'(unknown)') AS model," +
                        "SUM(input_tokens) AS input_tokens,SUM(output_tokens) AS output_tokens,SUM(cache_creation_input_tokens) AS cache_creation_input_tokens," +
                        "SUM(cache_read_input_tokens) AS cache_read_input_tokens,SUM(ephemeral_5m_input_tokens) AS ephemeral_5m_input_tokens," +
                        "SUM(ephemeral_1h_input_tokens) AS ephemeral_1h_input_tokens,GROUP_CONCAT(DISTINCT capture_status) AS capture_statuses," +
                        "SUM(CASE WHEN source_time_utc IS NULL THEN 1 ELSE 0 END) AS capture_time_fallback_rows FROM claude_usage WHERE session IN (SELECT session FROM scope_session) " +
                        "AND (@actor IS NULL OR actor=@actor) AND (@source IS NULL OR @source='claude')" + time + " GROUP BY session,actor,model ORDER BY session,actor,model",
                    args
                )
            );
        }

        if (selection.Source is null or "codex")
        {
            result.Add(
                database.Query(
                    "codex_usage",
                    "SELECT session,COALESCE(actor,'(unknown)') AS actor,COALESCE(model,'(unknown)') AS model," +
                        "SUM(input_tokens) AS input_tokens,SUM(cached_input_tokens) AS cached_input_tokens,SUM(cache_write_input_tokens) AS cache_write_input_tokens,SUM(output_tokens) AS output_tokens," +
                        "SUM(reasoning_output_tokens) AS reasoning_output_tokens,SUM(total_tokens) AS total_tokens,GROUP_CONCAT(DISTINCT capture_status) AS capture_statuses," +
                        "SUM(CASE WHEN source_time_utc IS NULL THEN 1 ELSE 0 END) AS capture_time_fallback_rows FROM codex_usage WHERE session IN (SELECT session FROM scope_session) " +
                        "AND (@actor IS NULL OR actor=@actor) AND (@source IS NULL OR @source='codex')" + time + " GROUP BY session,actor,model ORDER BY session,actor,model",
                    args
                )
            );

            result.Add(
                database.Query(
                    "codex_context_capacity",
                    "SELECT session,COALESCE(actor,'(unknown)') AS actor,'(unknown)' AS model," +
                        "MAX(model_context_window) AS maximum_observed_context_window FROM codex_context WHERE session IN (SELECT session FROM scope_session) " +
                        "AND (@actor IS NULL OR actor=@actor) AND (@source IS NULL OR @source='codex')" +
                        " AND (@since IS NULL OR COALESCE(source_time_utc,capture_time_utc)>=@since) AND (@until IS NULL OR COALESCE(source_time_utc,capture_time_utc)<@until)" +
                        " GROUP BY session,actor,model ORDER BY session,actor,model",
                    args
                )
            );
        }

        result.Add(
            database.Query(
                "capture_quality",
                "WITH selected AS (SELECT provider,provider_version,agenttrace_version,session,actor,event_id,source_time_utc,capture_time_utc,usage_revision," +
                    "CASE WHEN provider='codex' AND usage_identity IS NOT NULL AND EXISTS (SELECT 1 FROM codex_usage effective WHERE effective.usage_identity=token_captures.usage_identity AND effective.capture_status!='complete') THEN 'partial' " +
                    "WHEN capture_status='complete' AND ((capture_identity IS NOT NULL AND EXISTS (SELECT 1 FROM token_captures prior WHERE prior.provider=token_captures.provider AND prior.capture_identity=token_captures.capture_identity AND prior.capture_status IN ('partial','failed') AND prior.event_id<token_captures.event_id)) " +
                    "OR (usage_identity IS NOT NULL AND EXISTS (SELECT 1 FROM token_captures prior WHERE prior.provider=token_captures.provider AND prior.usage_identity=token_captures.usage_identity AND prior.capture_status IN ('partial','failed') AND prior.event_id<token_captures.event_id))) THEN 'recovered' " +
                    "WHEN capture_status!='complete' AND usage_identity IS NOT NULL AND EXISTS (SELECT 1 FROM token_captures recovered WHERE recovered.provider=token_captures.provider " +
                    "AND recovered.usage_identity=token_captures.usage_identity AND recovered.capture_status='complete' " +
                    "AND NOT EXISTS (SELECT 1 FROM token_captures later WHERE later.provider=recovered.provider AND later.usage_identity=recovered.usage_identity " +
                    "AND later.capture_status IN ('partial','failed') AND (COALESCE(later.source_time_utc,later.capture_time_utc)>COALESCE(recovered.source_time_utc,recovered.capture_time_utc) " +
                    "OR (COALESCE(later.source_time_utc,later.capture_time_utc)=COALESCE(recovered.source_time_utc,recovered.capture_time_utc) AND later.usage_revision>recovered.usage_revision)))) THEN 'recovered' " +
                    "WHEN capture_identity IS NOT NULL AND EXISTS (SELECT 1 FROM token_captures recovered WHERE recovered.provider=token_captures.provider " +
                    "AND recovered.capture_identity=token_captures.capture_identity AND recovered.capture_status='complete' " +
                    "AND NOT EXISTS (SELECT 1 FROM token_captures later WHERE later.provider=recovered.provider AND later.capture_identity=recovered.capture_identity AND later.event_id>recovered.event_id)) THEN 'recovered' " +
                    "WHEN provider='claude' AND usage_identity IS NOT NULL AND EXISTS (SELECT 1 FROM events ambiguous WHERE ambiguous.source='claude' AND ambiguous.usage_identity=token_captures.usage_identity AND ambiguous.native_origin_session_id IS NULL GROUP BY ambiguous.usage_identity HAVING COUNT(DISTINCT ambiguous.session)>1) THEN 'partial' " +
                    "WHEN capture_identity IS NOT NULL AND EXISTS (SELECT 1 FROM token_captures recovered WHERE recovered.provider=token_captures.provider " +
                    "AND recovered.native_thread_id=token_captures.native_thread_id AND recovered.native_turn_id=token_captures.native_turn_id " +
                    "AND recovered.capture_status='complete' AND NOT EXISTS (SELECT 1 FROM token_captures later WHERE later.provider=recovered.provider " +
                    "AND later.native_thread_id=recovered.native_thread_id AND later.native_turn_id=recovered.native_turn_id AND later.event_id>recovered.event_id)) THEN 'recovered' ELSE capture_status END AS effective_status," +
                    "COALESCE(capture_identity,usage_identity,CAST(event_id AS TEXT)) AS quality_identity FROM token_captures), " +
                    "ranked AS (SELECT *,ROW_NUMBER() OVER(PARTITION BY provider,quality_identity ORDER BY event_id DESC) AS identity_rank FROM selected), " +
                    "effective_quality AS (SELECT * FROM ranked WHERE identity_rank=1) " +
                    "SELECT provider,COALESCE(provider_version,'(unknown)') AS provider_version," +
                    "COALESCE(agenttrace_version,'(unknown)') AS agenttrace_version,effective_status AS capture_status," +
                    "COUNT(*) AS capture_records FROM effective_quality WHERE session IN (SELECT session FROM scope_session) " +
                    "AND (@actor IS NULL OR actor=@actor) AND (@source IS NULL OR provider=@source) " +
                    "AND (@since IS NULL OR COALESCE(source_time_utc,capture_time_utc)>=@since) AND (@until IS NULL OR COALESCE(source_time_utc,capture_time_utc)<@until) " +
                    "GROUP BY provider,provider_version,agenttrace_version,effective_status ORDER BY provider,provider_version,agenttrace_version,capture_status",
                args
            )
        );

        return result.ToArray();
    }

    /// <summary>Counts that decide which contextual notes apply. They are read from the same selection as the report rows.</summary>
    private const string NoteFlagsSql = """
        SELECT
            (SELECT COUNT(*) FROM win_span w JOIN activity a ON a.span_id = w.span_id WHERE a.ambiguous = 1) AS ambiguous_spans,
            (SELECT COUNT(*) FROM fact_session WHERE ambiguous_pauses = 1) AS ambiguous_pauses,
            (SELECT COUNT(*) FROM win_span w JOIN activity a ON a.span_id = w.span_id WHERE a.clock_invalid = 1) AS clock_invalid_spans,
            (SELECT COUNT(*) FROM win_event w JOIN events e ON e.event_id = w.event_id WHERE e.source IN ('claude', 'codex')) + (SELECT COUNT(*) FROM win_span w JOIN activity a ON a.span_id = w.span_id WHERE a.source IN ('claude', 'codex')) AS hook_records,
            (SELECT COUNT(*) FROM win_event w JOIN events e ON e.event_id = w.event_id WHERE e.source = 'manual') + (SELECT COUNT(*) FROM win_span w JOIN activity a ON a.span_id = w.span_id WHERE a.source = 'manual') AS manual_records,
            (SELECT COUNT(*) FROM win_span w JOIN activity a ON a.span_id = w.span_id WHERE a.sensitive = 1) AS sensitive_spans,
            (SELECT COUNT(*) FROM win_event w JOIN events e ON e.event_id = w.event_id WHERE e.actor IS NULL) AS unspecified_actor_events
        """;

    private static IReadOnlyList<string> Notes(
        AnalyticalDatabase database,
        ReportSelection selection,
        long sessions,
        string store,
        string report
    )
    {
        object?[] flags = database.Query("notes", NoteFlagsSql).Rows[0];

        long Flag(int index) => Convert.ToInt64(flags[index], CultureInfo.InvariantCulture);

        List<string> notes = new();

        if (sessions == 0)
        {
            notes.Add(
                report == "tokens"
                    ? "No token usage or capture data matched the selection; no data is not zero consumption."
                    : selection.Scope == SessionScopeKind.Explicit
                        ? $"No recorded events for session '{selection.SessionKey}' in the configured store; an empty selection is a valid result."
                        : $"No recorded events matched the selection in the configured store ({store}); an empty selection is a valid result."
            );
        }

        if (report == "summary")
        {
            long tokenRows = Convert.ToInt64(
                database.Query(
                    "token-note",
                    "SELECT COUNT(*) FROM token_captures WHERE session IN (SELECT session FROM scope_session) " +
                        "AND (@actor IS NULL OR actor=@actor) AND (@source IS NULL OR provider=@source) " +
                        "AND (@since IS NULL OR COALESCE(source_time_utc,capture_time_utc)>=@since) AND (@until IS NULL OR COALESCE(source_time_utc,capture_time_utc)<@until)",
                    ("@actor", selection.Actor),
                    ("@source", selection.Source),
                    ("@since", selection.Lower is { } lower ? CommandDisplay.Utc(lower) : null),
                    ("@until", selection.Upper is { } upper ? CommandDisplay.Utc(upper) : null)
                ).Rows[0][0],
                CultureInfo.InvariantCulture
            );

            if (tokenRows > 0)
            {
                notes.Add(
                    "Selected sessions include token telemetry or capture diagnostics; see `agenttrace report tokens` for provider-specific usage and quality."
                );
            }
        }

        if (report == "tokens")
        {
            return notes;
        }

        notes.Add(
            "Observed windows and coverage are per session: bounded to the selected time window intersected with that session's observed records, and never spanning independent sessions."
        );

        notes.Add(
            "Coverage is contextual: it uses session, time, actor and source selection only. --command, --kind, --status and --min-duration change listings and counts, not coverage."
        );

        notes.Add(
            "Coverage is an interval union after actor-specific pauses are removed. Unattributed gaps are not model thinking time; they may include latency, human waiting, unwrapped commands, uninstrumented MCP activity or paused intervals."
        );

        notes.Add(
            "Durations are UTC timestamp differences between recorded endpoints, not measured process runtimes. A matched execution keeps its full observed duration even when it extends outside the window."
        );

        if (selection.MinDurationMs is not null)
        {
            notes.Add(
                "--min-duration applies to executions only. command_pairs, operation_pairs, failures and anomalies count executions with a known duration at or above the threshold, so unmatched and unknown-duration executions are left out of them. events and context_events count recorded records and are not filtered by duration."
            );
        }

        if (sessions > 1)
        {
            notes.Add(
                "Coverage and gap totals across several sessions are sums of per-session figures. Sessions may overlap in time, so these are not wall-clock time."
            );
        }

        if (Flag(0) > 0)
        {
            notes.Add(
                "Ambiguous FIFO pairings are estimates and are flagged. Identical overlapping commands pair first in, first out; distinct --label values avoid the ambiguity."
            );
        }

        if (Flag(1) > 0)
        {
            notes.Add(
                "AMBIGUOUS pause/resume FIFO interpretation: identical overlapping pauses of one actor pair first in, first out, so that actor's pause coverage is an estimate for the affected session."
            );
        }

        if (Flag(2) > 0)
        {
            notes.Add(
                "Invalid-clock pairs (end before start) have no duration, so they are counted as anomalies and add nothing to duration totals. A recorded failed status or nonzero exit code still counts as a failure."
            );
        }

        if (Flag(3) > 0)
        {
            notes.Add(
                "Hook-observed records are observations at documented native hook callbacks, not complete process monitoring. Native exit codes are never inferred, and an observed result is neither success nor failure."
            );
        }

        if (Flag(4) > 0)
        {
            notes.Add(
                "Manual command activity and outcomes are agent-reported; the recorder does not execute or independently verify commands."
            );
        }

        if (Flag(5) > 0)
        {
            notes.Add(
                "Sensitive commands are identified only by unkeyed SHA-256 fingerprints. These support matching; they do not protect low-entropy secrets from guessing."
            );
        }

        if (Flag(6) > 0)
        {
            notes.Add(
                "Actor attribution is incomplete where callers omitted --actor; independent writers may share an undifferentiated stream."
            );
        }

        return notes;
    }
}
