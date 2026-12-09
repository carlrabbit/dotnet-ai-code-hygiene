namespace DotNetAiWorkbench.AgentTrace;

/// <summary>Per-actor figures of one session view. Coverage is contextual; counts honor the activity predicates.</summary>
internal sealed record ActorStats(string? Actor, int Events, int CommandPairs, int OperationPairs, int Failures, int Anomalies, double CommandCoverageMs, double OperationCoverageMs, double PausedMs);

/// <summary>
/// One session under one selection. Scope (actor, source, time) decides coverage and the observed window; listing predicates
/// (command, kind, status, min-duration) decide only which rows and counts appear. Coverage is never narrowed by listing
/// predicates, so unlisted activity is not reported as idle time.
/// </summary>
internal sealed class SessionView
{
    public required SessionAnalysis Session { get; init; }

    /// <summary>Recorded events in scope by their own timestamp, actor and source.</summary>
    public required IReadOnlyList<AnalysisEvent> Events { get; init; }

    /// <summary>In-scope events that also pass the listing predicates (used by the raw report).</summary>
    public required IReadOnlyList<AnalysisEvent> ListedEvents { get; init; }

    /// <summary>Spans in scope: overlapping the window, with the selected actor and source.</summary>
    public required IReadOnlyList<AnalysisSpan> Context { get; init; }

    /// <summary>In-scope spans that also pass the listing predicates; counts and rankings use these.</summary>
    public required IReadOnlyList<AnalysisSpan> Listed { get; init; }

    /// <summary>Effective observed window: the session's (or selected records') window intersected with the time window.</summary>
    public required DateTimeOffset? WindowStart { get; init; }
    public required DateTimeOffset? WindowEnd { get; init; }
    public required double CommandCoverageMs { get; init; }
    public required double OperationCoverageMs { get; init; }
    public required double CombinedCoverageMs { get; init; }
    public required double PausedMs { get; init; }
    public required IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> Gaps { get; init; }
    public required IReadOnlyList<ActorStats> Actors { get; init; }

    public double WindowMs => WindowStart is null ? 0 : (WindowEnd!.Value - WindowStart.Value).TotalMilliseconds;
    public double GapMs => Gaps.Sum(gap => (gap.End - gap.Start).TotalMilliseconds);
    public int Failures => Listed.Count(span => span.IsFailure);
    public int Anomalies => Listed.Count(span => span.Anomaly != "none");
    public int CommandPairs => Listed.Count(span => span.IsCommand && span.Matched);
    public int OperationPairs => Listed.Count(span => !span.IsCommand && span.Matched);
}

internal static class TraceViews
{
    /// <summary>Resolves the session scope against the snapshot, ordered by most recent activity then session key.</summary>
    public static IReadOnlyList<SessionAnalysis> Choose(TraceSnapshot snapshot, ReportSelection selection)
    {
        IReadOnlyList<SessionAnalysis> ordered = snapshot.Sessions
            .OrderByDescending(session => session.LastUtc)
            .ThenBy(session => session.Session, StringComparer.Ordinal)
            .ToArray();
        return selection.Scope switch
        {
            SessionScopeKind.Explicit => ordered.Where(session => string.Equals(session.Session, selection.SessionKey, StringComparison.Ordinal)).ToArray(),
            SessionScopeKind.All => ordered,
            _ => ordered.Take(selection.LastCount).ToArray()
        };
    }

    public static SessionView Build(SessionAnalysis session, ReportSelection selection)
    {
        bool actorFilter = selection.Actor is not null, sourceFilter = selection.Source is not null;
        AnalysisEvent[] scopedEvents = session.Events
            .Where(item => InWindow(item.Event.TimestampUtc, selection)
                && (!actorFilter || item.Event.Actor == selection.Actor)
                && (!sourceFilter || item.Source == selection.Source))
            .ToArray();
        AnalysisEvent[] listedEvents = scopedEvents.Where(item => ListedEvent(item, selection)).ToArray();
        AnalysisSpan[] context = session.Spans
            .Where(span => (!actorFilter || span.Actor == selection.Actor)
                && (!sourceFilter || span.Source == selection.Source)
                && SpanInWindow(span, selection))
            .ToArray();
        AnalysisSpan[] listed = context.Where(span => ListedSpan(span, selection)).ToArray();

        (DateTimeOffset? observedStart, DateTimeOffset? observedEnd) = Observed(session, context, selection);
        DateTimeOffset? lower = null, upper = null;
        if (observedStart is { } observedLow && observedEnd is { } observedHigh)
        {
            lower = selection.Lower is { } selectedLow && selectedLow > observedLow ? selectedLow : observedLow;
            upper = selection.Upper is { } selectedHigh && selectedHigh < observedHigh ? selectedHigh : observedHigh;
            if (upper < lower)
            {
                upper = lower;
            }
        }

        // Pauses matter only for actors whose activity or events are in scope.
        var inScopeActors = new HashSet<string?>(scopedEvents.Select(item => item.Event.Actor).Concat(context.Select(span => span.Actor)), StringComparer.Ordinal);
        IReadOnlyList<Interval> pauses = session.Pauses.Where(pause => inScopeActors.Contains(pause.Actor)).ToArray();
        IReadOnlyList<Interval> commandIntervals = context.Where(span => span.IsCommand && span.HasDuration).Select(ToInterval).ToArray();
        IReadOnlyList<Interval> operationIntervals = context.Where(span => !span.IsCommand && span.HasDuration).Select(ToInterval).ToArray();
        IReadOnlyList<Interval> unpausedPauses = pauses.Select(pause => pause with { Pauses = [] }).ToArray();

        double commandCoverage = TraceIntervals.Union(TraceIntervals.WithActorPauses(commandIntervals, pauses), lower, upper);
        double operationCoverage = TraceIntervals.Union(TraceIntervals.WithActorPauses(operationIntervals, pauses), lower, upper);
        double combined = TraceIntervals.Union(TraceIntervals.WithActorPauses(commandIntervals.Concat(operationIntervals), pauses), lower, upper);
        double paused = lower is null ? 0 : TraceIntervals.Union(unpausedPauses, lower, upper);
        IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> gaps = lower is null
            ? []
            : TraceIntervals.Gaps(lower.Value, upper!.Value, commandIntervals.Concat(operationIntervals), pauses);

        IReadOnlyList<ActorStats> actors = scopedEvents.Select(item => item.Event.Actor)
            .Concat(context.Select(span => span.Actor))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(actor => actor, StringComparer.Ordinal)
            .Select(actor => new ActorStats(
                actor,
                scopedEvents.Count(item => item.Event.Actor == actor),
                listed.Count(span => span.Actor == actor && span.IsCommand && span.Matched),
                listed.Count(span => span.Actor == actor && !span.IsCommand && span.Matched),
                listed.Count(span => span.Actor == actor && span.IsFailure),
                listed.Count(span => span.Actor == actor && span.Anomaly != "none"),
                TraceIntervals.Union(TraceIntervals.WithActorPauses(commandIntervals.Where(interval => interval.Actor == actor), pauses), lower, upper),
                TraceIntervals.Union(TraceIntervals.WithActorPauses(operationIntervals.Where(interval => interval.Actor == actor), pauses), lower, upper),
                lower is null ? 0 : TraceIntervals.Union(unpausedPauses.Where(pause => pause.Actor == actor), lower, upper)))
            .ToArray();

        return new SessionView
        {
            Session = session,
            Events = scopedEvents,
            ListedEvents = listedEvents,
            Context = context,
            Listed = listed,
            WindowStart = lower,
            WindowEnd = upper,
            CommandCoverageMs = commandCoverage,
            OperationCoverageMs = operationCoverage,
            CombinedCoverageMs = combined,
            PausedMs = paused,
            Gaps = gaps,
            Actors = actors
        };
    }

    private static bool InWindow(DateTimeOffset instant, ReportSelection selection)
        => (selection.Lower is null || instant >= selection.Lower) && (selection.Upper is null || instant < selection.Upper);

    /// <summary>
    /// A matched execution with a positive duration overlaps the window when start &lt; upper and end &gt; lower. Zero-duration,
    /// invalid-clock and unmatched endpoints are selected by their start or own timestamp.
    /// </summary>
    private static bool SpanInWindow(AnalysisSpan span, ReportSelection selection)
    {
        if (!selection.HasWindow)
        {
            return true;
        }

        if (span.HasDuration && span.DurationMs > 0)
        {
            return (selection.Upper is null || span.StartUtc!.Value < selection.Upper) && (selection.Lower is null || span.EndUtc!.Value > selection.Lower);
        }

        return InWindow(span.AnchorUtc, selection);
    }

    private static bool ListedSpan(AnalysisSpan span, ReportSelection selection)
    {
        if (selection.HasFamilyFilter)
        {
            bool commandHit = selection.Command is not null && span.IsCommand && span.CommandText is { } text && text.Contains(selection.Command, StringComparison.OrdinalIgnoreCase);
            bool kindHit = selection.Kind is not null && !span.IsCommand && span.Kind == selection.Kind;
            if (!commandHit && !kindHit)
            {
                return false;
            }
        }

        if (selection.Status is not null && span.EffectiveStatus != selection.Status)
        {
            return false;
        }

        return selection.MinDurationMs is not { } minimum || (span.HasDuration && span.DurationMs >= minimum);
    }

    private static bool ListedEvent(AnalysisEvent item, ReportSelection selection)
    {
        TraceEvent recorded = item.Event;
        if (selection.HasFamilyFilter)
        {
            bool commandHit = selection.Command is not null && recorded.Type == "command-start" && recorded.CommandText is { } text && text.Contains(selection.Command, StringComparison.OrdinalIgnoreCase);
            bool kindHit = selection.Kind is not null && (recorded.Type == "operation-start" || recorded.Type == "operation-end") && recorded.Kind == selection.Kind;
            if (!commandHit && !kindHit)
            {
                return false;
            }
        }

        return selection.Status is null || TraceStatus.Effective(recorded.Status, recorded.ExitCode) == selection.Status;
    }

    /// <summary>
    /// The session's observed window. Unfiltered it is the first to last recorded event. With actor or source selection it is
    /// derived from the relevant records only (in-scope spans and the selected actor's events), never the whole stream.
    /// </summary>
    private static (DateTimeOffset? Start, DateTimeOffset? End) Observed(SessionAnalysis session, IReadOnlyList<AnalysisSpan> context, ReportSelection selection)
    {
        if (selection.Actor is null && selection.Source is null)
        {
            return (session.FirstUtc, session.LastUtc);
        }

        var points = new List<DateTimeOffset>();
        foreach (AnalysisSpan span in context)
        {
            points.Add(span.AnchorUtc);
            if (span.EndUtc is { } end)
            {
                points.Add(end);
            }
        }

        if (selection.Actor is not null)
        {
            points.AddRange(session.Events.Where(item => item.Event.Actor == selection.Actor).Select(item => item.Event.TimestampUtc));
        }

        return points.Count == 0 ? (null, null) : (points.Min(), points.Max());
    }

    private static Interval ToInterval(AnalysisSpan span) => TraceIntervals.Synthetic(span.StartUtc!.Value, span.EndUtc!.Value, span.Actor);
}
