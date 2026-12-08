using System.Security.Cryptography;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// The M0050 Git line-ending preflight. The pure contracts decide Git's own <c>ls-files --eol</c> records for either platform; the real Git
/// fixtures prove the refusal, the no-mutation guarantee and the valid binary, no-newline and explicit-fixture cases on the executing platform.
/// </summary>
public sealed class LineEndingPolicyTests
{
    [Test]
    public async Task WindowsNativeTextBinaryNoLineBreakAndExplicitFixtureEntriesPass()
    {
        string[] records =
        [
            Record("lf", "crlf", "", "src/Native.cs"),
            Record("-text", "-text", "", "data.bin"),
            Record("crlf", "crlf", "-text", "fixture/Keep.txt"),
            Record("none", "none", "", "single.txt"),
            Record("lf", "", "text eol=lf", "absent.cs"),
        ];
        await Assert.That(LineEndingPolicy.Evaluate(true, "true", records).Count).IsEqualTo(0);
    }

    [Test]
    public async Task WindowsWorkingTreeLineFeedIsRefusedWithItsPathAndState()
    {
        IReadOnlyList<string> problems = LineEndingPolicy.Evaluate(true, "true", [Record("lf", "lf", "", "src/Wrong.cs")]);
        await Assert.That(problems.Count).IsEqualTo(1);
        await Assert.That(problems[0]).Contains("'src/Wrong.cs' (working lf)");
        await Assert.That(problems[0]).Contains("expected CRLF");
    }

    [Test]
    public async Task WindowsMixedWorkingTreeIsRefused()
    {
        IReadOnlyList<string> problems = LineEndingPolicy.Evaluate(true, "true", [Record("lf", "mixed", "", "src/Mixed.cs")]);
        await Assert.That(problems.Count).IsEqualTo(1);
        await Assert.That(problems[0]).Contains("'src/Mixed.cs' (working mixed)");
    }

    [Test]
    public async Task WindowsIndexThatStoresCrlfIsRefused()
    {
        IReadOnlyList<string> problems = LineEndingPolicy.Evaluate(true, "true", [Record("crlf", "crlf", "", "src/Stored.cs")]);
        await Assert.That(problems.Count).IsEqualTo(1);
        await Assert.That(problems[0]).Contains("'src/Stored.cs' (index crlf)");
    }

    [Test]
    public async Task WindowsRequiresEffectiveAutocrlfTrue()
    {
        IReadOnlyList<string> unset = LineEndingPolicy.Evaluate(true, "", []);
        await Assert.That(unset.Count).IsEqualTo(1);
        await Assert.That(unset[0]).Contains("'unset'");
        IReadOnlyList<string> input = LineEndingPolicy.Evaluate(true, "input", []);
        await Assert.That(input[0]).Contains("'input'");
    }

    [Test]
    public async Task UnixForbidsForcedCrlfCheckoutsButAcceptsNativeLf()
    {
        IReadOnlyList<string> forced = LineEndingPolicy.Evaluate(false, "true", []);
        await Assert.That(forced.Count).IsEqualTo(1);
        await Assert.That(forced[0]).Contains("forces CRLF checkouts");
        await Assert.That(LineEndingPolicy.Evaluate(false, "input", [Record("lf", "lf", "", "src/Native.cs")]).Count).IsEqualTo(0);
        await Assert.That(LineEndingPolicy.Evaluate(false, "", [Record("lf", "crlf", "", "src/Wrong.cs")])[0]).Contains("'src/Wrong.cs' (working crlf)");
    }

    [Test]
    public async Task ContradictoryEolAttributeIsRefusedOnEitherPlatform()
    {
        IReadOnlyList<string> windows = LineEndingPolicy.Evaluate(true, "true", [Record("lf", "crlf", "text eol=lf", "src/Forced.cs")]);
        await Assert.That(windows.Count).IsEqualTo(1);
        await Assert.That(windows[0]).Contains("'src/Forced.cs' (eol=lf)");
        IReadOnlyList<string> unix = LineEndingPolicy.Evaluate(false, "input", [Record("lf", "lf", "text eol=crlf", "src/Forced.cs")]);
        await Assert.That(unix[0]).Contains("(eol=crlf)");
    }

    [Test]
    public async Task ProblemsNameAtMostThreeRepresentativePaths()
    {
        string[] records = [.. Enumerable.Range(1, 5).Select(number => Record("lf", "lf", "", $"src/F{number}.cs"))];
        IReadOnlyList<string> problems = LineEndingPolicy.Evaluate(true, "true", records);
        await Assert.That(problems[0]).Contains("5 tracked text files");
        await Assert.That(problems[0]).Contains("'src/F3.cs'");
        await Assert.That(problems[0]).DoesNotContain("'src/F4.cs'");
        await Assert.That(problems[0]).Contains("and more");
    }

    [Test]
    public async Task UnrecognizedRecordIsAnEnvironmentFailureNotAPass()
    {
        await Assert.That(() => LineEndingPolicy.Evaluate(true, "true", ["not a record"])).Throws<EnvironmentException>();
    }

    [Test]
    public async Task NativeCheckoutPassesWithBinaryAndNoLineBreakEntries()
    {
        string root = CreateGitRoot();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "Native.cs"), "class Native\n{\n}\n");
            File.WriteAllBytes(Path.Combine(root, "data.bin"), [0, 1, 2, 10, 13]);
            File.WriteAllText(Path.Combine(root, "single.txt"), "no line break");
            NativeText.WriteAllText(Path.Combine(root, ".gitattributes"), "* text=auto\n");
            LifecycleTestSupport.CommitAll(root, "native");
            LineEndingPolicy.Require(ExecutionInvocation.Disabled.Root, root);
        }
        finally { DeleteRoot(root); }
    }

    [Test]
    public async Task WrongWorkingTreeLineEndingIsRefusedAndNothingIsWritten()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        string root = CreateGitRoot();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "Native.cs"), "class Native\n{\n}\n");
            // An LF working-tree file that Git stores as LF: the index is valid, the platform working-tree state is not.
            File.WriteAllText(Path.Combine(root, "Wrong.cs"), "class Wrong\n{\n}\n");
            LifecycleTestSupport.CommitAll(root, "wrong");
            Dictionary<string, string> before = Snapshot(root);
            string message = RefusalMessage(() => LineEndingPolicy.Require(ExecutionInvocation.Disabled.Root, root));
            await Assert.That(message).Contains("'Wrong.cs' (working lf)");
            await Assert.That(message).Contains("no changes were made");
            await Assert.That(Snapshot(root)).IsEquivalentTo(before);
        }
        finally { DeleteRoot(root); }
    }

    [Test]
    public async Task EffectiveAutocrlfOtherThanTrueIsRefusedOnWindows()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        string root = CreateGitRoot();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "Native.cs"), "class Native\n{\n}\n");
            LifecycleTestSupport.CommitAll(root, "native");
            LifecycleTestSupport.Git(root, "config", "core.autocrlf", "false");
            string message = RefusalMessage(() => LineEndingPolicy.Require(ExecutionInvocation.Disabled.Root, root));
            await Assert.That(message).Contains("'false'");
        }
        finally { DeleteRoot(root); }
    }

    [Test]
    public async Task ContradictoryEolAttributeInARealRepositoryIsRefused()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        string root = CreateGitRoot();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, ".gitattributes"), "* text=auto\nForced.cs eol=lf\n");
            NativeText.WriteAllText(Path.Combine(root, "Forced.cs"), "class Forced\n{\n}\n");
            LifecycleTestSupport.CommitAll(root, "forced");
            string message = RefusalMessage(() => LineEndingPolicy.Require(ExecutionInvocation.Disabled.Root, root));
            await Assert.That(message).Contains("'Forced.cs' (eol=lf)");
        }
        finally { DeleteRoot(root); }
    }

    [Test]
    public async Task ExplicitNonTextFixtureWithLfIsNotAViolation()
    {
        string root = CreateGitRoot();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, ".gitattributes"), "* text=auto\nfixtures/*.txt -text\n");
            Directory.CreateDirectory(Path.Combine(root, "fixtures"));
            File.WriteAllText(Path.Combine(root, "fixtures", "Expected.txt"), "line one\nline two\n");
            LifecycleTestSupport.CommitAll(root, "fixture");
            LineEndingPolicy.Require(ExecutionInvocation.Disabled.Root, root);
        }
        finally { DeleteRoot(root); }
    }

    [Test]
    public async Task DirectoriesThatAreNotGitRepositoriesAreNotChecked()
    {
        string plain = CreateRoot();
        string fakeGit = CreateRoot();
        try
        {
            File.WriteAllText(Path.Combine(plain, "Plain.cs"), "class Plain\n{\n}\n");
            LineEndingPolicy.Require(ExecutionInvocation.Disabled.Root, plain);
            // An empty .git entry that Git does not accept as a repository is not a checkout to police.
            Directory.CreateDirectory(Path.Combine(fakeGit, ".git"));
            File.WriteAllText(Path.Combine(fakeGit, "Fake.cs"), "class Fake\n{\n}\n");
            LineEndingPolicy.Require(ExecutionInvocation.Disabled.Root, fakeGit);
        }
        finally
        {
            DeleteRoot(plain);
            DeleteRoot(fakeGit);
        }
    }

    [Test]
    public async Task StandaloneNormalizeRefusesBeforeAnyPhaseAndLeavesSourcesUnchanged()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        string root = LifecycleTestSupport.CreateRepository(adopt: false);
        try
        {
            // A tracked source with an LF working-tree line ending is refused before the checkpoint, restore or any SDK phase.
            File.WriteAllText(Path.Combine(root, "Modern.cs"), "class Modern\n{\n}\n");
            Dictionary<string, string> before = Snapshot(root);
            var phases = new List<string>();
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            string message = RefusalMessage(() => AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, invocation.Root, null, LifecycleTestSupport.RecordingSdk(phases)));
            await Assert.That(message).Contains("'Modern.cs' (working lf)");
            await Assert.That(phases.Count).IsEqualTo(0);
            await Assert.That(Snapshot(root)).IsEquivalentTo(before);
        }
        finally { DeleteRoot(root); }
    }

    [Test]
    public async Task SeedAndBiomeTemplateUseNativeNewlinesAndAutoLineEnding()
    {
        // Every line break is the platform newline: removing the native separators leaves no bare LF.
        string seed = AutoformatPolicy.SeedText;
        await Assert.That(seed.StartsWith("root = true" + Environment.NewLine + Environment.NewLine + "[*.cs]" + Environment.NewLine, StringComparison.Ordinal)).IsTrue();
        await Assert.That(seed.Replace(Environment.NewLine, string.Empty).Contains('\n')).IsFalse();
        string template = BiomePolicy.CanonicalText;
        await Assert.That(template.Replace(Environment.NewLine, string.Empty).Contains('\n')).IsFalse();
        await Assert.That(template.Split("\"lineEnding\": \"auto\"").Length - 1).IsEqualTo(2);
        await Assert.That(template.Contains("\"lineEnding\": \"lf\"")).IsFalse();
    }

    private static string Record(string index, string working, string attributes, string path) => $"i/{index}    w/{working}  attr/{attributes}\t{path}";

    private static string RefusalMessage(Action action)
    {
        try { action(); }
        catch (ProductException error) { return error.Message; }
        throw new InvalidOperationException("The line-ending policy did not refuse the repository.");
    }

    private static string CreateRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "line-ending-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string CreateGitRoot()
    {
        string root = CreateRoot();
        LifecycleTestSupport.Git(root, "init", "-q");
        LifecycleTestSupport.Git(root, "config", "core.autocrlf", NativeText.GitAutocrlf);
        LifecycleTestSupport.Git(root, "config", "user.email", "fixture@example.invalid");
        LifecycleTestSupport.Git(root, "config", "user.name", "fixture");
        return root;
    }

    /// <summary>
    /// Content digests of every file outside the Git directory and build output: the refusal must leave all of them identical. Build output that
    /// project evaluation may create is not source or configuration and is excluded.
    /// </summary>
    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(file => !IsExcludedFromSnapshot(Path.GetRelativePath(root, file)))
            .ToDictionary(file => Path.GetRelativePath(root, file), file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))), StringComparer.Ordinal);

    private static bool IsExcludedFromSnapshot(string relative)
    {
        string[] segments = relative.Split(Path.DirectorySeparatorChar);
        return segments[0] is ".git" or "obj" or "bin";
    }

    private static void DeleteRoot(string root)
    {
        try { Directory.Delete(root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
