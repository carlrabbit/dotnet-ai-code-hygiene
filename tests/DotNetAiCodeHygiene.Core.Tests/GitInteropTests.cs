using System.Diagnostics;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Real Git interoperability through one disposable repository: a base commit, a feature branch that diverges from a
/// main-only commit, a staged change, a working-tree change, an untracked file, a deletion, a rename and a spaced path.
/// The real Git adapter supplies every fact; the SDK boundary is controlled and not used, so the fixture starts no MSBuild.
/// Expectations are independent: commit identities are captured from Git at setup, and line numbers and paths are the
/// ones the fixture writes. Product policy stays in Unit tests; this class checks only what Git itself reports.
/// </summary>
[Category("Interop")]
public sealed class GitInteropTests
{
    [Test]
    public async Task RealGitFactsMatchTheIndependentlyKnownFixtureState()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-git-interop-" + Guid.NewGuid().ToString("N"));
        string unborn = Path.Combine(Path.GetTempPath(), "hygiene-git-unborn-" + Guid.NewGuid().ToString("N"));

        try
        {
            string baseCommit = BuildRepository(repo);
            string featureCommit = Git(repo, "rev-parse", "HEAD");

            using RepositorySession session = new(repo, ControlledDependencies.WithGit(ExternalCommandAdapters.Git));

            // Dirty state against HEAD: modified, staged, untracked and the rename target; the deleted files are not targets.
            string[] dirty = session.ChangedPaths(true, null);

            await Assert.That(dirty).IsEquivalentTo(
                new[] {
                    "src/A.cs",
                    "src/NewName.cs",
                    "src/Spaced Name.cs",
                    "src/nested/B.cs",
                    "src/nested/Untracked.cs"
                }
            );

            // Committed base: the merge base with the diverged main-only commit is the base commit, so main's own file is absent,
            // while the feature commit and the working-tree changes since that base are present.
            await Assert.That(session.MergeBase("main")).IsEqualTo(baseCommit);

            await Assert.That(session.ChangedPaths(false, "main")).IsEquivalentTo(
                new[] {
                    "src/A.cs",
                    "src/Feature.cs",
                    "src/NewName.cs",
                    "src/Spaced Name.cs",
                    "src/nested/B.cs",
                    "src/nested/Untracked.cs"
                }
            );

            string invalidBaseMessage = string.Empty;

            try
            {
                _ = session.MergeBase("no-such-ref");
            }
            catch (ProductException error)
            {
                invalidBaseMessage = error.Message;
            }

            await Assert.That(invalidBaseMessage).Contains("no-such-ref");

            // Hunks against HEAD: a single modified line, and every line of an untracked file.
            Dictionary<string, HashSet<int>> hunks = session.ChangedLineNumbers(
                ["src/A.cs", "src/nested/Untracked.cs"],
                true,
                null
            );

            await Assert.That(hunks["src/A.cs"].Order().ToArray()).IsEquivalentTo(new[] { 3 });
            await Assert.That(hunks["src/nested/Untracked.cs"].Order().ToArray()).IsEquivalentTo(new[] { 1, 2, 3 });

            // Reread: HEAD is the feature commit from setup, and a new real commit is observed by the next read.
            await Assert.That(session.HeadId()).IsEqualTo(featureCommit);
            Git(repo, "add", "-A");
            Git(repo, "commit", "-q", "-m", "checkpoint");

            string checkpoint = Git(repo, "rev-parse", "HEAD");

            await Assert.That(session.HeadId()).IsEqualTo(checkpoint);
            await Assert.That(checkpoint == featureCommit).IsFalse();

            // Unborn repository: HEAD is reported as unborn, distinct from a missing ref or a missing Git executable.
            Directory.CreateDirectory(unborn);
            Git(unborn, "init", "-q");

            using RepositorySession unbornSession = new(
                unborn,
                ControlledDependencies.WithGit(ExternalCommandAdapters.Git)
            );

            await Assert.That(unbornSession.HeadId()).IsEqualTo("UNBORN");
        }
        finally
        {
            DeleteTree(repo);
            DeleteTree(unborn);
        }
    }

    /// <summary>Creates base, main-only and feature commits, then the dirty working-tree state; returns the base commit.</summary>
    /// <summary>
    /// Real Git interpretation of the state-ignore rule Hygiene uses: runtime state under <c>.hygiene/.state</c> is ignored, while the
    /// durable review handoff directory is not. Verified with real <c>git check-ignore</c> in a fresh disposable repository.
    /// </summary>
    [Test]
    public async Task StateIgnoreRuleIsInterpretedByGitAndHandoffsRemainVisible()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-git-ignore-interop-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            Git(repo, "init", "-q", "-b", "main");
            await File.WriteAllTextAsync(Path.Combine(repo, ".gitignore"), "**/bin/\n**/obj/\n**/.hygiene/.state/\n");

            await Assert.That(GitExitCode(repo, "check-ignore", "--quiet", ".hygiene/.state/latest-run.json")).IsEqualTo(
                0
            );

            await Assert.That(GitExitCode(repo, "check-ignore", "--quiet", ".hygiene/reviews/B-34/request.json")).IsEqualTo(
                1
            );
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    /// <summary>
    /// Checkpoint reread through the real adapter: HEAD and the staged identity are read again after a real index change and a
    /// real commit. The autonomous checkpoint depends on these facts being live, not captured once at the start of a run.
    /// </summary>
    [Test]
    public async Task CheckpointFactsAreRereadAfterRealIndexAndHeadChanges()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-git-reread-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            Git(repo, "init", "-q", "-b", "main");
            Git(repo, "config", "user.email", "fixture@example.invalid");
            Git(repo, "config", "user.name", "Git Interop");
            await File.WriteAllTextAsync(Path.Combine(repo, "Api.cs"), "public class Api { }\n");
            Git(repo, "add", "-A");
            Git(repo, "commit", "-q", "-m", "checkpoint");

            RepositoryBoundary boundary = GitRepositoryAdapter.For(ExternalCommandAdapters.Git, repo);
            string head = boundary.Head();

            await Assert.That(boundary.StagedIdentity()).IsEmpty();

            await File.WriteAllTextAsync(Path.Combine(repo, "Api.cs"), "public class Api { public int Value => 1; }\n");
            Git(repo, "add", "Api.cs");
            await Assert.That(boundary.StagedIdentity()).IsNotEmpty();
            await Assert.That(boundary.Head()).IsEqualTo(head);

            Git(repo, "commit", "-q", "-m", "staged change");
            await Assert.That(boundary.Head()).IsNotEqualTo(head);
            await Assert.That(boundary.StagedIdentity()).IsEmpty();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    private static int GitExitCode(string directory, params string[] arguments)
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;

        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }

    private static string BuildRepository(string repo)
    {
        Directory.CreateDirectory(Path.Combine(repo, "src", "nested"));
        Git(repo, "init", "-q", "-b", "main");
        Git(repo, "config", "user.email", "fixture@example.invalid");
        Git(repo, "config", "user.name", "Git Interop Fixture");
        File.WriteAllText(Path.Combine(repo, "src", "A.cs"), "public class A\n{\n    public void Stable() { }\n}\n");
        File.WriteAllText(Path.Combine(repo, "src", "nested", "B.cs"), "public class B { }\n");
        File.WriteAllText(Path.Combine(repo, "src", "Deleted.cs"), "public class Deleted { }\n");
        File.WriteAllText(Path.Combine(repo, "src", "OldName.cs"), "public class Renamed { }\n");
        File.WriteAllText(Path.Combine(repo, "src", "Spaced Name.cs"), "public class Spaced { }\n");
        Git(repo, "add", "-A");
        Git(repo, "commit", "-q", "-m", "base");

        string baseCommit = Git(repo, "rev-parse", "HEAD");

        Git(repo, "checkout", "-q", "-b", "feature");
        File.WriteAllText(Path.Combine(repo, "src", "Feature.cs"), "public class Feature { }\n");
        Git(repo, "add", "-A");
        Git(repo, "commit", "-q", "-m", "feature");

        Git(repo, "checkout", "-q", "main");
        File.WriteAllText(Path.Combine(repo, "src", "MainOnly.cs"), "public class MainOnly { }\n");
        Git(repo, "add", "-A");
        Git(repo, "commit", "-q", "-m", "main diverged");
        Git(repo, "checkout", "-q", "feature");

        // Working-tree state on the feature branch.
        File.WriteAllText(Path.Combine(repo, "src", "A.cs"), "public class A\n{\n    public void Changed() { }\n}\n");
        File.WriteAllText(Path.Combine(repo, "src", "nested", "B.cs"), "public class B { public void Staged() { } }\n");
        Git(repo, "add", Path.Combine("src", "nested", "B.cs"));
        File.WriteAllText(Path.Combine(repo, "src", "nested", "Untracked.cs"), "public class Untracked\n{\n}\n");
        File.Delete(Path.Combine(repo, "src", "Deleted.cs"));
        File.Move(Path.Combine(repo, "src", "OldName.cs"), Path.Combine(repo, "src", "NewName.cs"));

        File.WriteAllText(
            Path.Combine(repo, "src", "Spaced Name.cs"),
            "public class Spaced { public void Edited() { } }\n"
        );

        return baseCommit;
    }

    private static string Git(string directory, params string[] arguments)
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();

        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("git " + string.Join(' ', arguments) + ": " + error.Result);
        }

        return output.Result.Trim();
    }

    /// <summary>Git writes read-only object files on Windows; clear the attribute before removing each entry.</summary>
    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, true);
    }
}
