using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// Explicit Roslyn project acquisition for one repository command scope. Discovery of SDK-style project files stays in
/// <see cref="RepositorySession"/> (cheap filesystem traversal); this dependency decides how a discovered project file
/// becomes a Roslyn <see cref="Project"/> and which workspace owns it. The session disposes the workspace it created.
/// </summary>
internal sealed record ProjectAcquisition(Func<Workspace> CreateWorkspace, Func<Workspace, string, Project> OpenProject)
{
    /// <summary>Real SDK acquisition: MSBuild loads the project with its references, conditional symbols and Compile items.</summary>
    internal static readonly ProjectAcquisition Sdk = new(
        () =>
        {
            RoslynWorkspaceRegistration.EnsureRegistered();
            return MSBuildWorkspace.Create(new Dictionary<string, string> { ["DesignTimeBuild"] = "true" });
        },
        (workspace, projectFile) => ((MSBuildWorkspace)workspace).OpenProjectAsync(projectFile).GetAwaiter().GetResult()
    );
}
