using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetAiWorkbench.ExecutionMetrics;

/// <summary>Versioned execution record, schema version 1. Camel-case JSON; units are part of each name or documented field.</summary>
public sealed record ExecutionRecord(
    int SchemaVersion,
    string InvocationId,
    string? CorrelationId,
    string Tool,
    string Operation,
    string ToolVersion,
    string StartedUtc,
    double ElapsedMs,
    string Outcome,
    int? ExitCode,
    ExecutionEnvironment Environment,
    IReadOnlyList<ExecutionSpan> Spans,
    IReadOnlyList<ResourceObservation> ResourceObservations,
    ExecutionWorkload Workload)
{
    /// <summary>Optional source revision from the executing product's build metadata.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceRevision { get; init; }

    /// <summary>Optional deployment ID from the executing product's build metadata.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeploymentId { get; init; }
}

/// <summary>Environment facts. SDK versions are not collected by an extra command; they are null unless already observed.</summary>
public sealed record ExecutionEnvironment(string OperatingSystem, string Architecture, string Runtime, int LogicalProcessors, string? SdkVersion);

/// <summary>
/// One span. ElapsedMs is inclusive. ExclusiveElapsedMs = parent interval minus the union of clipped direct child
/// intervals; it is not a sum of child durations and not CPU time.
/// </summary>
public sealed record ExecutionSpan(
    int Id,
    int? ParentId,
    string Name,
    double StartOffsetMs,
    double ElapsedMs,
    double ExclusiveElapsedMs,
    string Outcome,
    int? ExitCode,
    bool ProcessLaunch,
    IReadOnlyDictionary<string, long> Counters,
    IReadOnlyDictionary<string, string> Metadata,
    double? LifetimeStartOffsetMs = null,
    double? LifetimeMs = null);

/// <summary>Invocation-level totals accumulated once by their owners, plus observed launch concurrency.</summary>
public sealed record ExecutionWorkload(IReadOnlyDictionary<string, long> Counters, int MaxConcurrentChildLaunches);

/// <summary>Builds the immutable record from a closed invocation. All arithmetic on monotonic ticks until output.</summary>
internal static class ExecutionRecordBuilder
{
    public static ExecutionRecord Build(ExecutionInvocation invocation)
    {
        ExecutionScope root = invocation.Root;
        ExecutionClock clock = invocation.Clock;
        long rootStart = root.StartTick;
        long rootEnd = root.EndTick;
        var spans = new List<ExecutionSpan>();
        var lifetimes = invocation.SpanLifetimesSnapshot();
        foreach (ExecutionScope scope in invocation.Scopes.OrderBy(s => s.Id))
        {
            long start = scope.StartTick;
            long end = scope.IsFinished ? scope.EndTick : rootEnd;
            long exclusiveTicks = ExclusiveTicks(scope, start, end);
            spans.Add(new ExecutionSpan(
                scope.Id,
                scope.Parent?.Id,
                scope.Name,
                clock.ToMilliseconds(start - rootStart),
                clock.ToMilliseconds(Math.Max(0, end - start)),
                clock.ToMilliseconds(Math.Max(0, exclusiveTicks)),
                ExecutionOutcomeNames.Name(scope.IsFinished ? scope.Outcome : ExecutionOutcome.Incomplete),
                scope.ExitCodeValue,
                scope.IsProcessLaunch,
                new Dictionary<string, long>(scope.Counters, StringComparer.Ordinal),
                new Dictionary<string, string>(scope.Metadata, StringComparer.Ordinal),
                lifetimes.TryGetValue(scope.Id, out var lifetime) ? clock.ToMilliseconds(lifetime.Start - rootStart) : null,
                lifetimes.TryGetValue(scope.Id, out lifetime) ? clock.ToMilliseconds(lifetime.End - lifetime.Start) : null));
        }

        var workload = new Dictionary<string, long>(invocation.WorkloadSnapshot(), StringComparer.Ordinal);
        int maxConcurrent = MaxConcurrentLaunches(invocation.ChildLifetimesSnapshot());
        return new ExecutionRecord(
            ExecutionInvocation.SchemaVersion,
            invocation.InvocationId,
            invocation.CorrelationId,
            invocation.Tool,
            invocation.Operation,
            invocation.ToolVersion,
            invocation.StartedUtc,
            clock.ToMilliseconds(Math.Max(0, rootEnd - rootStart)),
            ExecutionOutcomeNames.Name(root.Outcome),
            root.ExitCodeValue,
            new ExecutionEnvironment(
                RuntimeInformation.OSDescription,
                RuntimeInformation.ProcessArchitecture.ToString(),
                RuntimeInformation.FrameworkDescription,
                Environment.ProcessorCount,
                null),
            spans,
            invocation.Observations.Select(o => o).ToArray(),
            new ExecutionWorkload(workload, maxConcurrent))
        {
            SourceRevision = invocation.SourceRevision,
            DeploymentId = invocation.DeploymentId,
        };
    }

    /// <summary>Exclusive = parent interval minus union of clipped, merged direct-child intervals (binding algorithm).</summary>
    internal static long ExclusiveTicks(ExecutionScope parent, long start, long end)
    {
        if (end <= start) { return 0; }
        var intervals = new List<(long Start, long End)>();
        foreach (ExecutionScope child in parent.Children)
        {
            long childStart = Math.Max(child.StartTick, start);
            long childEnd = Math.Min(child.IsFinished ? child.EndTick : end, end);
            if (childEnd > childStart) { intervals.Add((childStart, childEnd)); }
        }

        long covered = 0;
        long currentStart = 0;
        long currentEnd = -1;
        foreach ((long s, long e) in intervals.OrderBy(i => i.Start).ThenBy(i => i.End))
        {
            if (currentEnd < 0 || s > currentEnd)
            {
                if (currentEnd >= 0) { covered += currentEnd - currentStart; }
                currentStart = s;
                currentEnd = e;
            }
            else
            {
                currentEnd = Math.Max(currentEnd, e);
            }
        }

        if (currentEnd >= 0) { covered += currentEnd - currentStart; }
        return (end - start) - covered;
    }

    /// <summary>
    /// Maximum concurrently active observed child lifetimes. Only successfully started children contribute; failed
    /// starts, detached launches and stream draining after exit are never intervals here. Ends sort before starts at equal ticks.
    /// </summary>
    internal static int MaxConcurrentLaunches(IEnumerable<(long Start, long End)> lifetimes)
    {
        var events = new List<(long Tick, int Delta)>();
        foreach ((long start, long end) in lifetimes)
        {
            if (end <= start) { continue; }
            events.Add((start, 1));
            events.Add((end, -1));
        }

        int active = 0;
        int max = 0;
        foreach ((long _, int delta) in events.OrderBy(e => e.Tick).ThenBy(e => e.Delta))
        {
            active += delta;
            max = Math.Max(max, active);
        }
        return max;
    }
}

/// <summary>Serialization for the versioned record; the shape is language-independent.</summary>
public static class ExecutionRecordJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly ExecutionMetricsJsonContext Context = new(Options);

    public static byte[] ToUtf8(ExecutionRecord record) => JsonSerializer.SerializeToUtf8Bytes(record, Context.ExecutionRecord);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never
)]
[JsonSerializable(typeof(ExecutionRecord))]
internal partial class ExecutionMetricsJsonContext : JsonSerializerContext { }
