using System.Diagnostics;
using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Real Git through disposable repositories. Expectations are independent: the files and edits are written by the test, so the
/// exact paths, kinds and line ranges are known, and the consolidated acquisition must report them with exactly four processes.
/// </summary>
[Category("Interop")]
public sealed class GitInteropTests
{
    private sealed class Repo : IDisposable
    {
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "hygiene-git-" + Guid.NewGuid().ToString("N"));

        internal int GitCalls;

        internal Repo()
        {
            Directory.CreateDirectory(Root);
            Git("init", "-q", "-b", "main");
            Git("config", "user.email", "fixture@example.invalid");
            Git("config", "user.name", "Fixture");
            Git("config", "core.autocrlf", "false");
        }

        internal string Git(params string[] arguments)
        {
            ProcessStartInfo start = new("git") {
                WorkingDirectory = Root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };

            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using Process process = Process.Start(start)!;
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();

            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("git " + string.Join(' ', arguments) + " failed: " + error);
            }

            return output.Trim();
        }

        internal void Write(string path, string text)
        {
            string full = Path.Combine(Root, path);

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        internal string Commit(string message)
        {
            Git("add", "-A");
            Git("commit", "-q", "-m", message);
            return Git("rev-parse", "HEAD");
        }

        /// <summary>The production Git adapter, counting every launch.</summary>
        internal GitCommandRunner Runner() => (cwd, arguments) =>
        {
            Interlocked.Increment(ref GitCalls);
            return ExternalCommandAdapters.Git(cwd, arguments);
        };

        internal ChangeSet Read(string reference) => GitChangeReader.Read(Runner(), Root, reference);

        public void Dispose() => ControlledDependencies.DeleteTree(Root);
    }

    private static string Lines(int count, string prefix = "line") =>
        string.Concat(Enumerable.Range(1, count).Select(index => $"{prefix}{index}\n"));

    [Test]
    public async Task DifferentialBaseIsTheExactCommitNotTheMergeBaseOfDivergedHistory()
    {
        using Repo repo = new();

        repo.Write("src/A.cs", Lines(3));

        string root = repo.Commit("base");

        repo.Git("checkout", "-q", "-b", "feature");
        repo.Write("src/A.cs", Lines(3).Replace("line2", "feature2"));
        repo.Commit("feature edit");
        repo.Git("checkout", "-q", "main");
        repo.Write("src/MainOnly.cs", "class MainOnly { }\n");

        string main = repo.Commit("main only");

        repo.Git("checkout", "-q", "feature");

        ChangeSet set = repo.Read("main");

        await Assert.That(set.BaseCommit).IsEqualTo(main);

        await Assert.That(set.Files.Select(file => (file.Path, file.Kind)).ToArray()).IsEquivalentTo(
            new[] { ("src/A.cs", ChangeKind.Modified), ("src/MainOnly.cs", ChangeKind.Deleted) }
        );

        ChangeHunk hunk = set.Find("src/A.cs")!.Hunks.Single();

        await Assert.That(hunk.New).IsEqualTo(new LineRange(2, 1));
        await Assert.That(hunk.AddedLines).IsEquivalentTo(new[] { "feature2" });
        await Assert.That(hunk.RemovedLines).IsEquivalentTo(new[] { "line2" });
        await Assert.That(root).IsNotEqualTo(main);
    }

    [Test]
    public async Task WorkingTreeDeltaCombinesStagedUnstagedUntrackedDeletedAndRenamedPathsAsNetChanges()
    {
        using Repo repo = new();

        repo.Write("src/Staged.cs", Lines(3));
        repo.Write("src/Cancelled.cs", Lines(3));
        repo.Write("src/Gone.cs", Lines(2));
        repo.Write("src/Old Name.cs", Lines(2));
        repo.Write("src/Binary.cs", "text\n");
        repo.Write("src/NoNewline.cs", "a\nb");
        repo.Write("src/Mode.cs", Lines(1));

        string commit = repo.Commit("base");

        repo.Write("src/Staged.cs", Lines(3).Replace("line3", "staged3"));
        repo.Git("add", "src/Staged.cs");
        repo.Write("src/Staged.cs", Lines(3).Replace("line3", "staged3").Replace("line1", "unstaged1"));
        repo.Write("src/Cancelled.cs", Lines(3).Replace("line2", "temp"));
        repo.Git("add", "src/Cancelled.cs");
        repo.Write("src/Cancelled.cs", Lines(3));
        repo.Git("rm", "-q", "src/Gone.cs");
        repo.Git("mv", "src/Old Name.cs", "src/Ünïcode Name.cs");
        repo.Write("src/-dash.cs", "class Dash { }\n");
        repo.Write("src/Empty.cs", "");
        repo.Write("src/Untracked.cs", "class U { }\n");
        File.WriteAllBytes(Path.Combine(repo.Root, "src", "Binary.cs"), [0, 1, 2, 0, 255]);
        repo.Write("src/NoNewline.cs", "a\nc");
        repo.Git("update-index", "--chmod=+x", "src/Mode.cs");

        ChangeSet set = repo.Read("HEAD");

        (string, ChangeKind) Entry(string path) => (path, set.Find(path)!.Kind);

        await Assert.That(set.BaseCommit).IsEqualTo(commit);
        await Assert.That(set.Find("src/Cancelled.cs")).IsNull();
        await Assert.That(Entry("src/Staged.cs")).IsEqualTo(("src/Staged.cs", ChangeKind.Modified));

        await Assert.That(set.Find("src/Staged.cs")!.Hunks.Select(hunk => hunk.New.Start).Order().ToArray()).IsEquivalentTo(
            new[] { 1, 3 }
        );

        await Assert.That(Entry("src/Gone.cs")).IsEqualTo(("src/Gone.cs", ChangeKind.Deleted));
        await Assert.That(Entry("src/Old Name.cs")).IsEqualTo(("src/Old Name.cs", ChangeKind.Deleted));
        await Assert.That(Entry("src/Ünïcode Name.cs")).IsEqualTo(("src/Ünïcode Name.cs", ChangeKind.Added));
        await Assert.That(Entry("src/-dash.cs")).IsEqualTo(("src/-dash.cs", ChangeKind.Added));
        await Assert.That(set.Find("src/-dash.cs")!.Untracked).IsTrue();
        await Assert.That(set.Find("src/Empty.cs")!.Hunks).IsEmpty();

        await Assert.That(set.Find("src/Untracked.cs")!.Hunks.Single().AddedLines).IsEquivalentTo(
            new[] { "class U { }" }
        );

        await Assert.That(set.Find("src/Binary.cs")!.HasTextualChange).IsFalse();
        await Assert.That(set.Find("src/Mode.cs")!.HasTextualChange).IsFalse();

        ChangeHunk noNewline = set.Find("src/NoNewline.cs")!.Hunks.Single();

        await Assert.That(noNewline.RemovedLines).IsEquivalentTo(new[] { "b" });
        await Assert.That(noNewline.AddedLines).IsEquivalentTo(new[] { "c" });
    }

    [Test]
    public async Task StagedDeletionRecreatedAsAnUntrackedFileIsOneWholeFileModification()
    {
        using Repo repo = new();

        repo.Write("src/A.cs", "class Old1 { }\nclass Old2 { }\n");
        repo.Commit("base");
        repo.Git("rm", "-q", "--cached", "src/A.cs");
        repo.Write("src/A.cs", "class Recreated { }\n");

        SourceChange change = repo.Read("HEAD").Find("src/A.cs")!;

        await Assert.That(change.Kind).IsEqualTo(ChangeKind.Modified);

        await Assert.That(change.Hunks.Single().RemovedLines).IsEquivalentTo(
            new[] { "class Old1 { }", "class Old2 { }" }
        );

        await Assert.That(change.Hunks.Single().AddedLines).IsEquivalentTo(new[] { "class Recreated { }" });
    }

    [Test]
    public async Task ProcessCountStaysFourWhenTheChangedFileCountGrowsAndACleanDeltaIsEmpty()
    {
        using Repo repo = new();

        for (int index = 0; index < 25; index++)
        {
            repo.Write($"src/F{index}.cs", Lines(5));
        }

        repo.Commit("base");

        _ = repo.Read("HEAD");
        await Assert.That(repo.GitCalls).IsEqualTo(4);
        await Assert.That(repo.Read("HEAD").IsEmpty).IsTrue();

        repo.GitCalls = 0;

        for (int index = 0; index < 3; index++)
        {
            repo.Write($"src/F{index}.cs", Lines(5).Replace("line3", "edited"));
        }

        ChangeSet few = repo.Read("HEAD");
        int fewCalls = repo.GitCalls;

        repo.GitCalls = 0;

        for (int index = 0; index < 25; index++)
        {
            repo.Write($"src/F{index}.cs", Lines(5).Replace("line3", "edited"));
        }

        ChangeSet many = repo.Read("HEAD");

        await Assert.That(few.Files.Count).IsEqualTo(3);
        await Assert.That(many.Files.Count).IsEqualTo(25);
        await Assert.That(fewCalls).IsEqualTo(4);
        await Assert.That(repo.GitCalls).IsEqualTo(4);
    }

    [Test]
    public async Task InvalidRefFailsWithoutFallbackAndALeadingDashRefIsNeverTreatedAsAnOption()
    {
        using Repo repo = new();

        repo.Write("src/A.cs", Lines(1));
        repo.Commit("base");

        foreach (string reference in new[] { "no-such-ref", "--version", "refs/remotes/origin/missing" })
        {
            repo.GitCalls = 0;

            ProductException? error = null;

            try
            {
                _ = repo.Read(reference);
            }
            catch (ProductException e)
            {
                error = e;
            }

            await Assert.That(error).IsNotNull();
            await Assert.That(repo.GitCalls).IsEqualTo(1);
        }
    }
}
