namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// The expensive external dependencies of one Hygiene command scope, passed explicitly by constructor. Production uses
/// the real Git, MSBuild evaluation and SDK project adapters; unit tests supply controlled outcomes or in-memory projects
/// while running the same product logic. Nothing here is global or environment-selected.
/// </summary>
internal sealed record HygieneDependencies(GitCommandRunner Git, MSBuildEvaluationRunner Evaluate, ProjectAcquisition Projects)
{
    internal static readonly HygieneDependencies Production = new(ExternalCommandAdapters.Git, ExternalCommandAdapters.MSBuild, ProjectAcquisition.Sdk);
}
