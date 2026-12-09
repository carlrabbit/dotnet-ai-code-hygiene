namespace DotNetAiWorkbench.AgentTrace;

/// <summary>
/// Builds every report from the same per-session views. Command and operation aggregation groups executions by exact
/// identity (command fingerprint; operation source, kind and name) across sessions and actors, and rankings are deterministic.
/// </summary>
internal static class TraceReports
{
    private const int DefaultSummaryTop = 10;

    public static ReportDocument Build(string report, TraceSnapshot snapshot, ReportSelection selection, string store)
    {
        IReadOnlyList<SessionView> views = TraceViews.Choose(snapshot, selection).Select(session => TraceViews.Build(session, selection)).ToArray();
        var header = new List<string>
        {
            $"Store: {store}.",
            $"Sessions selected: {views.Count} ({selection.ScopeDescription}).",
            $"Time window: {selection.WindowDescription}.",
            $"Filters: {selection.FilterDescription}."
        };
        IReadOnlyList<ReportTable> tables = report switch
        {
            "summary" => SummaryTables(selection, views),
            "commands" => new[] { CommandRanking("commands", views, byFrequency: false, selection.Top) },
            "operations" => new[] { OperationRanking("operations", views, selection.Top) },
            "timeline" => new[] { Timeline(views, selection) },
            "failures" => new[] { Anomalies("failures", views, includeFailures: true) },
            "sessions" => new[] { Sessions(views) },
            "gaps" => new[] { Gaps(views) },
            "raw" => new[] { Raw(views) },
            _ => throw new TraceException($"Unknown report '{report}'.")
        };
        return new ReportDocument($"AgentTrace {report} report", header, tables, Notes(selection, views, store));
    }

    /// <summary>Compact by default: one row per session, actors, and the top commands by duration and by frequency.</summary>
    private static ReportTable[] SummaryTables(ReportSelection selection, IReadOnlyList<SessionView> views)
    {
        int top = selection.Top ?? DefaultSummaryTop;
        var tables = new List<ReportTable>
        {
            Sessions(views),
            Actors(views),
            CommandRanking("top_commands_by_duration", views, byFrequency: false, top),
            CommandRanking("top_commands_by_frequency", views, byFrequency: true, top)
        };
        if (selection.Detailed)
        {
            tables.Add(Timeline(views, selection));
            tables.Add(RepeatedIdentities(views));
            tables.Add(Anomalies("anomalies", views, includeFailures: false));
            tables.Add(Gaps(views));
        }

        return tables.ToArray();
    }

    private static readonly string[] SessionColumns =
    [
        "session", "latest_utc", "events", "actors", "sources", "command_pairs", "operation_pairs", "failures", "anomalies",
        "observed_start_utc", "observed_end_utc", "observed_ms", "command_coverage_ms", "operation_coverage_ms",
        "combined_coverage_ms", "gap_ms", "paused_ms"
    ];

    private static ReportTable Sessions(IReadOnlyList<SessionView> views)
        => new("sessions", SessionColumns, views.Select(view => new object?[]
        {
            view.Session.Session,
            CommandDisplay.Utc(view.Session.LastUtc),
            view.Events.Count,
            ActorList(view),
            SourceList(view),
            view.CommandPairs,
            view.OperationPairs,
            view.Failures,
            view.Anomalies,
            Optional(view.WindowStart),
            Optional(view.WindowEnd),
            view.WindowMs,
            view.CommandCoverageMs,
            view.OperationCoverageMs,
            view.CombinedCoverageMs,
            view.GapMs,
            view.PausedMs
        }).ToArray());

    private static ReportTable Actors(IReadOnlyList<SessionView> views)
        => new("actors", ["session", "actor", "events", "command_pairs", "operation_pairs", "failures", "anomalies", "command_coverage_ms", "operation_coverage_ms", "paused_ms"],
            views.SelectMany(view => view.Actors.Select(actor => new object?[]
            {
                view.Session.Session,
                actor.Actor ?? "(unspecified)",
                actor.Events,
                actor.CommandPairs,
                actor.OperationPairs,
                actor.Failures,
                actor.Anomalies,
                actor.CommandCoverageMs,
                actor.OperationCoverageMs,
                actor.PausedMs
            })).ToArray());

    private static ReportTable Gaps(IReadOnlyList<SessionView> views)
    {
        var rows = views.SelectMany(view => view.Gaps.Select(gap => (View: view, Gap: gap)))
            .OrderByDescending(entry => entry.Gap.End - entry.Gap.Start)
            .ThenBy(entry => entry.View.Session.Session, StringComparer.Ordinal)
            .ThenBy(entry => entry.Gap.Start)
            .Select(entry => new object?[]
            {
                entry.View.Session.Session,
                CommandDisplay.Utc(entry.Gap.Start),
                CommandDisplay.Utc(entry.Gap.End),
                (entry.Gap.End - entry.Gap.Start).TotalMilliseconds
            })
            .ToArray();
        return new ReportTable("gaps", ["session", "start_utc", "end_utc", "duration_ms"], rows);
    }

    private static ReportTable CommandRanking(string name, IReadOnlyList<SessionView> views, bool byFrequency, int? top)
    {
        IEnumerable<GroupStats> groups = views.SelectMany(view => view.Listed)
            .Where(span => span.IsCommand && span.Matched)
            .GroupBy(span => span.Fingerprint ?? string.Empty, StringComparer.Ordinal)
            .Select(group => Summarize(group.Key, group.ToArray()));
        IOrderedEnumerable<GroupStats> ordered = byFrequency
            ? groups.OrderByDescending(group => group.Executions).ThenByDescending(group => group.SumMs ?? -1).ThenBy(group => group.Key, StringComparer.Ordinal)
            : groups.OrderByDescending(group => group.SumMs ?? -1).ThenByDescending(group => group.Executions).ThenBy(group => group.Key, StringComparer.Ordinal);
        IEnumerable<GroupStats> selected = top is { } limit ? ordered.Take(limit) : ordered;
        var rows = selected.Select((group, index) => new object?[]
        {
            index + 1,
            group.Identity,
            group.Key,
            group.Executions,
            group.Known,
            group.SumMs,
            group.AvgMs,
            group.MaxMs,
            group.Failures,
            group.Ambiguous,
            group.ClockInvalid,
            group.Sessions,
            group.Actors,
            group.Sources
        }).ToArray();
        return new ReportTable(name, ["rank", "identity", "command_fingerprint", "executions", "known_executions", "sum_ms", "avg_ms", "max_ms", "failures", "ambiguous", "clock_invalid", "sessions", "actors", "sources"], rows);
    }

    private static GroupStats Summarize(string fingerprint, IReadOnlyList<AnalysisSpan> group)
    {
        double[] known = group.Where(span => span.HasDuration).Select(span => span.DurationMs!.Value).ToArray();
        string? captured = group.Select(span => span.CommandText).FirstOrDefault(text => text is not null);
        return new GroupStats(
            fingerprint,
            captured ?? CommandDisplay.FingerprintLabel(fingerprint, group.Any(span => span.Sensitive)),
            group.Count,
            known.Length,
            known.Length == 0 ? null : known.Sum(),
            known.Length == 0 ? null : known.Average(),
            known.Length == 0 ? null : known.Max(),
            group.Count(span => span.IsFailure),
            group.Count(span => span.Ambiguous),
            group.Count(span => span.ClockInvalid),
            group.Select(span => span.Session).Distinct(StringComparer.Ordinal).Count(),
            group.Select(span => span.Actor ?? "(unspecified)").Distinct(StringComparer.Ordinal).Count(),
            string.Join(';', group.Select(span => span.Source).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)));
    }

    private sealed record GroupStats(string Key, string Identity, int Executions, int Known, double? SumMs, double? AvgMs, double? MaxMs, int Failures, int Ambiguous, int ClockInvalid, int Sessions, int Actors, string Sources);

    private static ReportTable OperationRanking(string name, IReadOnlyList<SessionView> views, int? top)
    {
        var groups = views.SelectMany(view => view.Listed)
            .Where(span => !span.IsCommand && span.Matched)
            .GroupBy(span => (span.Source, Kind: span.Kind ?? string.Empty, Operation: span.Name ?? string.Empty))
            .Select(group => (group.Key, Stats: group.ToArray()))
            .Select(entry => (entry.Key.Source, entry.Key.Kind, entry.Key.Operation, Aggregate: Summarize(entry.Key.Kind + ":" + entry.Key.Operation, entry.Stats)))
            .OrderByDescending(entry => entry.Aggregate.SumMs ?? -1)
            .ThenByDescending(entry => entry.Aggregate.Executions)
            .ThenBy(entry => entry.Source, StringComparer.Ordinal)
            .ThenBy(entry => entry.Kind, StringComparer.Ordinal)
            .ThenBy(entry => entry.Operation, StringComparer.Ordinal);
        IEnumerable<(string Source, string Kind, string Operation, GroupStats Aggregate)> selected = top is { } limit ? groups.Take(limit) : groups;
        var rows = selected.Select((entry, index) => new object?[]
        {
            index + 1,
            entry.Source,
            entry.Kind,
            entry.Operation,
            entry.Aggregate.Executions,
            entry.Aggregate.Known,
            entry.Aggregate.SumMs,
            entry.Aggregate.AvgMs,
            entry.Aggregate.MaxMs,
            entry.Aggregate.Failures,
            entry.Aggregate.Ambiguous,
            entry.Aggregate.ClockInvalid,
            entry.Aggregate.Sessions,
            entry.Aggregate.Actors
        }).ToArray();
        return new ReportTable(name, ["rank", "source", "kind", "name", "executions", "known_executions", "sum_ms", "avg_ms", "max_ms", "failures", "ambiguous", "clock_invalid", "sessions", "actors"], rows);
    }

    private static ReportTable RepeatedIdentities(IReadOnlyList<SessionView> views)
    {
        var rows = views.SelectMany(view => view.Listed.Where(span => span.IsCommand && span.Matched).Select(span => (view.Session.Session, span)))
            .GroupBy(entry => (entry.Session, Actor: entry.span.Actor ?? "(unspecified)", Label: entry.span.Label ?? string.Empty, Fingerprint: entry.span.Fingerprint ?? string.Empty), entry => entry.span)
            .Where(group => group.Count() > 1)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key.Session, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Fingerprint, StringComparer.Ordinal)
            .Select(group => new object?[]
            {
                group.Key.Session,
                group.Key.Actor,
                group.Key.Label.Length == 0 ? null : group.Key.Label,
                group.First().Identity,
                group.Count(),
                group.Where(span => span.HasDuration).Sum(span => span.DurationMs ?? 0)
            })
            .ToArray();
        return new ReportTable("repeated_identities", ["session", "actor", "label", "identity", "executions", "known_ms"], rows);
    }

    private static readonly string[] TimelineColumns = ["at_utc", "entry", "family", "session", "actor", "source", "identity", "end_utc", "duration_ms", "status", "exit_code", "label", "anomaly", "note"];

    private static ReportTable Timeline(IReadOnlyList<SessionView> views, ReportSelection selection)
    {
        // Lifecycle and mark annotations are listed only when no execution-specific predicate narrows the selection.
        bool annotations = !selection.HasFamilyFilter && selection.Status is null && selection.MinDurationMs is null;
        var entries = new List<(DateTimeOffset At, string Session, long Id, object?[] Row)>();
        foreach (SessionView view in views)
        {
            string session = view.Session.Session;
            foreach (AnalysisSpan span in view.Listed)
            {
                entries.Add((span.AnchorUtc, session, span.StartEventId ?? span.EndEventId ?? 0, new object?[]
                {
                    CommandDisplay.Utc(span.AnchorUtc),
                    span.PairingStatus,
                    span.IsCommand ? "command" : "operation",
                    session,
                    span.Actor ?? "(unspecified)",
                    span.Source,
                    span.Identity,
                    Optional(span.EndUtc),
                    span.HasDuration ? span.DurationMs : null,
                    span.EffectiveStatus,
                    span.ExitCode,
                    span.Label,
                    span.Anomaly,
                    null
                }));
            }

            if (annotations)
            {
                foreach (AnalysisEvent item in view.Events.Where(candidate => !candidate.IsSpanEvent))
                {
                    TraceEvent recorded = item.Event;
                    entries.Add((recorded.TimestampUtc, session, item.EventId, new object?[]
                    {
                        CommandDisplay.Utc(recorded.TimestampUtc),
                        "annotation",
                        recorded.Type == "mark" ? "mark" : "lifecycle",
                        session,
                        recorded.Actor ?? "(unspecified)",
                        item.Source,
                        recorded.Type,
                        null,
                        null,
                        null,
                        null,
                        recorded.Label,
                        "none",
                        recorded.Note
                    }));
                }
            }
        }

        var rows = entries.OrderBy(entry => entry.At).ThenBy(entry => entry.Session, StringComparer.Ordinal).ThenBy(entry => entry.Id).Select(entry => entry.Row).ToArray();
        return new ReportTable("timeline", TimelineColumns, rows);
    }

    private static readonly string[] AnomalyColumns = ["at_utc", "category", "family", "session", "actor", "source", "identity", "pairing_status", "status", "exit_code", "duration_ms", "anomaly", "start_event_id", "end_event_id"];

    /// <summary>
    /// Actual failures (recorded failed, interrupted or incomplete, or a nonzero exit code) and pairing anomalies (unmatched,
    /// ambiguous or clock-invalid). The category column keeps them apart; a row can be both.
    /// </summary>
    private static ReportTable Anomalies(string name, IReadOnlyList<SessionView> views, bool includeFailures)
    {
        var entries = views.SelectMany(view => view.Listed
                .Where(span => span.Anomaly != "none" || (includeFailures && span.IsFailure))
                .Select(span => (At: span.AnchorUtc, Session: view.Session.Session, Span: span)))
            .OrderBy(entry => entry.At)
            .ThenBy(entry => entry.Session, StringComparer.Ordinal)
            .ThenBy(entry => entry.Span.StartEventId ?? entry.Span.EndEventId ?? 0)
            .Select(entry => new object?[]
            {
                CommandDisplay.Utc(entry.At),
                entry.Span.IsFailure && entry.Span.Anomaly != "none" ? "failure+anomaly" : entry.Span.IsFailure ? "failure" : "anomaly",
                entry.Span.IsCommand ? "command" : "operation",
                entry.Session,
                entry.Span.Actor ?? "(unspecified)",
                entry.Span.Source,
                entry.Span.Identity,
                entry.Span.PairingStatus,
                entry.Span.EffectiveStatus,
                entry.Span.ExitCode,
                entry.Span.HasDuration ? entry.Span.DurationMs : null,
                entry.Span.Anomaly,
                entry.Span.StartEventId,
                entry.Span.EndEventId
            })
            .ToArray();
        return new ReportTable(name, AnomalyColumns, entries);
    }

    private static readonly string[] RawColumns =
    [
        "event_id", "session", "session_sequence", "actor", "source", "timestamp_utc", "type", "command_text", "command_fingerprint",
        "sensitive", "label", "kind", "name", "exit_code", "status", "note", "invocation_id"
    ];

    private static ReportTable Raw(IReadOnlyList<SessionView> views)
    {
        var rows = views.SelectMany(view => view.ListedEvents.Select(item => (Session: view.Session.Session, Item: item)))
            .OrderBy(entry => entry.Item.Event.TimestampUtc)
            .ThenBy(entry => entry.Session, StringComparer.Ordinal)
            .ThenBy(entry => entry.Item.SessionSequence)
            .Select(entry => new object?[]
            {
                entry.Item.EventId,
                entry.Session,
                entry.Item.SessionSequence,
                entry.Item.Event.Actor,
                entry.Item.Source,
                CommandDisplay.Utc(entry.Item.Event.TimestampUtc),
                entry.Item.Event.Type,
                entry.Item.Event.CommandText,
                entry.Item.Event.CommandFingerprint,
                entry.Item.Event.Sensitive,
                entry.Item.Event.Label,
                entry.Item.Event.Kind,
                entry.Item.Event.Name,
                entry.Item.Event.ExitCode,
                entry.Item.Event.Status,
                entry.Item.Event.Note,
                entry.Item.Event.InvocationId
            })
            .ToArray();
        return new ReportTable("events", RawColumns, rows);
    }

    private static IReadOnlyList<string> Notes(ReportSelection selection, IReadOnlyList<SessionView> views, string store)
    {
        var notes = new List<string>();
        if (views.Count == 0)
        {
            notes.Add(selection.Scope == SessionScopeKind.Explicit
                ? $"No recorded events for session '{selection.SessionKey}' in the configured store; an empty selection is a valid result."
                : $"No recorded events matched the selection in the configured store ({store}); an empty selection is a valid result.");
        }

        notes.Add("Observed windows and coverage are per session: bounded to the selected time window intersected with that session's observed records, and never spanning independent sessions.");
        notes.Add("Coverage is contextual: it uses session, time, actor and source selection only. --command, --kind, --status and --min-duration change listings and counts, not coverage.");
        notes.Add("Coverage is an interval union after actor-specific pauses are removed. Unattributed gaps are not model thinking time; they may include latency, human waiting, unwrapped commands, uninstrumented MCP activity or paused intervals.");
        notes.Add("Durations are UTC timestamp differences between recorded endpoints, not measured process runtimes. A matched execution keeps its full observed duration even when it extends outside the window.");
        if (views.Count > 1)
        {
            notes.Add("Coverage and gap totals across several sessions are sums of per-session figures. Sessions may overlap in time, so these are not wall-clock time.");
        }

        IEnumerable<AnalysisSpan> spans = views.SelectMany(view => view.Context);
        if (spans.Any(span => span.Ambiguous))
        {
            notes.Add("Ambiguous FIFO pairings are estimates and are flagged. Identical overlapping commands pair first in, first out; distinct --label values avoid the ambiguity.");
        }

        if (views.Any(view => view.Session.AmbiguousPauses))
        {
            notes.Add("AMBIGUOUS pause/resume FIFO interpretation: identical overlapping pauses of one actor pair first in, first out, so that actor's pause coverage is an estimate for the affected session.");
        }

        if (spans.Any(span => span.ClockInvalid))
        {
            notes.Add("Invalid-clock pairs (end before start) have no duration and are counted as anomalies, never as successes or failures.");
        }

        if (views.Any(view => view.Events.Any(item => item.Source is "claude" or "codex")))
        {
            notes.Add("Hook-observed records are observations at documented native hook callbacks, not complete process monitoring. Native exit codes are never inferred, and an observed result is neither success nor failure.");
        }

        if (views.Any(view => view.Events.Any(item => item.Source == "manual")))
        {
            notes.Add("Manual command activity and outcomes are agent-reported; the recorder does not execute or independently verify commands.");
        }

        if (spans.Any(span => span.Sensitive))
        {
            notes.Add("Sensitive commands are identified only by unkeyed SHA-256 fingerprints. These support matching; they do not protect low-entropy secrets from guessing.");
        }

        if (views.Any(view => view.Events.Any(item => item.Event.Actor is null)))
        {
            notes.Add("Actor attribution is incomplete where callers omitted --actor; independent writers may share an undifferentiated stream.");
        }

        return notes;
    }

    private static object? Optional(DateTimeOffset? instant) => instant is { } value ? CommandDisplay.Utc(value) : null;

    private static string ActorList(SessionView view)
        => view.Actors.Count == 0 ? "none" : string.Join(';', view.Actors.Select(actor => actor.Actor ?? "(unspecified)"));

    private static string SourceList(SessionView view)
        => view.Events.Count == 0 ? "none"
            : string.Join(';', view.Events.GroupBy(item => item.Source, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => $"{group.Key}={group.Count()}"));
}
