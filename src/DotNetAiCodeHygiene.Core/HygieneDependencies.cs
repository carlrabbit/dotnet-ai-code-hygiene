namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// The expensive external dependencies of one Hygiene command scope, passed explicitly by constructor. Production uses the real
/// Git and SDK project adapters; unit tests supply a controlled Git outcome or in-memory Roslyn projects while running the same
/// product logic. Nothing here is global or environment-selected.
/// </summary>
internal sealed record HygieneDependencies(GitCommandRunner Git, ProjectAcquisition Projects)
{
    internal static readonly HygieneDependencies Production = new(ExternalCommandAdapters.Git, ProjectAcquisition.Sdk);

    /// <summary>Invocation-local metrics span; null outside an opt-in metrics invocation.</summary>
    internal DotNetAiWorkbench.ExecutionMetrics.ExecutionScope? Metrics
    {
        get; init;
    }

    /// <summary>The production Git runner is observed per launch in the command's metrics scope; a controlled runner is used exactly as supplied.</summary>
    internal GitCommandRunner GitRunner() =>
        Metrics is not null && ReferenceEquals(Git, ExternalCommandAdapters.Git)
            ? ExternalCommandAdapters.ObservedGit(Metrics)
            : Git;
}
