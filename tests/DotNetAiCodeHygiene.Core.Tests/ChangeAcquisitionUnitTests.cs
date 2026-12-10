
using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>The consolidated Git acquisition and patch parsing against scripted Git output: command shape, constant process count and parsing edge cases.</summary>
[Category("Unit")]
public sealed class ChangeAcquisitionUnitTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    private sealed class ScriptedGit(
        string raw,
        string patch,
        string untracked,
        int resolveExit = 0
    )
    {
        internal List<string[]> Calls { get; } = [];

        internal ExternalCommandResult Run(string workingDirectory, IReadOnlyList<string> arguments)
        {
            Calls.Add([.. arguments]);

            if (arguments[0] == "rev-parse")
            {
                return resolveExit == 0 ? new(0, Commit + "\n", "") : new(128, "", "fatal: bad revision");
            }

            if (arguments.Contains("--raw"))
            {
                return new(0, raw, "");
            }

            if (arguments.Contains("--unified=0"))
            {
                return new(0, patch, "");
            }

            if (arguments[0] == "ls-files")
            {
                return new(0, untracked, "");
            }

            throw new InvalidOperationException("Unscripted Git command: " + string.Join(' ', arguments));
        }
    }

    private static string Raw(params (char Status, string Path)[] entries) =>
        string.Concat(entries.Select(entry => $":100644 100644 aaaaaaa bbbbbbb {entry.Status}\0{entry.Path}\0"));

    private static string Patch(string path, int line) =>
        $"diff --git a/{path} b/{path}\nindex 1..2 100644\n--- a/{path}\n+++ b/{path}\n@@ -{line} +{line} @@\n-old\n+new\n";

    [Test]
    public async Task ProcessCountIsFourAndIndependentOfTheNumberOfChangedFiles()
    {
        foreach (int count in new[] { 1, 40 })
        {
            string[] paths = Enumerable.Range(0, count).Select(index => $"src/File{index}.cs").ToArray();

            ScriptedGit git = new(
                Raw(paths.Select(path => ('M', path)).ToArray()),
                string.Concat(paths.Select(path => Patch(path, 3))),
                ""
            );

            ChangeSet set = GitChangeReader.Read(git.Run, Path.GetTempPath(), "main");

            await Assert.That(git.Calls.Count).IsEqualTo(4);
            await Assert.That(set.Files.Count).IsEqualTo(count);
            await Assert.That(set.BaseCommit).IsEqualTo(Commit);
        }
    }

    [Test]
    public async Task RefIsResolvedAfterAnEndOfOptionsMarkerAndAnInvalidRefStopsBeforeAnyDiff()
    {
        ScriptedGit good = new("", "", "");

        _ = GitChangeReader.Read(good.Run, Path.GetTempPath(), "--upload-pack=evil");

        await Assert.That(good.Calls[0]).IsEquivalentTo(
            new[] { "rev-parse", "--verify", "--end-of-options", "--upload-pack=evil^{commit}" }
        );

        ScriptedGit bad = new("", "", "", resolveExit: 128);
        ProductException? error = null;

        try
        {
            _ = GitChangeReader.Read(bad.Run, Path.GetTempPath(), "no-such-ref");
        }
        catch (ProductException e)
        {
            error = e;
        }

        await Assert.That(error!.Message).Contains("no-such-ref");
        await Assert.That(bad.Calls.Count).IsEqualTo(1);
    }

    [Test]
    public async Task MissingGitIsAnEnvironmentErrorAndAnEmptyDeltaIsClean()
    {
        EnvironmentException? missing = null;

        try
        {
            _ = GitChangeReader.Read(
                (_, _) => throw new System.ComponentModel.Win32Exception("not found"),
                Path.GetTempPath(),
                "main"
            );
        }
        catch (EnvironmentException e)
        {
            missing = e;
        }

        await Assert.That(missing).IsNotNull();
        await Assert.That(GitChangeReader.Read(new ScriptedGit("", "", "").Run, Path.GetTempPath(), "main").IsEmpty).IsTrue();
    }

    [Test]
    public async Task UntrackedSourceIsAWholeFileAdditionAndNonSourceUntrackedFilesCarryNoHunks()
    {
        string root = ControlledDependencies.CreateRepository("hygiene-untracked");

        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src"));
            await File.WriteAllTextAsync(Path.Combine(root, "src", "New.cs"), "class A { }\nclass B { }\n");

            ScriptedGit git = new("", "", "src/New.cs\0notes.txt\0");
            ChangeSet set = GitChangeReader.Read(git.Run, root, "main");

            SourceChange source = set.Find("src/New.cs")!;

            await Assert.That(source.Kind).IsEqualTo(ChangeKind.Added);
            await Assert.That(source.Untracked).IsTrue();
            await Assert.That(source.Hunks.Single().AddedLines).IsEquivalentTo(new[] { "class A { }", "class B { }" });
            await Assert.That(set.Find("notes.txt")!.Hunks).IsEmpty();
        }
        finally
        {
            ControlledDependencies.DeleteTree(root);
        }
    }

    [Test]
    public async Task StagedDeletionRecreatedAsAnUntrackedFileBecomesOneWholeFileModification()
    {
        string root = ControlledDependencies.CreateRepository("hygiene-recreated");

        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src"));
            await File.WriteAllTextAsync(Path.Combine(root, "src", "A.cs"), "class Recreated { }\n");

            string deletePatch = "diff --git a/src/A.cs b/src/A.cs\ndeleted file mode 100644\n--- a/src/A.cs\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-class Old1 { }\n-class Old2 { }\n";
            ScriptedGit git = new(Raw(('D', "src/A.cs")), deletePatch, "src/A.cs\0");
            SourceChange change = GitChangeReader.Read(git.Run, root, "main").Find("src/A.cs")!;

            await Assert.That(change.Kind).IsEqualTo(ChangeKind.Modified);

            ChangeHunk hunk = change.Hunks.Single();

            await Assert.That(hunk.RemovedLines).IsEquivalentTo(new[] { "class Old1 { }", "class Old2 { }" });
            await Assert.That(hunk.AddedLines).IsEquivalentTo(new[] { "class Recreated { }" });
        }
        finally
        {
            ControlledDependencies.DeleteTree(root);
        }
    }

    [Test]
    public async Task UnsafeOrDisagreeingGitOutputFailsInsteadOfDroppingChanges()
    {
        ProductException? unsafePath = null, disagreement = null, truncated = null;

        try
        {
            _ = GitChangeReader.Read(
                new ScriptedGit(Raw(('M', "../outside.cs")), "", "").Run,
                Path.GetTempPath(),
                "main"
            );
        }
        catch (ProductException e)
        {
            unsafePath = e;
        }

        try
        {
            _ = GitChangeReader.Read(
                new ScriptedGit(Raw(('M', "src/A.cs")), Patch("src/B.cs", 1), "").Run,
                Path.GetTempPath(),
                "main"
            );
        }
        catch (ProductException e)
        {
            disagreement = e;
        }

        try
        {
            _ = GitChangeReader.Read(
                new ScriptedGit(
                    Raw(('M', "src/A.cs")),
                    "diff --git a/src/A.cs b/src/A.cs\n--- a/src/A.cs\n+++ b/src/A.cs\n@@ -1,3 +1,3 @@\n-a\n+b\n",
                    ""
                ).Run,
                Path.GetTempPath(),
                "main"
            );
        }
        catch (ProductException e)
        {
            truncated = e;
        }

        await Assert.That(unsafePath!.Message).Contains("unsafe repository path");
        await Assert.That(disagreement!.Message).Contains("disagree");
        await Assert.That(truncated!.Message).Contains("incomplete");
    }

    [Test]
    public async Task PatchParserDecodesQuotedUtf8PathsAndHandlesNoNewlineMarkersAndPureDeletions()
    {
        string patch = "diff --git \"a/src/\\303\\244.cs\" \"b/src/\\303\\244.cs\"\n--- \"a/src/\\303\\244.cs\"\n+++ \"b/src/\\303\\244.cs\"\n@@ -2 +2 @@\n-x\n\\ No newline at end of file\n+y\n\\ No newline at end of file\n@@ -5,2 +4,0 @@\n-gone1\n-gone2\n";
        GitPatchParser.Section section = GitPatchParser.Parse(patch).Single();

        await Assert.That(section.Path).IsEqualTo("src/ä.cs");
        await Assert.That(section.Hunks.Count).IsEqualTo(2);
        await Assert.That(section.Hunks[0].RemovedLines).IsEquivalentTo(new[] { "x" });
        await Assert.That(section.Hunks[0].AddedLines).IsEquivalentTo(new[] { "y" });
        await Assert.That(section.Hunks[1].New).IsEqualTo(new LineRange(4, 0));
        await Assert.That(section.Hunks[1].RemovedLines.Count).IsEqualTo(2);
    }
}
