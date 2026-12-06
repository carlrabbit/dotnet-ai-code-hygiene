using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

public sealed record RewriteResult(string Command, int TargetCount, int ChangedCount, int UnchangedCount, IReadOnlyList<string> SelectedPaths, IReadOnlyList<string> ChangedPaths, IReadOnlyList<string> SelectedRuleIds, IReadOnlyList<string> Notices, IReadOnlyList<string>? Phases = null)
{
    /// <summary>The phases that actually executed for this run's selection (no native or SDK phase runs for a zero-target result).</summary>
    public IReadOnlyList<string> ExecutedPhases => Phases ?? [];
}

/// <summary>
/// The C#-only Autoformat entry: the existing public constructors and <c>Rewrite</c> contract, executed by the shared lifecycle of
/// <see cref="AutoformatCoordinator"/> with the C# pipeline alone. It never discovers, configures or runs Biome.
/// </summary>
public sealed class RewriteEngine
{
    public static IReadOnlyList<string> ApprovedDiagnostics => AutoformatPolicy.ApprovedDiagnostics;
    private readonly string root;
    private readonly bool requireCleanCheckpoint;
    private readonly Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)>? phaseRunner;
    private readonly Func<string, (int ExitCode, string Output)>? restoreRunner;
    private readonly ExecutionScope scope;

    /// <summary>
    /// Controlled seam: the worker count of bounded file-local computation. Null uses the processor count. Per instance, never global.
    /// </summary>
    internal int? ComputeWorkers { get; init; }

    /// <summary>
    /// Controlled seam: invoked at the start of each file-local computation with the phase name and absolute path. A throw here is a
    /// computation failure, so the test can prove the publication boundary without a mocked parser.
    /// </summary>
    internal Action<string, string>? ComputationFault { get; init; }

    public RewriteEngine(string? cwd = null, bool requireCleanCheckpoint = true)
    {
        root = RepositorySession.FindRoot(cwd);
        this.requireCleanCheckpoint = requireCleanCheckpoint;
        scope = ExecutionInvocation.Disabled.Root;
    }

    /// <summary>Command-scoped constructor: all spans and process observations attach under the given parent span.</summary>
    public RewriteEngine(string? cwd, ExecutionScope scope)
        : this(cwd, requireCleanCheckpoint: true, scope)
    {
    }

    /// <summary>Scoped constructor for callers that delegate here (for example the transitional Hygiene adapter).</summary>
    public RewriteEngine(string? cwd, bool requireCleanCheckpoint, ExecutionScope scope)
        : this(cwd, requireCleanCheckpoint)
    {
        ArgumentNullException.ThrowIfNull(scope);
        this.scope = scope;
    }

    /// <summary>Controlled seam: formatter phases are supplied by the caller. No restore runs unless a restore runner is also supplied.</summary>
    public RewriteEngine(string? cwd, Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)> phaseRunner)
        : this(cwd, phaseRunner, null)
    {
    }

    /// <summary>Controlled seam with an explicit restore runner, so restore ordering and failures are observable without a real SDK.</summary>
    public RewriteEngine(string? cwd, Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)> phaseRunner, Func<string, (int ExitCode, string Output)>? restoreRunner)
        : this(cwd, requireCleanCheckpoint: false)
    {
        this.phaseRunner = phaseRunner;
        this.restoreRunner = restoreRunner;
    }

    /// <summary>Controlled seam with a recording scope, so per-phase reads and writes can be asserted from the record.</summary>
    public RewriteEngine(string? cwd, Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)> phaseRunner, Func<string, (int ExitCode, string Output)>? restoreRunner, ExecutionScope scope)
        : this(cwd, phaseRunner, restoreRunner)
    {
        ArgumentNullException.ThrowIfNull(scope);
        this.scope = scope;
    }

    public string Root => root;

    /// <summary>The phase identifiers reported for a command (text, JSON and metrics share these names), from the derived plan.</summary>
    public static IReadOnlyList<string> PhasesFor(string command) => ExecutionPlan.For(command).PhaseNames;

    /// <summary>
    /// Standalone C#-only sequence: the selection, effective policy validation of the selected eligible sources (mutating runs only), the
    /// single clean checkpoint, restore of the prepared roots (unless noRestore), then the plan's C# phases in order.
    /// </summary>
    public RewriteResult Rewrite(string command, string[] paths, bool noRestore = false) =>
        AutoformatCoordinator.RunCSharpOnly(root, command, paths, noRestore, scope, requireCleanCheckpoint,
            new CSharpSeams(phaseRunner, restoreRunner, ComputeWorkers, ComputationFault));

    /// <summary>Fingerprints the modified or deleted tracked paths; the shared implementation lives in <see cref="AutoformatGit"/>.</summary>
    internal static Dictionary<string, string> TrackedChangeFingerprints(ExecutionScope parent, string workingDirectory, bool requiresCheckpoint) =>
        AutoformatGit.TrackedChangeFingerprints(parent, workingDirectory, requiresCheckpoint);
}
