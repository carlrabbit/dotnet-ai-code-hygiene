using System.Globalization;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>
/// Materialized view of one store read. Built once per invocation: every session is projected exactly once with the
/// sequence-based <see cref="EventProjectionBuilder"/>, and reports, exports and SQL all read these records.
/// </summary>
internal sealed record TraceSnapshot(IReadOnlyList<SessionAnalysis> Sessions)
{
    /// <summary>Event identifiers are assigned in session-key order then recorded order, so they are identical across providers.</summary>
    public static TraceSnapshot Build(IReadOnlyList<StoredEvent> stored)
    {
        var sessions = new List<SessionAnalysis>();
        long nextEventId = 1, nextSpanId = 1;
        foreach (IGrouping<string, StoredEvent> group in stored.GroupBy(item => item.Event.Session, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            string session = group.Key;
            EventProjection projection = EventProjectionBuilder.Build(group.ToArray(), session);
            var eventIds = new long[projection.Events.Count];
            var events = new List<AnalysisEvent>(projection.Events.Count);
            for (int index = 0; index < projection.Events.Count; index++)
            {
                eventIds[index] = nextEventId++;
                events.Add(new AnalysisEvent(eventIds[index], index + 1, projection.Events[index].Event));
            }

            var spans = new List<AnalysisSpan>();
            foreach (MatchedSpan pair in projection.Commands)
            {
                spans.Add(Matched(session, true, projection, eventIds, pair));
            }

            foreach (int index in projection.UnmatchedCommandStarts)
            {
                spans.Add(Endpoint(session, true, projection.Events[index].Event, eventIds[index], isStart: true));
            }

            foreach (int index in projection.UnmatchedCommandEnds)
            {
                spans.Add(Endpoint(session, true, projection.Events[index].Event, eventIds[index], isStart: false));
            }

            foreach (MatchedSpan pair in projection.Operations)
            {
                spans.Add(Matched(session, false, projection, eventIds, pair));
            }

            foreach (int index in projection.UnmatchedOperationStarts)
            {
                spans.Add(Endpoint(session, false, projection.Events[index].Event, eventIds[index], isStart: true));
            }

            foreach (int index in projection.UnmatchedOperationEnds)
            {
                spans.Add(Endpoint(session, false, projection.Events[index].Event, eventIds[index], isStart: false));
            }

            for (int index = 0; index < spans.Count; index++)
            {
                spans[index] = spans[index] with { SpanId = nextSpanId++ };
            }

            DateTimeOffset first = projection.Events.Min(item => item.Event.TimestampUtc);
            DateTimeOffset last = projection.Events.Max(item => item.Event.TimestampUtc);
            sessions.Add(new SessionAnalysis(session, events, spans, TraceIntervals.Matched(projection, projection.Pauses), first, last, projection.Pauses.Any(pause => pause.Ambiguous)));
        }

        return new TraceSnapshot(sessions);
    }

    private static AnalysisSpan Matched(string session, bool isCommand, EventProjection projection, long[] eventIds, MatchedSpan pair) => new()
    {
        Session = session,
        IsCommand = isCommand,
        Start = projection.Events[pair.StartIndex].Event,
        End = projection.Events[pair.EndIndex].Event,
        StartEventId = eventIds[pair.StartIndex],
        EndEventId = eventIds[pair.EndIndex],
        DurationMs = pair.ClockInvalid ? null : pair.DurationMilliseconds,
        Ambiguous = pair.Ambiguous,
        ClockInvalid = pair.ClockInvalid
    };

    private static AnalysisSpan Endpoint(string session, bool isCommand, TraceEvent item, long eventId, bool isStart) => new()
    {
        Session = session,
        IsCommand = isCommand,
        Start = isStart ? item : null,
        End = isStart ? null : item,
        StartEventId = isStart ? eventId : (long?)null,
        EndEventId = isStart ? (long?)null : eventId
    };
}

/// <summary>One session of the snapshot: its recorded events, its command/operation spans and its matched actor pauses.</summary>
internal sealed record SessionAnalysis(string Session, IReadOnlyList<AnalysisEvent> Events, IReadOnlyList<AnalysisSpan> Spans, IReadOnlyList<Interval> Pauses, DateTimeOffset FirstUtc, DateTimeOffset LastUtc, bool AmbiguousPauses)
{
    public IEnumerable<string?> Actors => Events.Select(item => item.Event.Actor).Distinct(StringComparer.Ordinal);
}

/// <summary>A stored event with its snapshot-local identifier and its 1-based position within its session.</summary>
internal sealed record AnalysisEvent(long EventId, int SessionSequence, TraceEvent Event)
{
    public string Source => Event.Source ?? "manual";

    /// <summary>Events that open or close a command or operation span; every other event is a lifecycle or mark annotation.</summary>
    public bool IsSpanEvent => Event.Type is "command-start" or "command-end" or "operation-start" or "operation-end";

    public bool IsCommandEvent => Event.Type is "command-start" or "command-end";
}

/// <summary>
/// One command or operation execution. A matched span has both endpoints; an unmatched endpoint is kept as its own
/// span with its single event. Durations are null for unmatched endpoints and for invalid (reversed) clocks.
/// </summary>
internal sealed record AnalysisSpan
{
    public required string Session { get; init; }
    /// <summary>Snapshot-wide identifier shared by the commands and operations tables and the selection tables.</summary>
    public long SpanId { get; init; }

    public required bool IsCommand { get; init; }
    public TraceEvent? Start { get; init; }
    public TraceEvent? End { get; init; }
    public long? StartEventId { get; init; }
    public long? EndEventId { get; init; }
    public double? DurationMs { get; init; }
    public bool Ambiguous { get; init; }
    public bool ClockInvalid { get; init; }

    private TraceEvent Lead => (Start ?? End)!;

    public string PairingStatus => Start is null ? "unmatched-end" : End is null ? "unmatched-start" : "matched";
    public bool Matched => PairingStatus == "matched";

    /// <summary>The timestamp that places an unmatched endpoint or a zero/invalid-duration pair in a time window.</summary>
    public DateTimeOffset AnchorUtc => Lead.TimestampUtc;
    public DateTimeOffset? StartUtc => Start?.TimestampUtc;
    public DateTimeOffset? EndUtc => End?.TimestampUtc;

    /// <summary>True only for a valid completed pair with a known duration (ambiguous pairs included, flagged separately).</summary>
    public bool HasDuration => Matched && !ClockInvalid && DurationMs is not null;

    public string Source => Lead.Source ?? "manual";
    public string? Actor => Lead.Actor;
    public string? Label => Lead.Label;
    public string? Kind => Lead.Kind;
    public string? Name => Lead.Name;
    public string? Fingerprint => Lead.CommandFingerprint;
    public bool Sensitive => Lead.Sensitive;
    public string? InvocationId => Lead.InvocationId;

    /// <summary>Captured command text from the start event only; null when fingerprint-only, sensitive or absent.</summary>
    public string? CommandText => Start?.CommandText;

    public string? RecordedStatus => End?.Status;
    public int? ExitCode => End?.ExitCode;
    public string? EffectiveStatus => TraceStatus.Effective(RecordedStatus, ExitCode);

    /// <summary>An actual failure: a recorded failed, interrupted or incomplete status, or a nonzero exit code. Observed results never count.</summary>
    public bool IsFailure => End is not null && TraceStatus.IsFailure(End.Status, End.ExitCode);

    /// <summary>Pairing anomalies, separate from actual failures; "none" when the span is an ordinary valid pair.</summary>
    public string Anomaly
    {
        get
        {
            var parts = new List<string>();
            if (PairingStatus == "unmatched-start") { parts.Add("unmatched-start"); }
            if (PairingStatus == "unmatched-end") { parts.Add("unmatched-end"); }
            if (Ambiguous) { parts.Add("ambiguous"); }
            if (ClockInvalid) { parts.Add("clock-invalid"); }
            return parts.Count == 0 ? "none" : string.Join(';', parts);
        }
    }

    /// <summary>Human identity: captured text when available, otherwise the fingerprint; operations are kind and name.</summary>
    public string Identity => IsCommand ? CommandDisplay.Of(CommandText, Fingerprint, Sensitive) : $"{Kind}:{Name}";
}

internal static class TraceStatus
{
    /// <summary>The recorded status, or the reported success/failure implied by an exit code when no status was recorded.</summary>
    public static string? Effective(string? recorded, int? exitCode)
        => recorded ?? (exitCode is int code ? code == 0 ? "reported success" : "reported failure" : null);

    public static bool IsFailure(string? status, int? exitCode) => status is "failed" or "interrupted" or "incomplete" || exitCode is not null and not 0;
}

internal static class CommandDisplay
{
    public static string Of(string? captured, string? fingerprint, bool sensitive)
        => !sensitive && captured is not null ? captured : FingerprintLabel(fingerprint, sensitive);

    public static string FingerprintLabel(string? fingerprint, bool sensitive) => $"sha256:{fingerprint}{(sensitive ? " (sensitive)" : "")}";

    /// <summary>The UTC text form used in every table and SQL timestamp: fixed width, so it sorts lexically as time.</summary>
    public static string Utc(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
}
