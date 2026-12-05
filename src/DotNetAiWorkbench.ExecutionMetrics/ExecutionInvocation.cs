namespace DotNetAiWorkbench.ExecutionMetrics;

/// <summary>Monotonic time source. Production uses Stopwatch ticks; tests inject a deterministic clock.</summary>
public sealed class ExecutionClock
{
    private readonly Func<long> now;

    public ExecutionClock(Func<long> now, long frequency)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (frequency <= 0) { throw new ArgumentOutOfRangeException(nameof(frequency)); }
        this.now = now;
        Frequency = frequency;
    }

    public static ExecutionClock Monotonic { get; } = new(System.Diagnostics.Stopwatch.GetTimestamp, System.Diagnostics.Stopwatch.Frequency);

    public long Frequency { get; }

    public long Now() => now();

    internal double ToMilliseconds(long ticks) => Math.Round(ticks * 1000.0 / Frequency, 3, MidpointRounding.AwayFromZero);
}

/// <summary>
/// One command invocation's execution record. The invocation owns one recorder; children receive explicit
/// scope references. A disabled invocation performs no timing, probes or allocation beyond its inert root.
/// </summary>
public sealed class ExecutionInvocation
{
    public const int SchemaVersion = 1;
    public const int MaxCorrelationIdLength = 128;

    private readonly object gate = new();
    private readonly ExecutionClock clock;
    private readonly ResourceProbe probe;
    private readonly List<ExecutionScope> allScopes = [];
    private readonly List<ResourceObservation> resourceObservations = [];
    private readonly List<(int? SpanId, long Start, long End)> childLifetimes = [];
    private readonly Dictionary<string, long> workload = new(StringComparer.Ordinal);
    private readonly string startedUtc;
    private int nextId = 1;
    private ExecutionRecord? completed;

    private ExecutionInvocation(bool enabled, string tool, string operation, string toolVersion, string? correlationId, ExecutionClock clock, ResourceProbe probe, string? sourceRevision = null, string? deploymentId = null)
    {
        Enabled = enabled;
        Tool = tool;
        Operation = operation;
        ToolVersion = toolVersion;
        CorrelationId = correlationId;
        SourceRevision = sourceRevision;
        DeploymentId = deploymentId;
        this.clock = clock;
        this.probe = probe;
        startedUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        Root = new ExecutionScope(this, null, nextId++, "invocation", measureResources: enabled);
        allScopes.Add(Root);
        if (enabled) { Root.SetEntrySample(probe.Capture()); }
    }

    /// <summary>Inert invocation: every scope method is a cheap no-op and no record is produced.</summary>
    public static ExecutionInvocation Disabled { get; } = new(false, "", "", "", null, ExecutionClock.Monotonic, ResourceProbe.Unavailable);

    public static ExecutionInvocation Begin(string tool, string operation, string toolVersion, string? correlationId = null, ExecutionClock? clock = null, ResourceProbe? probe = null, string? sourceRevision = null, string? deploymentId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolVersion);
        if (correlationId is not null) { ValidateCorrelationId(correlationId); }
        return new ExecutionInvocation(true, tool, operation, toolVersion, correlationId, clock ?? ExecutionClock.Monotonic, probe ?? ResourceProbe.Default, sourceRevision, deploymentId);
    }

    public string InvocationId { get; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; }
    public string Tool { get; } = "";
    public string Operation { get; } = "";
    public string ToolVersion { get; } = "";
    public string? CorrelationId { get; }
    public string? SourceRevision { get; }
    public string? DeploymentId { get; }
    public ExecutionScope Root { get; }
    internal ExecutionClock Clock => clock;
    internal ResourceProbe Probe => probe;
    internal object Gate => gate;
    internal List<ExecutionScope> Scopes => allScopes;
    internal List<ResourceObservation> Observations => resourceObservations;
    internal string StartedUtc => startedUtc;
    internal int AllocateId() => nextId++;

    /// <summary>
    /// Records one observed child-process lifetime: from a successful start to the observed exit, excluding failed starts,
    /// detached launches and post-exit stream draining. Used for maximum concurrency. Invalid intervals are ignored: metrics
    /// fail closed and never affect the product.
    /// </summary>
    public void RecordChildLifetime(long startTick, long endTick)
    {
        if (!Enabled || endTick <= startTick) { return; }
        lock (gate) { childLifetimes.Add((null, startTick, endTick)); }
    }

    /// <summary>Records the observed lifetime of the child process owned by <paramref name="span"/>, so the record reports it on that span.</summary>
    public void RecordChildLifetime(ExecutionScope span, long startTick, long endTick)
    {
        ArgumentNullException.ThrowIfNull(span);
        if (!Enabled || endTick <= startTick) { return; }
        lock (gate) { childLifetimes.Add((span.Id, startTick, endTick)); }
    }

    internal List<(long Start, long End)> ChildLifetimesSnapshot()
    {
        lock (gate) { return childLifetimes.Select(lifetime => (lifetime.Start, lifetime.End)).ToList(); }
    }

    /// <summary>Observed lifetime per span identifier; spans without an observed child process are absent.</summary>
    internal Dictionary<int, (long Start, long End)> SpanLifetimesSnapshot()
    {
        lock (gate)
        {
            var result = new Dictionary<int, (long Start, long End)>();
            foreach (var lifetime in childLifetimes)
            {
                if (lifetime.SpanId is int id) { result[id] = (lifetime.Start, lifetime.End); }
            }

            return result;
        }
    }

    /// <summary>Adds an invocation-level workload total, accumulated exactly once by its owner.</summary>
    public void AddWorkload(string name, long amount)
    {
        if (!Enabled) { return; }
        ValidateCounterName(name);
        if (amount < 0) { throw new ArgumentOutOfRangeException(nameof(amount)); }
        lock (gate) { workload[name] = workload.GetValueOrDefault(name) + amount; }
    }

    /// <summary>
    /// Finishes the root with the actual mapped command outcome and returns the immutable record. Idempotent: a
    /// second call returns the first record. Every unfinished scope is closed as incomplete, never as success.
    /// </summary>
    public ExecutionRecord Complete(ExecutionOutcome outcome, int? exitCode)
    {
        if (!Enabled) { throw new InvalidOperationException("A disabled execution invocation produces no record."); }
        lock (gate)
        {
            if (completed is not null) { return completed; }
        }

        Root.Finish(outcome, exitCode);
        lock (gate)
        {
            completed = ExecutionRecordBuilder.Build(this);
            return completed;
        }
    }

    internal Dictionary<string, long> WorkloadSnapshot()
    {
        lock (gate) { return new Dictionary<string, long>(workload, StringComparer.Ordinal); }
    }

    internal static void ValidateCounterName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 64 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '.' || c == '_'))
        {
            throw new ArgumentException("Metric names must be short ASCII identifiers.", nameof(name));
        }
    }

    /// <summary>Validates an opaque caller-supplied correlation identifier (printable ASCII, bounded length).</summary>
    public static void ValidateCorrelationId(string correlationId)
    {
        if (correlationId.Length == 0 || correlationId.Length > MaxCorrelationIdLength || !correlationId.All(c => c >= 0x20 && c <= 0x7E))
        {
            throw new ArgumentException($"Correlation identifiers are 1-{MaxCorrelationIdLength} printable ASCII characters.");
        }
    }
}

/// <summary>Mapped outcome of a span or of the invocation. Success is never inferred from disposal alone.</summary>
public enum ExecutionOutcome
{
    Complete,
    Failed,
    Interrupted,
    Incomplete,
}

/// <summary>A timed span. Finish is applied exactly once; Dispose closes an unfinished span as incomplete.</summary>
public sealed class ExecutionScope : IDisposable
{
    private readonly ExecutionInvocation? invocation;
    private readonly ExecutionScope? parent;
    private readonly List<ExecutionScope> children = [];
    private readonly Dictionary<string, long> counters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> metadata = new(StringComparer.Ordinal);
    private readonly bool measureResources;
    private long startTick;
    private long endTick = -1;
    private bool finished;
    private bool closedParent;
    private ResourceSample? entrySample;

    internal ExecutionScope(ExecutionInvocation invocation, ExecutionScope? parent, int id, string name, bool measureResources, bool isProcessLaunch = false)
    {
        this.invocation = invocation;
        this.parent = parent;
        Id = id;
        Name = name;
        this.measureResources = measureResources;
        IsProcessLaunch = isProcessLaunch;
        startTick = invocation.Clock.Now();
    }

    /// <summary>A closed placeholder: records nothing and is returned for children requested after their parent closed.</summary>
    private ExecutionScope()
    {
        Name = "";
        finished = true;
    }

    internal static ExecutionScope Inert { get; } = new();

    public int Id { get; }
    public string Name { get; } = "";
    public bool IsProcessLaunch { get; }
    public bool IsFinished => finished;
    internal ExecutionScope? Parent => parent;
    internal List<ExecutionScope> Children => children;
    internal long StartTick => startTick;
    internal long EndTick => endTick;
    internal ExecutionOutcome Outcome { get; private set; } = ExecutionOutcome.Incomplete;
    internal int? ExitCodeValue { get; private set; }
    internal Dictionary<string, long> Counters => counters;
    internal Dictionary<string, string> Metadata => metadata;
    internal ResourceSample? EntrySample => entrySample;

    /// <summary>Stores the entry sample taken by the owner outside the recorder gate.</summary>
    internal void SetEntrySample(ResourceSample? sample) => entrySample = sample;

    /// <summary>Creates an explicit child span. Overlapping children are allowed; the returned scope must be finished.</summary>
    public ExecutionScope Child(string name, bool measureResources = false, bool isProcessLaunch = false)
    {
        if (invocation is null || !invocation.Enabled) { return Inert; }
        ExecutionInvocation.ValidateCounterName(name);
        // Best-effort resource probes run outside the gate so they never serialize other recorder operations.
        ResourceSample? entry = measureResources ? invocation.Probe.Capture() : null;
        lock (invocation.Gate)
        {
            if (finished) { return Inert; }
            var scope = new ExecutionScope(invocation, this, invocation.AllocateId(), name, measureResources, isProcessLaunch);
            children.Add(scope);
            invocation.Scopes.Add(scope);
            scope.entrySample = entry;
            return scope;
        }
    }

    /// <summary>Adds an invocation-level workload total through the owning invocation; the owner adds it exactly once.</summary>
    public void AddWorkload(string name, long amount) => invocation?.AddWorkload(name, amount);

    /// <summary>Adds a nonnegative counter for this span (for example a file or project count).</summary>
    public void AddCount(string name, long amount)
    {
        if (invocation is null || !invocation.Enabled) { return; }
        ExecutionInvocation.ValidateCounterName(name);
        if (amount < 0) { throw new ArgumentOutOfRangeException(nameof(amount)); }
        lock (invocation.Gate)
        {
            if (!finished) { counters[name] = counters.GetValueOrDefault(name) + amount; }
        }
    }

    /// <summary>Adds safe metadata: a whitelisted label, never raw arguments, paths or exception text.</summary>
    public void SetMetadata(string key, string value)
    {
        if (invocation is null || !invocation.Enabled) { return; }
        ExecutionInvocation.ValidateCounterName(key);
        lock (invocation.Gate)
        {
            if (!finished) { metadata[key] = value; }
        }
    }

    /// <summary>Finishes this span exactly once. Later calls are ignored.</summary>
    public void Finish(ExecutionOutcome outcome, int? exitCode = null)
    {
        if (invocation is null || !invocation.Enabled) { return; }
        var closed = new List<ExecutionScope>();
        lock (invocation.Gate)
        {
            if (finished) { return; }
            CloseLocked(outcome, exitCode, invocation.Clock.Now(), closed);
        }

        // Exit probe outside the gate; one sample serves every span closed by this call (they end at the same instant).
        if (closed.Any(scope => scope.measureResources))
        {
            ResourceSample exit = invocation.Probe.Capture();
            lock (invocation.Gate)
            {
                foreach (ExecutionScope scope in closed.Where(scope => scope.measureResources))
                {
                    invocation.Observations.AddRange(ResourceObservation.ForSpan(scope, invocation.Probe, scope.entrySample, exit));
                }
            }
        }
    }

    public void Dispose() => Finish(ExecutionOutcome.Incomplete);

    internal ExecutionInvocation Invocation => invocation ?? ExecutionInvocation.Disabled;

    internal double ElapsedMsForObservation => invocation is null ? 0 : invocation.Clock.ToMilliseconds(Math.Max(0, endTick - startTick));

    /// <summary>Marks this span and its open children finished under the gate; resource observations are taken afterwards by the caller.</summary>
    private void CloseLocked(ExecutionOutcome outcome, int? exitCode, long end, List<ExecutionScope> closed)
    {
        // Children still open when this span ends are closed as incomplete at the same instant.
        foreach (ExecutionScope child in children)
        {
            if (!child.finished)
            {
                child.CloseLocked(ExecutionOutcome.Incomplete, null, end, closed);
            }
        }

        finished = true;
        endTick = Math.Max(end, startTick);
        Outcome = outcome;
        ExitCodeValue = exitCode;
        closed.Add(this);
    }
}

/// <summary>Outcome classes of the invocation-level record.</summary>
public static class ExecutionOutcomeNames
{
    public static string Name(ExecutionOutcome outcome) => outcome switch
    {
        ExecutionOutcome.Complete => "complete",
        ExecutionOutcome.Failed => "failed",
        ExecutionOutcome.Interrupted => "interrupted",
        _ => "incomplete",
    };
}
