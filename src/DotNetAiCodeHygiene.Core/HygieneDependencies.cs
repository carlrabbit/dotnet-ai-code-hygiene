namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// The expensive external dependencies of one Hygiene command scope, passed explicitly by constructor. Production uses
/// the real Git, MSBuild evaluation, SDK project and dotnet adapters; unit tests supply controlled outcomes or in-memory
/// projects while running the same product logic. Nothing here is global or environment-selected.
/// </summary>
internal sealed record HygieneDependencies(
    GitCommandRunner Git,
    MSBuildEvaluationRunner Evaluate,
    ProjectAcquisition Projects,
    Func<string, RepositoryBoundary>? Repository = null,
    Func<string, ProjectEvaluator>? Effective = null,
    Func<string, Func<string, string[], RewriteResult>>? Formatter = null,
    DotNetCommandRunner? DotNet = null)
{
    internal static readonly HygieneDependencies Production = new(ExternalCommandAdapters.Git, ExternalCommandAdapters.MSBuild, ProjectAcquisition.Sdk);

    /// <summary>Typed repository facts for one repository root: supplied directly by controlled tests, otherwise the real Git adapter.</summary>
    internal RepositoryBoundary RepositoryFor(string root) => Repository?.Invoke(root) ?? GitRepositoryAdapter.For(Git, root);

    /// <summary>Typed effective SDK evaluation for one repository root: supplied directly by controlled tests, otherwise the real MSBuild adapter.</summary>
    internal ProjectEvaluator EffectiveFor(string root) => Effective?.Invoke(root) ?? MSBuildEvaluationAdapter.For(Evaluate, Path.GetFullPath(root));

    /// <summary>
    /// Typed formatter operation outcomes for one repository root: <c>command, paths → result</c>. Controlled tests supply the
    /// changed paths and counts they specify; production delegates to the standalone Autoformat engine.
    /// </summary>
    internal Func<string, string[], RewriteResult> FormatterFor(string root) => Formatter?.Invoke(root) ?? ((command, paths) => new RewriteEngine(root).Rewrite(command, paths));

    /// <summary>Runs one <c>dotnet</c> SDK command (formatter verification) in this scope.</summary>
    internal ExternalCommandResult RunDotNet(string workingDirectory, params string[] arguments) =>
        (DotNet ?? ExternalCommandAdapters.DotNet)(workingDirectory, arguments);
}
