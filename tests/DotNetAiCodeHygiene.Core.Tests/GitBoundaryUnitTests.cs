using Win32Exception = System.ComponentModel.Win32Exception;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Unit coverage of the Hygiene Git interoperability boundary with controlled command outcomes. Real Git process
/// behavior (status/diff/merge-base semantics on a real repository) is verified by the Git Interop fixture, not here.
/// Every invocation must be scripted; an unexpected Git command fails the test.
/// </summary>
[Category("Unit")]
public sealed class GitBoundaryUnitTests
{
    [Test]
    public async Task TargetsAndChangedLinesFollowTypedRepositoryFacts()
    {
        string root = NewDirectory();

        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src"));
            await File.WriteAllTextAsync(Path.Combine(root, "src", "New.cs"), "public class New { }\n");

            await File.WriteAllTextAsync(
                Path.Combine(root, "src", "Old.cs"),
                "public class Old\n{\n    public void Changed() { }\n}\n"
            );

            string head = new('1', 40);

            RepositoryBoundary facts = new(
                Head: () => head,
                Status: () => [
                    new RepositoryPathStatus("src/New.cs", IsUntracked: true, IsDeleted: false),
                    new RepositoryPathStatus("src/Old.cs", IsUntracked: false, IsDeleted: false),
                    new RepositoryPathStatus("src/Gone.cs", IsUntracked: false, IsDeleted: true)
                ],
                MergeBase: reference => throw new ProductException("unexpected merge base " + reference),
                PathsChangedSince: _ => [],
                Hunks: (reference, relative) => reference == head && relative == "src/Old.cs"
                    ? [new ChangedHunk(3, 1)]
                    : throw new InvalidOperationException("unexpected hunk request"),
                Branch: () => "main",
                StagedIdentity: () => "",
                HasMergeBase: _ => false,
                RemoteHead: () => "",
                ReferenceCommit: _ => ""
            );

            using RepositorySession session = new(root, ControlledDependencies.TypedFacts(facts));

            // Deleted status entries never become targets; the untracked and modified .cs files do.
            string[] targets = session.ResolveTargets([], changed: true);

            await Assert.That(targets).IsEquivalentTo(
                [Path.Combine(root, "src", "New.cs"), Path.Combine(root, "src", "Old.cs")]
            );

            // The modified line of Old.cs is the third line of the typed hunk; the untracked file is fully changed.
            Dictionary<string, HashSet<int>> lines = session.ChangedLineNumbers(
                ["src/Old.cs", "src/New.cs"],
                true,
                null
            );

            await Assert.That(lines["src/Old.cs"].Order().ToArray()).IsEquivalentTo(new[] { 3 });
            await Assert.That(lines["src/New.cs"].Order().ToArray()).IsEquivalentTo(new[] { 1 });
            await Assert.That(session.HeadId()).IsEqualTo(head);
        }
        finally
        {
            DeleteTree(root);
        }
    }

    [Test]
    public async Task UnbornHeadIsReportedDistinctlyFromMissingGitAndInvalidRef()
    {
        string root = NewDirectory();

        try
        {
            ScriptedGit unborn = new(
                ("rev-parse --verify HEAD", new ExternalCommandResult(128, "", "fatal: Needed a single revision"))
            );

            using RepositorySession unbornSession = new(root, Dependencies(unborn));

            await Assert.That(unbornSession.HeadId()).IsEqualTo("UNBORN");

            ScriptedGit missing = new(static (_, _) => throw new Win32Exception("git not found"));
            using RepositorySession missingSession = new(root, Dependencies(missing));

            await Assert.That(() => missingSession.HeadId()).Throws<EnvironmentException>();

            ScriptedGit invalid = new(
                ("merge-base missing-ref HEAD", new ExternalCommandResult(
                    128,
                    "",
                    "fatal: Not a valid object name missing-ref"
                ))
            );

            using RepositorySession invalidSession = new(root, Dependencies(invalid));

            await Assert.That(() => invalidSession.MergeBase("missing-ref")).Throws<ProductException>().WithMessageContaining(
                "missing-ref"
            );
        }
        finally
        {
            DeleteTree(root);
        }
    }

    [Test]
    public async Task ChangedTargetsUseNulDelimitedStatusAndSkipDeletions()
    {
        string root = NewDirectory();

        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src"));
            await File.WriteAllTextAsync(Path.Combine(root, "src", "New.cs"), "public class New { }");
            await File.WriteAllTextAsync(Path.Combine(root, "src", "Old.cs"), "public class Old { }");

            // Deleted paths no longer exist on disk and must not become targets.
            ScriptedGit git = new(
                ("status --porcelain -z --untracked-files=all",
                    new ExternalCommandResult(0, "?? src/New.cs\0 M src/Old.cs\0 D src/Gone.cs\0", ""))
            );

            using RepositorySession session = new(root, Dependencies(git));

            string[] targets = session.ResolveTargets([], changed: true);

            await Assert.That(targets).IsEquivalentTo(
                [Path.Combine(root, "src", "New.cs"), Path.Combine(root, "src", "Old.cs")]
            );

            await Assert.That(git.Calls.Count).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(root);
        }
    }

    [Test]
    public async Task ChangedTargetsFailClosedWhenGitIsUnavailable()
    {
        string root = NewDirectory();

        try
        {
            ScriptedGit git = new(static (_, _) => throw new Win32Exception("git not found"));
            using RepositorySession session = new(root, Dependencies(git));

            await Assert.That(() => session.ResolveTargets([], changed: true)).Throws<EnvironmentException>().WithMessageContaining(
                "Git is unavailable"
            );
        }
        finally
        {
            DeleteTree(root);
        }
    }

    [Test]
    public async Task CommittedBaseResolvesMergeBaseOnceAndUsesItsDiff()
    {
        string root = NewDirectory();

        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src"));
            await File.WriteAllTextAsync(Path.Combine(root, "src", "Api.cs"), "public class Api { }");

            ScriptedGit git = new(
                ("merge-base origin/main HEAD", new ExternalCommandResult(0, "0123456789abcdef\n", "")),
                ("diff --name-only --no-renames --diff-filter=ACMRTUXB -z 0123456789abcdef --", new ExternalCommandResult(
                    0,
                    "src/Api.cs\0",
                    ""
                )),
                ("status --porcelain -z --untracked-files=all", new ExternalCommandResult(0, "", ""))
            );

            using RepositorySession session = new(root, Dependencies(git));

            string[] changed = session.ChangedPaths(changed: false, baseRef: "origin/main");

            await Assert.That(changed).IsEquivalentTo(["src/Api.cs"]);

            await Assert.That(git.Calls.Count(call => call.StartsWith("merge-base", StringComparison.Ordinal))).IsEqualTo(
                1
            );
        }
        finally
        {
            DeleteTree(root);
        }
    }

    /// <summary>Scripted Git with SDK evaluation and project acquisition that fail if reached: these tests cover Git facts only.</summary>
    private static HygieneDependencies Dependencies(ScriptedGit git) =>
        new(
            git.Run,
            static (_, _) => throw new InvalidOperationException(
                "Unexpected SDK evaluation in a Git boundary unit test."
            ),
            new ProjectAcquisition(
                () => throw new InvalidOperationException("Unexpected workspace in a Git boundary unit test."),
                (_, _) => throw new InvalidOperationException("Unexpected project load in a Git boundary unit test.")
            )
        );

    private static string NewDirectory()
    {
        string root = Path.Combine(Path.GetTempPath(), "hygiene-git-boundary-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteTree(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>Fails any Git invocation that was not explicitly scripted, so no real process can run unnoticed.</summary>
    private sealed class ScriptedGit
    {
        private readonly Func<string, IReadOnlyList<string>, ExternalCommandResult> handler;
        private readonly List<string> calls = [];

        public ScriptedGit(params (string Command, ExternalCommandResult Result)[] script)
        {
            handler = (_, arguments) =>
            {
                string command = string.Join(' ', arguments);

                calls.Add(command);

                foreach ((string scripted, ExternalCommandResult result) in script)
                {
                    if (scripted == command)
                    {
                        return result;
                    }
                }

                throw new InvalidOperationException("Unscripted Git invocation: " + command);
            };
        }

        public ScriptedGit(Func<string, IReadOnlyList<string>, ExternalCommandResult> handler)
        {
            this.handler = (directory, arguments) =>
            {
                calls.Add(string.Join(' ', arguments));
                return handler(directory, arguments);
            };
        }

        public IReadOnlyList<string> Calls => calls;

        public ExternalCommandResult Run(string workingDirectory, IReadOnlyList<string> arguments) =>
            handler(workingDirectory, arguments);
    }
}
