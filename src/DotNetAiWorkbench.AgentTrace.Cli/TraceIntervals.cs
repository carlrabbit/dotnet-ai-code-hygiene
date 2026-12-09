namespace DotNetAiWorkbench.AgentTrace;

/// <summary>
/// A matched interval and the actor pauses that apply to it. Indices refer to a projection; synthetic intervals use -1.
/// </summary>
internal sealed record Interval(int StartIndex, int EndIndex, DateTimeOffset Start, DateTimeOffset End, string? Actor, IReadOnlyList<Interval> Pauses);

/// <summary>
/// Interval arithmetic shared by JSON export, reports and the analytical database. Coverage is always an interval union
/// (never a duration sum), with the same actor-pause rule everywhere.
/// </summary>
internal static class TraceIntervals
{
    public static IReadOnlyList<Interval> Matched(EventProjection projection, IReadOnlyList<MatchedSpan> spans)
        => spans.Where(span => !span.ClockInvalid && span.DurationMilliseconds is not null)
            .Select(span => new Interval(span.StartIndex, span.EndIndex, projection.Events[span.StartIndex].Event.TimestampUtc, projection.Events[span.EndIndex].Event.TimestampUtc, projection.Events[span.StartIndex].Event.Actor, []))
            .ToArray();

    public static IReadOnlyList<Interval> PausesFor(IReadOnlyList<Interval> pauses, string? actor) => pauses.Where(pause => pause.Actor == actor).ToArray();

    public static IReadOnlyList<Interval> WithActorPauses(IEnumerable<Interval> intervals, IReadOnlyList<Interval> pauses)
        => intervals.Select(interval => interval with { Pauses = PausesFor(pauses, interval.Actor) }).ToArray();

    public static Interval Synthetic(DateTimeOffset start, DateTimeOffset end, string? actor) => new(-1, -1, start, end, actor, []);

    /// <summary>
    /// Milliseconds covered by the union of the intervals after each interval's own pauses are removed, clipped to
    /// [lower, upper) when bounds are given. Overlapping activity is counted once.
    /// </summary>
    public static double Union(IEnumerable<Interval> intervals, DateTimeOffset? lower = null, DateTimeOffset? upper = null)
    {
        var slices = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        foreach (Interval interval in intervals)
        {
            slices.AddRange(Available(interval.Start, interval.End, interval.Pauses, lower, upper));
        }

        return Merge(slices).Sum(slice => (slice.End - slice.Start).TotalMilliseconds);
    }

    /// <summary>
    /// Unattributed time inside [first, last): the complement of activity after each interval's actor pauses are removed.
    /// Paused time therefore appears here as unattributed time, as in every other coverage figure.
    /// </summary>
    public static IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)> Gaps(DateTimeOffset first, DateTimeOffset last, IEnumerable<Interval> activity, IReadOnlyList<Interval> pauses)
    {
        var gaps = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        if (last <= first)
        {
            return gaps;
        }

        var slices = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        foreach (Interval interval in activity)
        {
            slices.AddRange(Available(interval.Start, interval.End, PausesFor(pauses, interval.Actor), first, last));
        }

        DateTimeOffset cursor = first;
        foreach ((DateTimeOffset start, DateTimeOffset end) in Merge(slices))
        {
            if (start > cursor)
            {
                gaps.Add((cursor, start));
            }

            if (end > cursor)
            {
                cursor = end;
            }
        }

        if (cursor < last)
        {
            gaps.Add((cursor, last));
        }

        return gaps;
    }

    private static List<(DateTimeOffset Start, DateTimeOffset End)> Merge(IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> slices)
    {
        var merged = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        foreach ((DateTimeOffset start, DateTimeOffset end) in slices.OrderBy(slice => slice.Start))
        {
            if (merged.Count == 0 || start > merged[^1].End)
            {
                merged.Add((start, end));
            }
            else if (end > merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, end);
            }
        }

        return merged;
    }

    private static List<(DateTimeOffset Start, DateTimeOffset End)> Available(DateTimeOffset start, DateTimeOffset end, IReadOnlyList<Interval> pauses, DateTimeOffset? lower, DateTimeOffset? upper)
    {
        var remaining = new List<(DateTimeOffset Start, DateTimeOffset End)> { (start, end) };
        foreach (Interval pause in pauses)
        {
            remaining = remaining.SelectMany(slice => pause.End <= slice.Start || pause.Start >= slice.End
                ? [slice]
                : new[] { (slice.Start, pause.Start > slice.Start ? pause.Start : slice.Start), (pause.End < slice.End ? pause.End : slice.End, slice.End) }.Where(part => part.Item2 > part.Item1)).ToList();
        }

        var clipped = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        foreach ((DateTimeOffset sliceStart, DateTimeOffset sliceEnd) in remaining)
        {
            DateTimeOffset s = lower is { } lo && lo > sliceStart ? lo : sliceStart;
            DateTimeOffset e = upper is { } hi && hi < sliceEnd ? hi : sliceEnd;
            if (e > s)
            {
                clipped.Add((s, e));
            }
        }

        return clipped;
    }
}
