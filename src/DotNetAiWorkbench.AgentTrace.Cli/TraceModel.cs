using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetAiWorkbench.AgentTrace;

internal sealed record TraceEvent
{
    public int SchemaVersion { get; init; } = 1;

    public required string Session
    {
        get; init;
    }

    public string? Actor
    {
        get; init;
    }

    public required string Type
    {
        get; init;
    }

    public required DateTimeOffset TimestampUtc
    {
        get; init;
    }

    public string? CommandText
    {
        get; init;
    }

    public string? CommandFingerprint
    {
        get; init;
    }

    public bool Sensitive
    {
        get; init;
    }

    public string? Label
    {
        get; init;
    }

    public string? Kind
    {
        get; init;
    }

    public string? Name
    {
        get; init;
    }

    public int? ExitCode
    {
        get; init;
    }

    public string? Status
    {
        get; init;
    }

    public string? Note
    {
        get; init;
    }

    /// <summary>Absent for manual recording (historical and current). "claude" or "codex" marks a native hook observation.</summary>
    public string? Source
    {
        get; init;
    }

    /// <summary>True only when this hook reported an existing directory rooted outside the session's original worktree.</summary>
    public bool? CwdOutsideSessionRoot { get; init; }

    /// <summary>Opaque native correlation key for hook observations; null when the native payload carried no usable ID.</summary>
    public string? InvocationId
    {
        get; init;
    }

    // Provider-native usage facts. Values are intentionally provider-shaped JSON containing only allowlisted numbers/labels.
    public string? UsageIdentity
    {
        get; init;
    }

    public string? NativeThreadId
    {
        get; init;
    }

    public string? NativeOriginSessionId
    {
        get; init;
    }

    public string? NativeOriginAgentId
    {
        get; init;
    }

    public string? NativeSessionId
    {
        get; init;
    }

    public string? NativeTurnId
    {
        get; init;
    }

    public string? NativeRootTurnId
    {
        get; init;
    }

    public string? NativeResponseId
    {
        get; init;
    }

    public string? CaptureIdentity
    {
        get; init;
    }

    public long? UsageRevision
    {
        get; init;
    }

    public string? ProviderVersion
    {
        get; init;
    }

    public string? AgentTraceVersion
    {
        get; init;
    }

    public string? CaptureStatus
    {
        get; init;
    }

    public string? CaptureReason
    {
        get; init;
    }

    public string? UsageModel
    {
        get; init;
    }

    public string? UsageJson
    {
        get; init;
    }

    public DateTimeOffset? UsageTimestampUtc
    {
        get; init;
    }
}

internal sealed record StoredEvent(long Sequence, TraceEvent Event);

internal sealed record TraceGroup(string Session, IReadOnlyList<StoredEvent> Events);

internal sealed record TraceSessionSummary(
    string Session,
    IReadOnlyList<string> Actors,
    int EventCount,
    DateTimeOffset FirstEventUtc,
    DateTimeOffset LastEventUtc
);

internal sealed record MatchedSpan(
    int StartIndex,
    int EndIndex,
    bool Ambiguous,
    double? DurationMilliseconds,
    bool ClockInvalid
);

internal sealed record EventProjection(
    IReadOnlyList<StoredEvent> Events,
    IReadOnlyList<MatchedSpan> Commands,
    IReadOnlyList<int> UnmatchedCommandStarts,
    IReadOnlyList<int> UnmatchedCommandEnds,
    IReadOnlyList<MatchedSpan> Operations,
    IReadOnlyList<int> UnmatchedOperationStarts,
    IReadOnlyList<int> UnmatchedOperationEnds,
    IReadOnlyList<MatchedSpan> Pauses,
    IReadOnlyList<int> UnmatchedPauses,
    IReadOnlyList<int> UnmatchedResumes
);

internal sealed record TraceExportDocument(int SchemaVersion, string Session, string Store, TraceEvent[] Events, TraceDerivedInterpretation Derived);
internal sealed record TraceExportLine(int SchemaVersion, string RecordType, string? Session = null, string? Store = null, TraceEvent? Event = null, TraceDerivedInterpretation? Value = null);
internal sealed record TraceDerivedInterpretation(
    string RecordType,
    TraceCommandSpan[] Commands,
    int[] UnmatchedCommandStarts,
    int[] UnmatchedCommandEnds,
    RepeatedCommand[] RepeatedCommands,
    TraceCommandSpan[] Operations,
    int[] UnmatchedOperationStarts,
    int[] UnmatchedOperationEnds,
    TraceCommandSpan[] Pauses,
    int[] UnmatchedPauses,
    int[] UnmatchedResumes,
    TraceActorCoverage[] ActorCoverageMilliseconds,
    double CommandUnionMilliseconds,
    double DeclaredOperationUnionMilliseconds,
    TraceCrossActorOverlap[] CrossActorCommandOverlaps
);
internal sealed record TraceCommandSpan(int StartIndex, int EndIndex, double? DurationMilliseconds, bool Ambiguous, bool ClockInvalid, bool? Sensitive = null);
internal sealed record RepeatedCommand(string Identity, int Count, double DurationMilliseconds, string? Actor, string? Label);
internal sealed record TraceActorCoverage(string Actor, double CommandCoverageMilliseconds, double OperationCoverageMilliseconds, double PausedMilliseconds);
internal sealed record TraceCrossActorOverlap(int FirstStartIndex, int SecondStartIndex, string? FirstActor, string? SecondActor, long OverlapMilliseconds);
internal sealed record SessionsExportDocument(int SchemaVersion, IReadOnlyList<TraceSessionSummary> Sessions);

internal static class TraceJson
{
    public static readonly JsonSerializerOptions Options = TraceJsonContext.Default.Options;
    public static readonly TraceJsonContext Pretty = new(new JsonSerializerOptions(Options) { WriteIndented = true });
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
[JsonSerializable(typeof(TraceEvent))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(SessionRoute))]
[JsonSerializable(typeof(TraceSessionSummary))]
[JsonSerializable(typeof(TraceSessionSummary[]))]
[JsonSerializable(typeof(TokenUsageCollector.Cursor))]
[JsonSerializable(typeof(TraceExportDocument))]
[JsonSerializable(typeof(TraceExportLine))]
[JsonSerializable(typeof(TraceDerivedInterpretation))]
[JsonSerializable(typeof(TraceCommandSpan[]))]
[JsonSerializable(typeof(RepeatedCommand[]))]
[JsonSerializable(typeof(TraceActorCoverage[]))]
[JsonSerializable(typeof(TraceCrossActorOverlap[]))]
[JsonSerializable(typeof(SessionsExportDocument))]
internal partial class TraceJsonContext : JsonSerializerContext { }

internal static class CommandFingerprint
{
    public static string Compute(string exactCommandText)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(exactCommandText))).ToLowerInvariant();
}

internal static class HookOrigin
{
    /// <summary>True for native hook observations. Manual and historical events carry no source and are never hook observations.</summary>
    public static bool IsHook(TraceEvent item) => item.Source is "claude" or "codex";
}

/// <summary>Pairing identity. Manual events, hook invocations and compaction scopes never share a scope value.</summary>
internal readonly record struct MatchKey(
    string Scope,
    string A,
    string B,
    string C,
    string D,
    string E
);

internal static class EventProjectionBuilder
{
    public static EventProjection Build(IReadOnlyList<StoredEvent> source, string session)
    {
        StoredEvent[] events = source.Where(item => item.Event.Session == session).OrderBy(item => item.Sequence).ToArray();
        List<MatchedSpan> commands = [];
        List<int> unmatchedCommandStarts = [], unmatchedCommandEnds = [];

        Match(
            events,
            e => e.Type == "command-start",
            e => e.Type == "command-end",
            CommandKey,
            commands,
            unmatchedCommandStarts,
            unmatchedCommandEnds
        );

        List<MatchedSpan> operations = [];
        List<int> unmatchedOperationStarts = [], unmatchedOperationEnds = [];

        Match(
            events,
            e => e.Type == "operation-start",
            e => e.Type == "operation-end",
            OperationKey,
            operations,
            unmatchedOperationStarts,
            unmatchedOperationEnds
        );

        List<MatchedSpan> pauses = [];
        List<int> unmatchedPauses = [], unmatchedResumes = [];

        Match(
            events,
            e => e.Type == "pause",
            e => e.Type == "resume",
            e => new MatchKey("pause", e.Actor ?? "", "", "", "", ""),
            pauses,
            unmatchedPauses,
            unmatchedResumes
        );

        return new EventProjection(
            events,
            commands,
            unmatchedCommandStarts,
            unmatchedCommandEnds,
            operations,
            unmatchedOperationStarts,
            unmatchedOperationEnds,
            pauses,
            unmatchedPauses,
            unmatchedResumes
        );
    }

    // Manual: fingerprint + actor + label (unchanged). Hook: exact native invocation within the logical session. Missing ID: never matches.
    private static MatchKey CommandKey(TraceEvent item)
        =>
            HookOrigin.IsHook(item)
                ? HookKey(item)
                : new MatchKey("manual", item.CommandFingerprint ?? "", item.Actor ?? "", item.Label ?? "", "", "");

    // Manual: kind + name + actor + label (unchanged). Hook tool operations: exact invocation. Compaction has no native tool ID,
    // so it pairs FIFO by actor, kind and name inside the native-session scope carried in InvocationId.
    private static MatchKey OperationKey(TraceEvent item)
    {
        if (!HookOrigin.IsHook(item))
        {
            return new MatchKey("manual", item.Kind ?? "", item.Name ?? "", item.Actor ?? "", item.Label ?? "", "");
        }

        if (item.Kind == "compaction")
        {
            return new MatchKey(
                "fifo",
                item.Source!,
                item.InvocationId ?? Unpaired(),
                item.Kind,
                item.Name ?? "",
                item.Actor ?? ""
            );
        }

        return HookKey(item);
    }

    private static MatchKey HookKey(TraceEvent item) => new(
        "hook",
        item.Source!,
        item.InvocationId ?? Unpaired(),
        "",
        "",
        ""
    );

    private static string Unpaired() => "unpaired:" + Guid.NewGuid().ToString("N");

    private static void Match(
        StoredEvent[] events,
        Func<TraceEvent, bool> isStart,
        Func<TraceEvent, bool> isEnd,
        Func<TraceEvent, MatchKey> key,
        List<MatchedSpan> matches,
        List<int> unmatchedStarts,
        List<int> unmatchedEnds
    )
    {
        Dictionary<MatchKey, Queue<int>> queues = new();
        HashSet<int> ambiguousStarts = new();
        HashSet<int> pairedStarts = new();

        var indexBySequence = events.Select((item, index) => (item.Sequence, index)).ToDictionary(
            item => item.Sequence,
            item => item.index
        );

        foreach (StoredEvent item in events)
        {
            TraceEvent current = item.Event;
            int currentIndex = indexBySequence[item.Sequence];

            if (isStart(current))
            {
                MatchKey startKey = key(current);

                if (!queues.TryGetValue(startKey, out Queue<int>? queue))
                {
                    queue = new Queue<int>();
                    queues.Add(startKey, queue);
                }

                if (queue.Count > 0)
                {
                    foreach (int previous in queue)
                    {
                        ambiguousStarts.Add(previous);
                    }

                    ambiguousStarts.Add(currentIndex);
                }

                queue.Enqueue(currentIndex);
                continue;
            }

            if (!isEnd(current))
            {
                continue;
            }

            MatchKey endIdentity = key(current);

            if (!queues.TryGetValue(endIdentity, out Queue<int>? pending) || pending.Count == 0)
            {
                unmatchedEnds.Add(currentIndex);
                continue;
            }

            int startIndex = pending.Dequeue();
            TraceEvent startEvent = events[startIndex].Event;
            double duration = (current.TimestampUtc - startEvent.TimestampUtc).TotalMilliseconds;
            bool invalidClock = duration < 0;
            bool ambiguous = ambiguousStarts.Contains(startIndex);

            matches.Add(
                new MatchedSpan(startIndex, currentIndex, ambiguous, invalidClock ? null : duration, invalidClock)
            );

            pairedStarts.Add(startIndex);
        }

        for (int i = 0; i < events.Length; i++)
        {
            if (isStart(events[i].Event) && !pairedStarts.Contains(i))
            {
                unmatchedStarts.Add(i);
            }
        }

        matches.Sort((left, right) => left.StartIndex.CompareTo(right.StartIndex));
    }
}

internal sealed class TraceException(string message, Exception? inner = null) : Exception(message, inner);
