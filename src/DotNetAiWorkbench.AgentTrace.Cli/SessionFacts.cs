namespace DotNetAiWorkbench.AgentTrace;

/// <summary>Coverage and pause figures of one actor within one session facts computation.</summary>
internal sealed record ActorFacts(string? Actor, double CommandCoverageMs, double OperationCoverageMs, double PausedMs);

/// <summary>
/// Contextual facts of one session under one selection: observed window, interval-union coverage, actor pauses and gaps.
/// Computed in C# from the correlated spans and recorded events that SQL selected; the results are written back to SQL.
/// </summary>
internal sealed record SessionFacts(
    string Session,
    DateTimeOffset? WindowStart,
    DateTimeOffset? WindowEnd,
    double CommandCoverageMs,
    double OperationCoverageMs,
    double CombinedCoverageMs,
    double PausedMs,
    IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> Gaps,
    IReadOnlyList<ActorFacts> Actors,
    bool AmbiguousPauses)
{
    public double WindowMs => WindowStart is null ? 0 : (WindowEnd!.Value - WindowStart.Value).TotalMilliseconds;
    public double GapMs => Gaps.Sum(gap => (gap.End - gap.Start).TotalMilliseconds);
}

/// <summary>
/// The one interval-arithmetic path for coverage, pauses, observed windows and gaps. It is the only C# that touches time
/// intervals in analytical reporting; SQL decides which records are relevant and whether they fall inside the window.
/// </summary>
internal static class SessionIntervals
{
    /// <summary>
    /// Computes facts for one session. <paramref name="events"/> and <paramref name="spans"/> are the relevant records: they match
    /// the actor and source predicates but are not yet clipped to the time window. <paramref name="windowEvents"/> and
    /// <paramref name="windowSpans"/> name the records that fall inside the window (a positive span overlaps it; zero-duration,
    /// invalid and unmatched records are placed by their anchor timestamp).
    /// </summary>
    public static SessionFacts Compute(
        SessionAnalysis session,
        IReadOnlyList<AnalysisEvent> events,
        IReadOnlyList<AnalysisSpan> spans,
        IReadOnlySet<long> windowEvents,
        IReadOnlySet<long> windowSpans,
        DateTimeOffset? lowerBound,
        DateTimeOffset? upperBound)
    {
        // The observed window is the span of all relevant records, so that a selected source's lifecycle annotations extend it
        // past execution endpoints. It is then intersected with the time window; nothing outside the observed interval is created.
        var points = new List<DateTimeOffset>();
        points.AddRange(events.Select(item => item.Event.TimestampUtc));
        foreach (AnalysisSpan span in spans)
        {
            points.Add(span.AnchorUtc);
            if (span.EndUtc is { } end)
            {
                points.Add(end);
            }
        }

        if (points.Count == 0)
        {
            return Empty(session.Session, session.AmbiguousPauses);
        }

        DateTimeOffset observedLow = points.Min(), observedHigh = points.Max();
        if (lowerBound is { } since && since > observedHigh || upperBound is { } until && until < observedLow)
        {
            // The selected window lies outside the observed interval: no window is manufactured.
            return Empty(session.Session, session.AmbiguousPauses);
        }

        DateTimeOffset lower = lowerBound is { } selectedLow && selectedLow > observedLow ? selectedLow : observedLow;
        DateTimeOffset upper = upperBound is { } selectedHigh && selectedHigh < observedHigh ? selectedHigh : observedHigh;
        if (upper < lower)
        {
            upper = lower;
        }

        List<AnalysisEvent> inWindowEvents = events.Where(item => windowEvents.Contains(item.EventId)).ToList();
        List<AnalysisSpan> inWindowSpans = spans.Where(span => windowSpans.Contains(span.SpanId)).ToList();

        // Pauses matter only for actors whose activity or annotations fall inside the window.
        var inScopeActors = new HashSet<string?>(inWindowEvents.Select(item => item.Event.Actor).Concat(inWindowSpans.Select(span => span.Actor)), StringComparer.Ordinal);
        IReadOnlyList<Interval> pauses = session.Pauses.Where(pause => inScopeActors.Contains(pause.Actor)).ToArray();
        IReadOnlyList<Interval> unpausedPauses = pauses.Select(pause => pause with { Pauses = [] }).ToArray();
        IReadOnlyList<Interval> commandIntervals = inWindowSpans.Where(span => span.IsCommand && span.HasDuration).Select(ToInterval).ToArray();
        IReadOnlyList<Interval> operationIntervals = inWindowSpans.Where(span => !span.IsCommand && span.HasDuration).Select(ToInterval).ToArray();

        double commandCoverage = TraceIntervals.Union(TraceIntervals.WithActorPauses(commandIntervals, pauses), lower, upper);
        double operationCoverage = TraceIntervals.Union(TraceIntervals.WithActorPauses(operationIntervals, pauses), lower, upper);
        double combined = TraceIntervals.Union(TraceIntervals.WithActorPauses(commandIntervals.Concat(operationIntervals), pauses), lower, upper);
        double paused = TraceIntervals.Union(unpausedPauses, lower, upper);
        IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> gaps = TraceIntervals.Gaps(lower, upper, commandIntervals.Concat(operationIntervals), pauses);

        IReadOnlyList<ActorFacts> actors = inScopeActors
            .OrderBy(actor => actor, StringComparer.Ordinal)
            .Select(actor => new ActorFacts(
                actor,
                TraceIntervals.Union(TraceIntervals.WithActorPauses(commandIntervals.Where(interval => interval.Actor == actor), pauses), lower, upper),
                TraceIntervals.Union(TraceIntervals.WithActorPauses(operationIntervals.Where(interval => interval.Actor == actor), pauses), lower, upper),
                TraceIntervals.Union(unpausedPauses.Where(pause => pause.Actor == actor), lower, upper)))
            .ToArray();

        return new SessionFacts(session.Session, lower, upper, commandCoverage, operationCoverage, combined, paused, gaps, actors, session.AmbiguousPauses);
    }

    private static SessionFacts Empty(string session, bool ambiguousPauses)
        => new(session, null, null, 0, 0, 0, 0, [], [], ambiguousPauses);

    private static Interval ToInterval(AnalysisSpan span) => TraceIntervals.Synthetic(span.StartUtc!.Value, span.EndUtc!.Value, span.Actor);
}
