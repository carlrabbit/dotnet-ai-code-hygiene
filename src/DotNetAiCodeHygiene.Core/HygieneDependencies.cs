namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// The expensive external dependencies of one Hygiene command scope, passed explicitly by constructor. Production uses
/// the real Git, MSBuild evaluation, SDK project, dotnet and detached-helper adapters; unit tests supply controlled outcomes
/// or in-memory projects while running the same product logic. Nothing here is global or environment-selected.
/// </summary>
internal sealed record HygieneDependencies(
    GitCommandRunner Git,
    MSBuildEvaluationRunner Evaluate,
    ProjectAcquisition Projects,
    Func<string, RepositoryBoundary>? Repository = null,
    Func<string, ProjectEvaluator>? Effective = null,
    Func<string, Func<string, string[], RewriteResult>>? Formatter = null,
    DotNetCommandRunner? DotNet = null,
    DetachedProcessStarter? DetachedStart = null)
{
    internal static readonly HygieneDependencies Production = new(ExternalCommandAdapters.Git, ExternalCommandAdapters.MSBuild, ProjectAcquisition.Sdk);

    /// <summary>Invocation-local metrics span for delegated work; null outside an opt-in metrics invocation.</summary>
    internal DotNetAiWorkbench.ExecutionMetrics.ExecutionScope? Metrics { get; init; }

    /// <summary>
    /// Typed repository facts for one repository root: supplied directly by controlled tests, otherwise the real Git adapter.
    /// The production Git runner is observed per launch; a controlled runner is used exactly as supplied and is never observed.
    /// </summary>
    internal RepositoryBoundary RepositoryFor(string root) => Repository?.Invoke(root) ?? GitRepositoryAdapter.For(GitRunner(), root);

    /// <summary>
    /// Typed effective SDK evaluation for one repository root: supplied directly by controlled tests, otherwise the real MSBuild adapter.
    /// </summary>
    internal ProjectEvaluator EffectiveFor(string root) => Effective?.Invoke(root) ?? MSBuildEvaluationAdapter.For(EvaluationRunner(), Path.GetFullPath(root));

    /// <summary>Production Git runner bound to this command's metrics scope, or the supplied runner unchanged.</summary>
    private GitCommandRunner GitRunner() =>
        Metrics is not null && ReferenceEquals(Git, ExternalCommandAdapters.Git) ? ExternalCommandAdapters.ObservedGit(Metrics) : Git;

    /// <summary>Production MSBuild runner bound to this command's metrics scope, or the supplied runner unchanged.</summary>
    private MSBuildEvaluationRunner EvaluationRunner() =>
        Metrics is not null && ReferenceEquals(Evaluate, ExternalCommandAdapters.MSBuild) ? ExternalCommandAdapters.ObservedMSBuild(Metrics) : Evaluate;

    /// <summary>
    /// Typed formatter operation outcomes for one repository root: <c>command, paths → result</c>. Controlled tests supply the
    /// changed paths and counts they specify; production delegates to the standalone Autoformat engine.
    /// </summary>
    internal Func<string, string[], RewriteResult> FormatterFor(string root) => Formatter?.Invoke(root) ?? ((command, paths) => new RewriteEngine(root, Metrics).Rewrite(command, paths));

    /// <summary>Runs one <c>dotnet</c> command (formatter verification, external tool discovery and installation) in this scope.</summary>
    internal ExternalCommandResult RunDotNet(string workingDirectory, IReadOnlyDictionary<string, string?>? environment, params string[] arguments)
    {
        DotNetCommandRunner runner = DotNet ?? (Metrics is null ? ExternalCommandAdapters.DotNet : ExternalCommandAdapters.ObservedDotNet(Metrics));
        return runner(workingDirectory, environment, arguments);
    }

    /// <summary>Starts a detached helper process (the out-of-process external tool replacement) in this scope.</summary>
    internal void StartDetached(string workingDirectory, params string[] arguments) => Measured("detached.start", () => { (DetachedStart ?? ExternalCommandAdapters.PowerShellHelper)(workingDirectory, arguments); return 0; });

    /// <summary>
    /// Runs one real external boundary inside a named span when metrics are enabled. The span is a fixed whitelisted label;
    /// it is closed as incomplete if the boundary throws, so failures are never recorded as success.
    /// </summary>
    private T Measured<T>(string name, Func<T> body)
    {
        if (Metrics is null) { return body(); }
        // Adapter spans are not observed child lifetimes; process lifetimes are recorded only by the observed process boundary.
        using var span = Metrics.Child(name);
        try
        {
            T result = body();
            span.Finish(DotNetAiWorkbench.ExecutionMetrics.ExecutionOutcome.Complete);
            return result;
        }
        catch (Exception)
        {
            span.Finish(DotNetAiWorkbench.ExecutionMetrics.ExecutionOutcome.Failed);
            throw;
        }
    }
}
