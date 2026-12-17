using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DotNetAiWorkbench.AgentTrace;

internal sealed record SchemaColumn(string Name, string Description);

internal sealed record SchemaTable(
    string Name,
    string Description,
    string[] Definition,
    IReadOnlyList<SchemaColumn> Columns
);

/// <summary>
/// The analytical schema: each table's CREATE definition and its documentation come from one place, so `sql --schema` lists the
/// real tables and columns and every column has a meaning.
/// </summary>
internal static class AnalyticalSchema
{
    public static readonly IReadOnlyList<SchemaTable> Tables =
    [
        new(
            "events",
            "One row per recorded event in the configured store (all sessions), unchanged except for normalized source.",
            [
                "event_id INTEGER PRIMARY KEY",
                "session_seq INTEGER NOT NULL",
                "session TEXT NOT NULL",
                "actor TEXT",
                "source TEXT NOT NULL",
                "raw_source TEXT",
                "timestamp_utc TEXT NOT NULL",
                "type TEXT NOT NULL",
                "command_text TEXT",
                "command_fingerprint TEXT",
                "sensitive INTEGER NOT NULL",
                "label TEXT",
                "kind TEXT",
                "name TEXT",
                "exit_code INTEGER",
                "status TEXT",
                "note TEXT",
                "invocation_id TEXT",
                "schema_version INTEGER NOT NULL",
                "usage_identity TEXT",
                "usage_revision INTEGER",
                "provider_version TEXT",
                "agenttrace_version TEXT",
                "capture_status TEXT",
                "capture_reason TEXT",
                "usage_model TEXT",
                "usage_json TEXT",
                "usage_timestamp_utc TEXT",
                "native_thread_id TEXT",
                "native_session_id TEXT",
                "native_turn_id TEXT",
                "native_root_turn_id TEXT",
                "native_response_id TEXT",
                "native_origin_session_id TEXT",
                "capture_identity TEXT",
                "cwd_outside_session_root INTEGER"
            ],
            [
                new(
                    "event_id",
                    "Snapshot-local identifier, assigned per session in recorded order; joins to start_event_id and end_event_id."
                ),
                new(
                    "session_seq",
                    "1-based position of the event within its session in recorded order; identical across JSONL and SQLite."
                ),
                new("session", "Session key, exactly as recorded (for example claude:<native id> or a caller key)."),
                new("actor", "Actor key; NULL when the event was recorded without an actor."),
                new(
                    "source",
                    "Normalized source: claude or codex for hook observations, manual when the stored source is absent."
                ),
                new("raw_source", "Stored source exactly as recorded; NULL for manual and historical events."),
                new(
                    "timestamp_utc",
                    "UTC timestamp, fixed-width text yyyy-MM-ddTHH:mm:ss.fffffffZ; sorts lexically as time."
                ),
                new(
                    "type",
                    "Event type: command/operation edges, lifecycle markers, mark, token-usage or token-capture."
                ),
                new(
                    "command_text",
                    "Captured exact command text on command-start events only; NULL when fingerprint-only, sensitive or on any end event."
                ),
                new(
                    "command_fingerprint",
                    "Unkeyed SHA-256 of the exact command text, lowercase hex. Exact identity for command aggregation."
                ),
                new("sensitive", "1 when the command was recorded with a sensitivity flag, otherwise 0."),
                new("label", "Optional caller or hook label that disambiguates identical executions."),
                new("kind", "Declared operation kind (operation events; compaction for native compaction)."),
                new("name", "Declared operation name (operation events)."),
                new("exit_code", "Reported exit code exactly as recorded; never inferred from text or from a hook."),
                new("status", "Recorded status exactly as reported (end events)."),
                new("note", "Note of a lifecycle or mark annotation."),
                new("invocation_id", "Native hook invocation key for hook observations; NULL for manual events."),
                new("schema_version", "Raw event schema version (1)."),
                new("usage_identity", "Provider-native request or observation identity; NULL for ordinary events."),
                new(
                    "usage_revision",
                    "Transcript byte offset or snapshot revision used for replay-safe reconciliation."
                ),
                new("provider_version", "Provider-produced transcript version; NULL when unknown."),
                new("agenttrace_version", "Capturing AgentTrace version."),
                new("capture_status", "complete, partial or failed capture quality."),
                new("capture_reason", "Sanitized diagnostic code."),
                new("usage_model", "Provider-reported model; NULL when unknown."),
                new("usage_json", "Allowlisted provider-native numeric metrics only; never raw transcript JSON."),
                new(
                    "usage_timestamp_utc",
                    "Provider timestamp for usage, NULL when absent; capture time remains timestamp_utc."
                ),
                new("native_thread_id", "Provider-native Codex thread identity when available."),
                new("native_session_id", "Provider-native Codex root session identity when available."),
                new("native_turn_id", "Provider-native Codex turn identity when available."),
                new("native_root_turn_id", "Provider-native Codex root turn identity when available."),
                new("native_response_id", "Provider-native Codex response identity when available."),
                new("native_origin_session_id", "Provider-native Claude origin session when available."),
                new("capture_identity", "Stable logical turn/stream identity for a coverage observation."),
                new("cwd_outside_session_root", "1 when a hook callback reported an existing directory rooted outside the session's original worktree; NULL when not observed or false.")
            ]
        ),
        new(
            "commands",
            "One row per command execution: a matched start and end pair, or an unmatched start or end on its own.",
            [
                "span_id INTEGER PRIMARY KEY",
                "session TEXT NOT NULL",
                "actor TEXT",
                "source TEXT NOT NULL",
                "pairing_status TEXT NOT NULL",
                "start_event_id INTEGER",
                "end_event_id INTEGER",
                "start_utc TEXT",
                "end_utc TEXT",
                "duration_ms REAL",
                "ambiguous INTEGER NOT NULL",
                "clock_invalid INTEGER NOT NULL",
                "recorded_status TEXT",
                "status TEXT",
                "exit_code INTEGER",
                "is_failure INTEGER NOT NULL",
                "command_text TEXT",
                "command_fingerprint TEXT",
                "sensitive INTEGER NOT NULL",
                "label TEXT",
                "invocation_id TEXT"
            ],
            [
                new("span_id", "Snapshot-local identifier of the command execution."),
                new("session", "Session key of the execution."),
                new("actor", "Actor key of the execution; NULL when recorded without an actor."),
                new("source", "Normalized source: claude, codex or manual."),
                new("pairing_status", "matched, unmatched-start or unmatched-end. Only matched rows have a duration."),
                new("start_event_id", "events.event_id of the start; NULL for an unmatched end."),
                new("end_event_id", "events.event_id of the end; NULL for an unmatched start."),
                new("start_utc", "UTC start timestamp; NULL when there is no start event."),
                new("end_utc", "UTC end timestamp; NULL when there is no end event."),
                new(
                    "duration_ms",
                    "End minus start in milliseconds for a valid matched pair. NULL for unmatched endpoints and invalid clocks."
                ),
                new(
                    "ambiguous",
                    "1 when identical overlapping starts paired first in, first out; the duration is then an estimate."
                ),
                new(
                    "clock_invalid",
                    "1 when the end precedes the start; the duration is NULL and the pair is an anomaly."
                ),
                new("recorded_status", "Status exactly as recorded on the end event; NULL when absent."),
                new(
                    "status",
                    "recorded_status when present, else reported success or reported failure from exit_code, else NULL."
                ),
                new("exit_code", "Reported exit code from the end event; NULL when absent."),
                new(
                    "is_failure",
                    "1 when the recorded status is failed, interrupted or incomplete, or the exit code is nonzero. Anomalies are not failures."
                ),
                new(
                    "command_text",
                    "Captured exact text from the start event; NULL when fingerprint-only or sensitive."
                ),
                new("command_fingerprint", "Exact command identity: unkeyed SHA-256 of the text, lowercase hex."),
                new("sensitive", "1 when recorded with a sensitivity flag."),
                new("label", "Optional label that disambiguates identical executions."),
                new("invocation_id", "Native hook invocation key; NULL for manual events.")
            ]
        ),
        new(
            "operations",
            "One row per declared operation: a matched start and end pair, or an unmatched endpoint.",
            [
                "span_id INTEGER PRIMARY KEY",
                "session TEXT NOT NULL",
                "actor TEXT",
                "source TEXT NOT NULL",
                "pairing_status TEXT NOT NULL",
                "start_event_id INTEGER",
                "end_event_id INTEGER",
                "start_utc TEXT",
                "end_utc TEXT",
                "duration_ms REAL",
                "ambiguous INTEGER NOT NULL",
                "clock_invalid INTEGER NOT NULL",
                "recorded_status TEXT",
                "status TEXT",
                "exit_code INTEGER",
                "is_failure INTEGER NOT NULL",
                "kind TEXT",
                "name TEXT",
                "label TEXT",
                "invocation_id TEXT"
            ],
            [
                new("span_id", "Snapshot-local identifier of the operation."),
                new("session", "Session key of the operation."),
                new("actor", "Actor key; NULL when recorded without an actor."),
                new("source", "Normalized source: claude, codex or manual."),
                new("pairing_status", "matched, unmatched-start or unmatched-end."),
                new("start_event_id", "events.event_id of the start; NULL for an unmatched end."),
                new("end_event_id", "events.event_id of the end; NULL for an unmatched start."),
                new("start_utc", "UTC start timestamp; NULL when there is no start event."),
                new("end_utc", "UTC end timestamp; NULL when there is no end event."),
                new("duration_ms", "End minus start in milliseconds for a valid matched pair; NULL otherwise."),
                new("ambiguous", "1 when paired first in, first out; the duration is then an estimate."),
                new("clock_invalid", "1 when the end precedes the start."),
                new("recorded_status", "Status exactly as recorded on the end event; NULL when absent."),
                new(
                    "status",
                    "recorded_status when present, else reported success or reported failure from exit_code, else NULL."
                ),
                new("exit_code", "Reported exit code, NULL for operations that carry none."),
                new(
                    "is_failure",
                    "1 when the recorded status is failed, interrupted or incomplete, or the exit code is nonzero."
                ),
                new("kind", "Declared operation kind, such as external, mcp or file-read, or compaction."),
                new("name", "Declared operation name."),
                new("label", "Optional label that disambiguates identical operations."),
                new("invocation_id", "Native hook invocation key; NULL for manual operations.")
            ]
        ),
        new(
            "sessions",
            "One row per session in the store, over its whole recorded window (no selection applied).",
            [
                "session TEXT PRIMARY KEY",
                "actor_count INTEGER NOT NULL",
                "event_count INTEGER NOT NULL",
                "sources TEXT NOT NULL",
                "command_pairs INTEGER NOT NULL",
                "operation_pairs INTEGER NOT NULL",
                "failures INTEGER NOT NULL",
                "anomalies INTEGER NOT NULL",
                "first_utc TEXT NOT NULL",
                "last_utc TEXT NOT NULL",
                "observed_ms REAL NOT NULL",
                "command_coverage_ms REAL NOT NULL",
                "operation_coverage_ms REAL NOT NULL",
                "combined_coverage_ms REAL NOT NULL",
                "gap_ms REAL NOT NULL",
                "paused_ms REAL NOT NULL"
            ],
            [
                new("session", "Session key."),
                new("actor_count", "Distinct actors in the session; an unspecified actor counts once."),
                new("event_count", "Recorded events in the session."),
                new("sources", "Normalized source counts, for example claude=3;manual=2."),
                new("command_pairs", "Matched command executions."),
                new("operation_pairs", "Matched operation executions."),
                new(
                    "failures",
                    "Actual failures among command and operation executions, including unmatched ends with a failure status."
                ),
                new("anomalies", "Unmatched endpoints, ambiguous pairs and clock-invalid pairs."),
                new("first_utc", "UTC timestamp of the first recorded event."),
                new("last_utc", "UTC timestamp of the last recorded event."),
                new("observed_ms", "last_utc minus first_utc: the observed window of recorded events."),
                new(
                    "command_coverage_ms",
                    "Interval union of matched command durations, actor pauses excluded. Not a sum of durations."
                ),
                new("operation_coverage_ms", "Interval union of matched operation durations, actor pauses excluded."),
                new("combined_coverage_ms", "Interval union of command and operation durations together."),
                new("gap_ms", "observed_ms minus combined_coverage_ms: unattributed time, not idle or thinking time."),
                new("paused_ms", "Union of this session's actor pause intervals inside the observed window.")
            ]
        ),
        new(
            "actors",
            "One row per session and actor (NULL actor is unspecified), over the whole recorded window.",
            [
                "session TEXT NOT NULL",
                "actor TEXT",
                "event_count INTEGER NOT NULL",
                "command_pairs INTEGER NOT NULL",
                "operation_pairs INTEGER NOT NULL",
                "failures INTEGER NOT NULL",
                "anomalies INTEGER NOT NULL",
                "command_coverage_ms REAL NOT NULL",
                "operation_coverage_ms REAL NOT NULL",
                "paused_ms REAL NOT NULL"
            ],
            [
                new("session", "Session key."),
                new("actor", "Actor key; NULL when the events were recorded without an actor."),
                new("event_count", "Recorded events of this actor in the session."),
                new("command_pairs", "Matched command executions of this actor."),
                new("operation_pairs", "Matched operation executions of this actor."),
                new("failures", "Actual failures of this actor."),
                new("anomalies", "Pairing anomalies of this actor."),
                new("command_coverage_ms", "Interval union of this actor's command durations, its own pauses excluded."),
                new(
                    "operation_coverage_ms",
                    "Interval union of this actor's operation durations, its own pauses excluded."
                ),
                new("paused_ms", "Union of this actor's pause intervals inside the session's observed window.")
            ]
        ),
        new(
            "gaps",
            "Unattributed intervals inside each session's observed window, one row per gap.",
            ["session TEXT NOT NULL", "start_utc TEXT NOT NULL", "end_utc TEXT NOT NULL", "duration_ms REAL NOT NULL"],
            [
                new("session", "Session key; gaps never span sessions."),
                new("start_utc", "UTC start of the unattributed interval."),
                new("end_utc", "UTC end of the unattributed interval."),
                new("duration_ms", "Length of the unattributed interval in milliseconds.")
            ]
        ),
        new(
            "claude_usage",
            "One effective request snapshot per Claude native request/message identity; safe to sum by session/model/time.",
            [
                "usage_identity TEXT PRIMARY KEY",
                "session TEXT NOT NULL",
                "actor TEXT",
                "model TEXT",
                "source_time_utc TEXT",
                "captured_utc TEXT NOT NULL",
                "input_tokens INTEGER",
                "output_tokens INTEGER",
                "cache_creation_input_tokens INTEGER",
                "cache_read_input_tokens INTEGER",
                "ephemeral_5m_input_tokens INTEGER",
                "ephemeral_1h_input_tokens INTEGER",
                "service_tier TEXT",
                "provider_version TEXT",
                "agenttrace_version TEXT",
                "capture_status TEXT NOT NULL",
                "capture_reason TEXT"
            ],
            [
                new("usage_identity", "Provider request/message identity after reconciliation."),
                new("session", "Original session that first observed this request."),
                new("actor", "Original actor credited with this request."),
                new("model", "Provider-reported model; unknown remains NULL."),
                new("source_time_utc", "Provider transcript timestamp; NULL when absent."),
                new("captured_utc", "AgentTrace observation timestamp; used only as labeled fallback."),
                new("input_tokens", "Claude input_tokens; unknown is NULL."),
                new("output_tokens", "Claude output_tokens; unknown is NULL."),
                new("cache_creation_input_tokens", "Claude cache creation input tokens."),
                new("cache_read_input_tokens", "Claude cache read input tokens."),
                new("ephemeral_5m_input_tokens", "Optional Claude 5 minute cache creation metric."),
                new("ephemeral_1h_input_tokens", "Optional Claude 1 hour cache creation metric."),
                new("service_tier", "Optional source service_tier."),
                new("provider_version", "Version recorded in the source transcript."),
                new("agenttrace_version", "Version of AgentTrace that captured this row."),
                new(
                    "capture_status",
                    "complete, partial or failed; quality of observed structure, not billing completeness."
                ),
                new("capture_reason", "Sanitized diagnostic code; no transcript content." )
            ]
        ),
        new(
            "codex_usage",
            "One additive Codex response row from native token_usage_record.payload.usage; cumulative fields are excluded.",
            [
                "usage_identity TEXT PRIMARY KEY",
                "native_thread_id TEXT",
                "native_session_id TEXT",
                "native_turn_id TEXT",
                "native_root_turn_id TEXT",
                "native_response_id TEXT",
                "session TEXT NOT NULL",
                "actor TEXT",
                "model TEXT",
                "source_time_utc TEXT",
                "captured_utc TEXT NOT NULL",
                "input_tokens INTEGER",
                "cached_input_tokens INTEGER",
                "cache_write_input_tokens INTEGER",
                "output_tokens INTEGER",
                "reasoning_output_tokens INTEGER",
                "total_tokens INTEGER",
                "provider_version TEXT",
                "agenttrace_version TEXT",
                "capture_status TEXT NOT NULL",
                "capture_reason TEXT"
            ],
            [
                new("usage_identity", "Stable original native thread and response identity."),
                new("native_thread_id", "Provider-native Codex thread ID."),
                new("native_session_id", "Provider-native Codex root session ID."),
                new("native_turn_id", "Provider-native Codex turn ID."),
                new("native_root_turn_id", "Provider-native Codex root turn ID."),
                new("native_response_id", "Provider-native response ID."),
                new("session", "Native Codex session."),
                new("actor", "Native thread actor; unresolved lineage is not inferred."),
                new("model", "Model only when available from native metadata."),
                new("source_time_utc", "Provider transcript timestamp; NULL when absent."),
                new("captured_utc", "AgentTrace observation timestamp."),
                new("input_tokens", "Codex response input_tokens."),
                new("cached_input_tokens", "Codex response cached_input_tokens; subset, not added to total."),
                new(
                    "cache_write_input_tokens",
                    "Optional response cache-write input tokens, retained when observed."
                ),
                new("output_tokens", "Codex response output_tokens."),
                new("reasoning_output_tokens", "Codex response reasoning_output_tokens; subset, not added to total."),
                new("total_tokens", "Codex response total_tokens."),
                new("provider_version", "session_meta.payload.cli_version when present."),
                new("agenttrace_version", "Version of AgentTrace that captured this row."),
                new("capture_status", "complete, partial or failed."),
                new("capture_reason", "Sanitized diagnostic code.")
            ]
        ),
        new(
            "codex_context",
            "Non-additive model_context_window observations from native token_count.info; never consumption.",
            [
                "event_id INTEGER PRIMARY KEY",
                "session TEXT NOT NULL",
                "actor TEXT",
                "native_thread_id TEXT",
                "model_context_window INTEGER",
                "source_time_utc TEXT",
                "capture_time_utc TEXT NOT NULL"
            ],
            [
                new("event_id", "Observed event identifier."),
                new("session", "AgentTrace native thread session."),
                new("actor", "Thread actor where the gauge was observed."),
                new("native_thread_id", "Provider-native Codex thread ID."),
                new("model_context_window", "Context window capacity gauge; not token consumption."),
                new("source_time_utc", "Provider transcript timestamp when available."),
                new("capture_time_utc", "AgentTrace observation timestamp.")
            ]
        ),
        new(
            "token_captures",
            "One row per usage record or sanitized capture diagnostic event; retries do not represent model requests.",
            [
                "event_id INTEGER PRIMARY KEY",
                "session TEXT NOT NULL",
                "actor TEXT",
                "provider TEXT NOT NULL",
                "capture_time_utc TEXT NOT NULL",
                "source_time_utc TEXT",
                "provider_version TEXT",
                "agenttrace_version TEXT",
                "capture_status TEXT NOT NULL",
                "capture_reason TEXT",
                "usage_identity TEXT",
                "usage_revision INTEGER",
                "capture_identity TEXT",
                "native_thread_id TEXT",
                "native_turn_id TEXT"
            ],
            [
                new("event_id", "Recorded event identifier."),
                new("session", "Session key."),
                new("actor", "Actor key."),
                new("provider", "claude or codex."),
                new("capture_time_utc", "Time the callback recorded this observation."),
                new("source_time_utc", "Provider time when available."),
                new("provider_version", "Transcript-produced version; NULL means unknown."),
                new("agenttrace_version", "Capturing AgentTrace version."),
                new("capture_status", "complete, partial or failed."),
                new("capture_reason", "Sanitized diagnostic code."),
                new("usage_identity", "Model usage identity when a token observation exists.")
                ,
                new("usage_revision", "Provider observation revision/stream offset when available.")
                ,
                new("capture_identity", "Stable logical turn/stream identity for unresolved coverage.")
                ,
                new("native_thread_id", "Native thread identity when known.")
                ,
                new("native_turn_id", "Native turn identity when known.")
            ]
        )
    ];
}

/// <summary>
/// A transient analytical database: one in-memory SQLite connection for one invocation, populated from one snapshot in one
/// transaction. It is never the store's connection and never attaches the store. Changes disappear when it is disposed.
/// </summary>
internal sealed class AnalyticalDatabase : IDisposable
{
    private readonly SqliteConnection _connection;

    public AnalyticalDatabase(TraceSnapshot snapshot)
    {
        AnalyticalSqlite.EnsureProvider();

        _connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = ":memory:", Pooling = false }.ToString()
        );

        _connection.Open();

        // Case-insensitive, Unicode-aware substring test used by --command and available to SQL as contains_text(text, pattern).
        // SQLite's own lower() is ASCII-only, so it cannot provide this matching.
        _connection.CreateFunction<string?, string?, bool>(
            "contains_text",
            (text, pattern) => text is not null
                && pattern is not null
                && text.Contains(pattern, StringComparison.OrdinalIgnoreCase),
            isDeterministic: true
        );

        foreach (SchemaTable table in AnalyticalSchema.Tables)
        {
            using SqliteCommand create = _connection.CreateCommand();

            create.CommandText = $"CREATE TABLE {table.Name} ({string.Join(", ", table.Definition)})";
            create.ExecuteNonQuery();
        }

        using (SqliteCommand createDecisions = _connection.CreateCommand())
        {
            createDecisions.CommandText = "CREATE TEMP TABLE effective_token_decisions (provider TEXT NOT NULL, usage_identity TEXT NOT NULL, session TEXT, actor TEXT, source_time_utc TEXT, capture_time_utc TEXT, provider_version TEXT, agenttrace_version TEXT, capture_status TEXT NOT NULL, capture_reason TEXT)";
            createDecisions.ExecuteNonQuery();
        }

        AnalyticalSelection.CreateTables(this);
        Populate(snapshot);
    }

    /// <summary>Runs one or more SQL statements and returns each result set in order; statements without a result set succeed silently.</summary>
    public IReadOnlyList<ReportTable> Execute(string sql)
    {
        List<ReportTable> results = new();

        try
        {
            using SqliteCommand command = _connection.CreateCommand();

            command.CommandText = sql;

            using SqliteDataReader reader = command.ExecuteReader();
            int set = 0;

            do
            {
                if (reader.FieldCount == 0)
                {
                    continue;
                }

                results.Add(ReadTable($"result-{++set}", reader));
            }
            while (reader.NextResult());
        }
        catch (SqliteException ex)
        {
            throw new TraceException($"SQL error: {ex.Message}", ex);
        }

        return results;
    }

    /// <summary>
    /// Runs one parameterized SELECT and returns its result set under <paramref name="name"/>. Every predefined report reads its
    /// rows through this method, the same path that ad hoc SQL uses. Parameters the statement does not name are ignored.
    /// </summary>
    public ReportTable Query(
        string name,
        string sql,
        params (string Name, object? Value)[] parameters
    )
    {
        try
        {
            using SqliteCommand command = Bind(sql, parameters);
            using SqliteDataReader reader = command.ExecuteReader();

            return ReadTable(name, reader);
        }
        catch (SqliteException ex)
        {
            throw new TraceException($"SQL error in '{name}': {ex.Message}", ex);
        }
    }

    /// <summary>Runs one or more parameterized statements that return no rows (selection setup and fact preparation).</summary>
    public void Run(string sql, params (string Name, object? Value)[] parameters)
    {
        try
        {
            using SqliteCommand command = Bind(sql, parameters);

            command.ExecuteNonQuery();
        }
        catch (SqliteException ex)
        {
            throw new TraceException($"SQL error: {ex.Message}", ex);
        }
    }

    /// <summary>Inserts positional rows into a table in its own transaction (used for interval facts computed in C#).</summary>
    internal void InsertRows(string table, IReadOnlyList<object?[]> rows)
    {
        using SqliteTransaction transaction = _connection.BeginTransaction();

        Insert(table, transaction, rows);
        transaction.Commit();
    }

    private SqliteCommand Bind(string sql, (string Name, object? Value)[] parameters)
    {
        SqliteCommand command = _connection.CreateCommand();

        command.CommandText = sql;

        foreach ((string name, object? value) in parameters.Where(
            parameter => sql.Contains(parameter.Name, StringComparison.Ordinal)
        ))
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static ReportTable ReadTable(string name, SqliteDataReader reader)
    {
        string[] columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        List<object?[]> rows = new();

        while (reader.Read())
        {
            object?[] row = new object?[reader.FieldCount];

            for (int index = 0; index < row.Length; index++)
            {
                row[index] = reader.IsDBNull(index)
                    ? null
                    : reader.GetValue(index) is byte[] bytes
                        ? Convert.ToBase64String(bytes)
                        : reader.GetValue(index);
            }

            rows.Add(row);
        }

        return new ReportTable(name, columns, rows);
    }

    /// <summary>The tables and columns that exist in this database, as SQLite reports them, with their documented meaning.</summary>
    public IReadOnlyList<ReportTable> Schema()
    {
        List<object?[]> tables = new();
        List<object?[]> columns = new();

        foreach (SchemaTable table in AnalyticalSchema.Tables)
        {
            tables.Add([table.Name, table.Description]);

            using SqliteCommand pragma = _connection.CreateCommand();

            pragma.CommandText = $"PRAGMA table_info({table.Name})";

            using SqliteDataReader reader = pragma.ExecuteReader();

            while (reader.Read())
            {
                string name = reader.GetString(1);
                string type = reader.GetString(2);
                string description = table.Columns.FirstOrDefault(column => column.Name == name)?.Description ?? "(undocumented)";

                columns.Add([table.Name, name, type.Length == 0 ? "ANY" : type, description]);
            }
        }

        return
        [
            new ReportTable("tables", ["table", "description"], tables),
            new ReportTable("columns", ["table", "column", "type", "description"], columns)
        ];
    }

    private void Populate(TraceSnapshot snapshot)
    {
        using SqliteTransaction transaction = _connection.BeginTransaction();
        List<object?[]> events = new();
        List<object?[]> commands = new();
        List<object?[]> operations = new();
        List<object?[]> captures = new();
        List<object?[]> codexUsage = new();
        List<object?[]> codexContext = new();
        List<object?[]> effectiveDecisions = new();

        Dictionary<string, List<(string Session, string Actor, TraceEvent Event)>> codexObservations = new(
            StringComparer.Ordinal
        );

        List<object?[]> claudeUsage = new();

        foreach (SessionAnalysis session in snapshot.Sessions)
        {
            foreach (AnalysisEvent item in session.Events)
            {
                TraceEvent recorded = item.Event;

                events.Add(
                    [
                        item.EventId,
                        item.SessionSequence,
                        session.Session,
                        recorded.Actor,
                        item.Source,
                        recorded.Source,
                        CommandDisplay.Utc(recorded.TimestampUtc),
                        recorded.Type,
                        recorded.CommandText,
                        recorded.CommandFingerprint,
                        Flag(recorded.Sensitive),
                        recorded.Label,
                        recorded.Kind,
                        recorded.Name,
                        recorded.ExitCode,
                        recorded.Status,
                        recorded.Note,
                        recorded.InvocationId,
                        recorded.SchemaVersion,
                        recorded.UsageIdentity,
                        recorded.UsageRevision,
                        recorded.ProviderVersion,
                        recorded.AgentTraceVersion,
                        recorded.CaptureStatus,
                        recorded.CaptureReason,
                        recorded.UsageModel,
                        recorded.UsageJson,
                        recorded.UsageTimestampUtc is null ? null : CommandDisplay.Utc(recorded.UsageTimestampUtc.Value),
                        recorded.NativeThreadId,
                        recorded.NativeSessionId,
                        recorded.NativeTurnId,
                        recorded.NativeRootTurnId,
                        recorded.NativeResponseId,
                        recorded.NativeOriginSessionId,
                        recorded.CaptureIdentity,
                        recorded.CwdOutsideSessionRoot is null ? null : Flag(recorded.CwdOutsideSessionRoot.Value)
                    ]
                );

                if (recorded.Type is "token-usage" or "token-capture")
                {
                    captures.Add(
                        [
                            item.EventId,
                            session.Session,
                            recorded.Actor,
                            item.Source,
                            CommandDisplay.Utc(recorded.TimestampUtc),
                            recorded.UsageTimestampUtc is null
                                ? null
                                : CommandDisplay.Utc(recorded.UsageTimestampUtc.Value),
                            recorded.ProviderVersion,
                            recorded.AgentTraceVersion,
                            recorded.CaptureStatus ?? "partial",
                            recorded.CaptureReason,
                            recorded.UsageIdentity,
                            recorded.UsageRevision,
                            recorded.CaptureIdentity,
                            recorded.NativeThreadId,
                            recorded.NativeTurnId
                        ]
                    );
                }

                if (recorded.Type == "token-usage"
                    && recorded.Source == "codex"
                    && recorded.UsageIdentity is not null
                    && recorded.UsageIdentity.StartsWith("codex:response:", StringComparison.Ordinal)
                    && recorded.NativeThreadId is not null
                    && (recorded.Actor == session.Session
                        ? session.Session == "codex:" + recorded.NativeThreadId
                        : recorded.Actor == session.Session + ":" + recorded.NativeThreadId)
                    )
                {
                    if (!codexObservations.TryGetValue(recorded.UsageIdentity!, out var responseRows))
                    {
                        codexObservations[recorded.UsageIdentity!] = responseRows = [];
                    }

                    responseRows.Add((session.Session, recorded.Actor ?? session.Session, recorded));
                }

                if (recorded.Type == "token-context" && recorded.Source == "codex")
                {
                    using JsonDocument doc = JsonDocument.Parse(recorded.UsageJson ?? "{}");
                    JsonElement root = doc.RootElement;

                    long? capacity = root.TryGetProperty("model_context_window", out JsonElement value)
                        && value.ValueKind == JsonValueKind.Number
                        && value.TryGetInt64(out long n)
                        && n >= 0
                        ? n
                        : null;

                    if (capacity is not null)
                    {
                        codexContext.Add(
                            [
                                item.EventId,
                                session.Session,
                                recorded.Actor,
                                recorded.NativeThreadId,
                                capacity,
                                recorded.UsageTimestampUtc is null
                                    ? null
                                    : CommandDisplay.Utc(recorded.UsageTimestampUtc.Value),
                                CommandDisplay.Utc(recorded.TimestampUtc)
                            ]
                        );
                    }
                }
            }

            foreach (AnalysisSpan span in session.Spans.OrderBy(span => span.StartEventId ?? span.EndEventId ?? 0))
            {
                object?[] common =
                [
                    span.Session,
                    span.Actor,
                    span.Source,
                    span.PairingStatus,
                    span.StartEventId,
                    span.EndEventId,
                    Optional(span.StartUtc),
                    Optional(span.EndUtc),
                    span.HasDuration ? span.DurationMs : null,
                    Flag(span.Ambiguous),
                    Flag(span.ClockInvalid),
                    span.RecordedStatus,
                    span.EffectiveStatus,
                    span.ExitCode,
                    Flag(span.IsFailure)
                ];

                if (span.IsCommand)
                {
                    commands.Add(
                        [
                            span.SpanId,
                            .. common,
                            span.CommandText,
                            span.Fingerprint,
                            Flag(span.Sensitive),
                            span.Label,
                            span.InvocationId
                        ]
                    );
                }
                else
                {
                    operations.Add([span.SpanId, .. common, span.Kind, span.Name, span.Label, span.InvocationId]);
                }
            }
        }

        foreach (var group in codexObservations)
        {
            var rows = group.Value.OrderBy(x => x.Event.UsageTimestampUtc ?? x.Event.TimestampUtc)
                .ThenBy(
                    x => x.Event.UsageRevision
                ).ToArray();

            TraceEvent first = rows[0].Event;
            var complete = rows.Where(x => x.Event.CaptureStatus == "complete").ToArray();
            var sourceRows = complete.Length > 0 ? complete : rows;

            object? Metric(string name)
            {
                var values = sourceRows.Select(
                    x =>
                    {
                        using JsonDocument json = JsonDocument.Parse(x.Event.UsageJson ?? "{}");

                        return json.RootElement.TryGetProperty(name, out JsonElement value)
                            && value.ValueKind == JsonValueKind.Number
                            && value.TryGetInt64(out long n)
                            ? (long?)n
                            : null;
                    }
                ).Where(
                    x => x.HasValue
                ).Select(
                    x => x!.Value
                ).Distinct().ToArray();

                return values.Length == 1 ? values[0] : null;
            }

            bool conflict = new[] {
                "input_tokens",
                "cached_input_tokens",
                "cache_write_input_tokens",
                "output_tokens",
                "reasoning_output_tokens",
                "total_tokens"
            }
                .Any(
                    name => sourceRows.Select(
                        x =>
                        {
                            using JsonDocument json = JsonDocument.Parse(x.Event.UsageJson ?? "{}");

                            return json.RootElement.TryGetProperty(name, out JsonElement v)
                                && v.ValueKind == JsonValueKind.Number
                                && v.TryGetInt64(out long n)
                                ? (long?)n
                                : null;
                        }
                    )
                        .Where(
                            x => x.HasValue
                        ).Select(
                            x => x!.Value
                        ).Distinct().Count() > 1
                );

            var models = sourceRows.Select(x => x.Event.UsageModel).Where(x => x is not null).Distinct(
                StringComparer.Ordinal
            ).ToArray();

            codexUsage.Add(
                [
                    group.Key,
                    first.NativeThreadId,
                    first.NativeSessionId,
                    first.NativeTurnId,
                    first.NativeRootTurnId,
                    first.NativeResponseId,
                    rows[0].Session,
                    rows[0].Actor,
                    models.Length == 1 ? models[0] : null,
                    first.UsageTimestampUtc is null ? null : CommandDisplay.Utc(first.UsageTimestampUtc.Value),
                    CommandDisplay.Utc(first.TimestampUtc),
                    Metric("input_tokens"),
                    Metric("cached_input_tokens"),
                    Metric("cache_write_input_tokens"),
                    Metric("output_tokens"),
                    Metric("reasoning_output_tokens"),
                    Metric("total_tokens"),
                    first.ProviderVersion,
                    first.AgentTraceVersion,
                    conflict
                        ? "partial"
                        : complete.Length > 0
                            ? "complete"
                            : "partial",
                    conflict ? "conflicting-response-revisions" : null
                ]
            );

            effectiveDecisions.Add(
                [
                    "codex",
                    group.Key,
                    rows[0].Session,
                    rows[0].Actor,
                    first.UsageTimestampUtc is null ? null : CommandDisplay.Utc(first.UsageTimestampUtc.Value),
                    CommandDisplay.Utc(first.TimestampUtc),
                    first.ProviderVersion,
                    first.AgentTraceVersion,
                    conflict
                        ? "partial"
                        : complete.Length > 0
                            ? "complete"
                            : "partial",
                    conflict ? "conflicting-response-revisions" : null
                ]
            );
        }

        var claudeEvents = snapshot.Sessions.SelectMany(s => s.Events.Select(e => (s.Session, Item: e)))
            .Where(
                x => x.Item.Event.Type == "token-usage"
                    && x.Item.Event.Source == "claude"
                    && x.Item.Event.UsageIdentity is not null
            )
            .GroupBy(
                x => x.Item.Event.UsageIdentity!,
                StringComparer.Ordinal
            );

        foreach (var group in claudeEvents)
        {
            // Provider source time identifies the first native occurrence independently of
            // session-key/row ordering and callback arrival. Revisions are stream-local.
            var originId = group.Select(x => x.Item.Event.NativeOriginSessionId)
                .FirstOrDefault(
                    value => !string.IsNullOrWhiteSpace(value)
                );

            var observedStreams = group.Select(x => (x.Session, x.Item.Event.Actor)).Distinct().Count();
            string diagnosticCaptureTime = CommandDisplay.Utc(group.Min(x => x.Item.Event.TimestampUtc));

            if (originId is null && observedStreams > 1)
            {
                effectiveDecisions.Add(
                    [
                        "claude",
                        group.Key,
                        null,
                        null,
                        null,
                        diagnosticCaptureTime,
                        null,
                        null,
                        "partial",
                        "ambiguous-native-origin"
                    ]
                );

                continue;
            }

            var originAgentId = group.Select(x => x.Item.Event.NativeOriginAgentId)
                .FirstOrDefault(
                    value => !string.IsNullOrWhiteSpace(value)
                );

            IEnumerable<(string Session, AnalysisEvent Item)> ownerCandidates = group;

            if (originId is not null)
            {
                string nativeSession = group.First().Item.Event.Source == "claude" ? "claude:" + originId : originId;

                ownerCandidates = group.Where(
                    x => x.Session == nativeSession
                        && (originAgentId is null
                            ? x.Item.Event.Actor == nativeSession
                            : x.Item.Event.Actor == nativeSession + ":" + originAgentId)
                );
            }

            if (!ownerCandidates.Any())
            {
                // Native origin was present but cannot be mapped to an AgentTrace session.
                effectiveDecisions.Add(
                    [
                        "claude",
                        group.Key,
                        null,
                        null,
                        null,
                        diagnosticCaptureTime,
                        null,
                        null,
                        "partial",
                        "native-origin-unmapped"
                    ]
                );

                continue;
            }

            var sourceOrdered = ownerCandidates.OrderBy(
                x => x.Item.Event.UsageTimestampUtc ?? x.Item.Event.TimestampUtc
            )
                .ThenBy(
                    x => x.Item.Event.TimestampUtc
                ).ToArray();

            var firstObservation = sourceOrdered[0];

            var ordered = group.Where(
                x => x.Session == firstObservation.Session
                    && x.Item.Event.Actor == firstObservation.Item.Event.Actor
            )
                .OrderBy(
                    x => x.Item.Event.UsageTimestampUtc ?? x.Item.Event.TimestampUtc
                )
                .ThenBy(
                    x => x.Item.Event.UsageRevision
                )
                .ThenBy(
                    x => x.Item.Event.TimestampUtc
                )
                .ToArray();

            TraceEvent first = ordered[0].Item.Event, latest = ordered[^1].Item.Event;

            if (ordered.Any(x => x.Item.Event.CaptureReason == "subagent-prefix-lineage-unknown"))
            {
                effectiveDecisions.Add(
                    [
                        "claude",
                        group.Key,
                        null,
                        null,
                        null,
                        diagnosticCaptureTime,
                        null,
                        null,
                        "partial",
                        "subagent-prefix-lineage-unknown"
                    ]
                );

                continue;
            }

            Dictionary<string, long?> metrics = new();
            string? serviceTier = null;

            foreach (var revision in ordered)
            {
                using JsonDocument doc = JsonDocument.Parse(revision.Item.Event.UsageJson ?? "{}");
                JsonElement root = doc.RootElement;

                foreach (string name in new[] {
                    "input_tokens",
                    "output_tokens",
                    "cache_creation_input_tokens",
                    "cache_read_input_tokens",
                    "ephemeral_5m_input_tokens",
                    "ephemeral_1h_input_tokens"
                })
                {
                    if (root.TryGetProperty(name, out JsonElement value)
                        && value.ValueKind == JsonValueKind.Number
                        && value.TryGetInt64(out long n)
                        && n >= 0)
                    {
                        metrics[name] = n;
                    }
                }

                if (root.TryGetProperty("service_tier", out JsonElement tier) && tier.ValueKind == JsonValueKind.String)
                {
                    serviceTier = tier.GetString();
                }
            }

            object? N(string name) => metrics.GetValueOrDefault(name);

            claudeUsage.Add(
                [
                    group.Key,
                    ordered[0].Session,
                    first.Actor,
                    latest.UsageModel,
                    first.UsageTimestampUtc is null ? null : CommandDisplay.Utc(first.UsageTimestampUtc.Value),
                    CommandDisplay.Utc(first.TimestampUtc),
                    N("input_tokens"),
                    N("output_tokens"),
                    N("cache_creation_input_tokens"),
                    N("cache_read_input_tokens"),
                    N("ephemeral_5m_input_tokens"),
                    N("ephemeral_1h_input_tokens"),
                    serviceTier,
                    latest.ProviderVersion,
                    latest.AgentTraceVersion,
                    latest.CaptureStatus ?? "partial",
                    latest.CaptureReason
                ]
            );

            effectiveDecisions.Add(
                [
                    "claude",
                    group.Key,
                    ordered[0].Session,
                    first.Actor,
                    first.UsageTimestampUtc is null ? null : CommandDisplay.Utc(first.UsageTimestampUtc.Value),
                    CommandDisplay.Utc(first.TimestampUtc),
                    latest.ProviderVersion,
                    latest.AgentTraceVersion,
                    latest.CaptureStatus ?? "partial",
                    latest.CaptureReason
                ]
            );
        }

        Insert("events", transaction, events);
        Insert("commands", transaction, commands);
        Insert("operations", transaction, operations);
        Insert("claude_usage", transaction, claudeUsage);
        Insert("codex_usage", transaction, codexUsage);
        Insert("codex_context", transaction, codexContext);
        Insert("token_captures", transaction, captures);
        Insert("effective_token_decisions", transaction, effectiveDecisions);

        // Interval facts are the only C# computed here: every record is relevant and inside the unbounded window. SQL then derives
        // the counts and the schema tables from the base rows and these facts, so the full-store tables use the same engine.
        List<object?[]> factSessions = new();
        List<object?[]> factActors = new();
        List<object?[]> factGaps = new();

        foreach (SessionAnalysis session in snapshot.Sessions)
        {
            SessionFacts facts = SessionIntervals.Compute(
                session,
                session.Events,
                session.Spans,
                session.Events.Select(item => item.EventId).ToHashSet(),
                session.Spans.Select(span => span.SpanId).ToHashSet(),
                null,
                null
            );

            factSessions.Add(
                [
                    facts.Session,
                    Optional(facts.WindowStart),
                    Optional(facts.WindowEnd),
                    facts.WindowMs,
                    facts.CommandCoverageMs,
                    facts.OperationCoverageMs,
                    facts.CombinedCoverageMs,
                    facts.PausedMs,
                    facts.GapMs,
                    Flag(facts.AmbiguousPauses)
                ]
            );

            foreach (ActorFacts actor in facts.Actors)
            {
                factActors.Add(
                    [facts.Session, actor.Actor, actor.CommandCoverageMs, actor.OperationCoverageMs, actor.PausedMs]
                );
            }

            foreach ((DateTimeOffset start, DateTimeOffset end) in facts.Gaps)
            {
                factGaps.Add(
                    [facts.Session, CommandDisplay.Utc(start), CommandDisplay.Utc(end), (end - start).TotalMilliseconds]
                );
            }
        }

        Insert("fact_session", transaction, factSessions);
        Insert("fact_actor", transaction, factActors);
        Insert("fact_gap", transaction, factGaps);
        ExecuteIn(transaction, PopulateSessions);
        ExecuteIn(transaction, PopulateActors);
        ExecuteIn(transaction, PopulateGaps);
        transaction.Commit();
    }

    private void ExecuteIn(SqliteTransaction transaction, string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();

        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private const string PopulateSessions = """
        INSERT INTO sessions (session, actor_count, event_count, sources, command_pairs, operation_pairs, failures, anomalies,
                              first_utc, last_utc, observed_ms, command_coverage_ms, operation_coverage_ms, combined_coverage_ms, gap_ms, paused_ms)
        SELECT f.session,
               (SELECT COUNT(*) FROM (SELECT actor FROM events WHERE session = f.session UNION SELECT actor FROM activity WHERE session = f.session)),
               (SELECT COUNT(*) FROM events WHERE session = f.session),
               (SELECT COALESCE(group_concat(part, ';'), 'none') FROM (SELECT source || '=' || COUNT(*) AS part FROM events WHERE session = f.session GROUP BY source ORDER BY source)),
               (SELECT COUNT(*) FROM commands WHERE session = f.session AND pairing_status = 'matched'),
               (SELECT COUNT(*) FROM operations WHERE session = f.session AND pairing_status = 'matched'),
               (SELECT COUNT(*) FROM activity WHERE session = f.session AND is_failure = 1),
               (SELECT COUNT(*) FROM activity WHERE session = f.session AND anomaly <> 'none'),
               (SELECT MIN(timestamp_utc) FROM events WHERE session = f.session),
               (SELECT MAX(timestamp_utc) FROM events WHERE session = f.session),
               f.window_ms, f.command_coverage_ms, f.operation_coverage_ms, f.combined_coverage_ms, f.gap_ms, f.paused_ms
        FROM fact_session f
        """;

    private const string PopulateActors = """
        INSERT INTO actors (session, actor, event_count, command_pairs, operation_pairs, failures, anomalies,
                            command_coverage_ms, operation_coverage_ms, paused_ms)
        SELECT k.session, k.actor,
               (SELECT COUNT(*) FROM events e WHERE e.session = k.session AND e.actor IS k.actor),
               (SELECT COUNT(*) FROM commands c WHERE c.session = k.session AND c.actor IS k.actor AND c.pairing_status = 'matched'),
               (SELECT COUNT(*) FROM operations o WHERE o.session = k.session AND o.actor IS k.actor AND o.pairing_status = 'matched'),
               (SELECT COUNT(*) FROM activity a WHERE a.session = k.session AND a.actor IS k.actor AND a.is_failure = 1),
               (SELECT COUNT(*) FROM activity a WHERE a.session = k.session AND a.actor IS k.actor AND a.anomaly <> 'none'),
               f.command_coverage_ms, f.operation_coverage_ms, f.paused_ms
        FROM (SELECT session, actor FROM events UNION SELECT session, actor FROM activity) k
        JOIN fact_actor f ON f.session = k.session AND f.actor IS k.actor
        """;

    private const string PopulateGaps = """
        INSERT INTO gaps (session, start_utc, end_utc, duration_ms)
        SELECT session, start_utc, end_utc, duration_ms FROM fact_gap
        """;

    private void Insert(
        string table,
        SqliteTransaction transaction,
        IReadOnlyList<object?[]> rows
    )
    {
        if (rows.Count == 0)
        {
            return;
        }

        int width = rows[0].Length;
        using SqliteCommand command = _connection.CreateCommand();

        command.Transaction = transaction;

        string[] parameters = new string[width];

        for (int index = 0; index < width; index++)
        {
            parameters[index] = "$p" + index;
            command.Parameters.Add(new SqliteParameter { ParameterName = parameters[index] });
        }

        command.CommandText = $"INSERT INTO {table} VALUES ({string.Join(", ", parameters)})";

        foreach (object?[] row in rows)
        {
            for (int index = 0; index < width; index++)
            {
                command.Parameters[index].Value = row[index] ?? DBNull.Value;
            }

            command.ExecuteNonQuery();
        }
    }

    private static int Flag(bool value) => value ? 1 : 0;

    private static object? Optional(DateTimeOffset? value) => value is { } instant ? CommandDisplay.Utc(instant) : null;

    public void Dispose() => _connection.Dispose();
}

/// <summary>
/// The SQLite provider used by every analytical and persistent SQLite path. Initialized centrally so that a fresh JSONL-only
/// process can execute analytical SQL without opening a persistent SQLite database.
/// </summary>
internal static class AnalyticalSqlite
{
    private static readonly object Gate = new();
    private static bool _initialized;

    public static void EnsureProvider()
    {
        lock (Gate)
        {
            if (!_initialized)
            {
                SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
                _initialized = true;
            }
        }
    }
}
