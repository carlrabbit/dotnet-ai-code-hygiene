using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Controlled external dependencies for ordinary Unit tests. Product logic runs unchanged; only the expensive boundaries are
/// replaced: Git answers from a supplied runner (by default none, so an unscripted Git command fails the test) and Roslyn
/// projects are real in-memory workspaces whose documents are real files on disk. The SDK is not started.
/// </summary>
internal static class ControlledDependencies
{
    /// <summary>A repository root marker (root discovery requires a .git entry) without starting Git.</summary>
    internal static string CreateRepository(string prefix)
    {
        string root = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(root, ".git"));
        return root;
    }

    /// <summary>A Git runner that fails the test for any command, for scans that must not touch Git.</summary>
    internal static readonly GitCommandRunner NoGit = (_, arguments) => throw new InvalidOperationException(
        "Git was not scripted: " + string.Join(' ', arguments)
    );

    internal static HygieneDependencies Fixture(ProjectAcquisition projects, GitCommandRunner? git = null) => new(
        git ?? NoGit,
        projects
    );

    internal static HygieneDependencies WithGit(GitCommandRunner git) => new(git, ProjectAcquisition.Sdk);

    internal static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }
}
