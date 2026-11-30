namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// The expensive external dependencies of one Hygiene command scope, passed explicitly by constructor. Production uses
/// the real Git, MSBuild evaluation and SDK project adapters; unit tests supply controlled outcomes or in-memory projects
/// while running the same product logic. Nothing here is global or environment-selected.
/// </summary>
internal sealed record HygieneDependencies(
    GitCommandRunner Git,
    MSBuildEvaluationRunner Evaluate,
    ProjectAcquisition Projects,
    Func<string, RepositoryBoundary>? Repository = null,
    Func<string, ProjectEvaluator>? Effective = null)
{
    internal static readonly HygieneDependencies Production = new(ExternalCommandAdapters.Git, ExternalCommandAdapters.MSBuild, ProjectAcquisition.Sdk);

    /// <summary>Typed repository facts for one repository root: supplied directly by controlled tests, otherwise the real Git adapter.</summary>
    internal RepositoryBoundary RepositoryFor(string root) => Repository?.Invoke(root) ?? GitRepositoryAdapter.For(Git, root);

    /// <summary>Typed effective SDK evaluation for one repository root: supplied directly by controlled tests, otherwise the real MSBuild adapter.</summary>
    internal ProjectEvaluator EffectiveFor(string root) => Effective?.Invoke(root) ?? MSBuildEvaluationAdapter.For(Evaluate, Path.GetFullPath(root));
}
