using System.Diagnostics;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// Deterministic M0046 coverage: consumer-owned root file exclusions. Adoption and explicit repair preserve them byte-stably, unsupported selection is
/// refused before any write, the bounded glob subset matches native segment semantics, and selection respects exclusions before preflight. Native
/// parity against the real Biome 2.6.10 executable is in <c>BiomeNativeInteropTests</c>.
/// </summary>
public sealed class BiomeExclusionTests
{
    private static readonly string[] Exclusions = ["!src/DotNet/**/wwwroot/js/**", "!!assets/generated", "!**/*.snapshot.json", "!docs/_generated"];

    [Test]
    public async Task ExclusionMatchingFollowsTheNativeSegmentSemantics()
    {
        static bool Excluded(string pattern, string path) => BiomeExclusions.Compile([pattern]).IsExcluded(path);

        await Assert.That(Excluded("!*.ts", "a.ts")).IsTrue();
        await Assert.That(Excluded("!*.ts", "src/a.ts")).IsFalse();
        await Assert.That(Excluded("!*.ts", ".hidden.ts")).IsTrue();
        await Assert.That(Excluded("!src/*", "src/x/b.ts")).IsTrue();
        await Assert.That(Excluded("!src/*", "source.ts")).IsFalse();
        await Assert.That(Excluded("!a/**/b.ts", "a/b.ts")).IsTrue();
        await Assert.That(Excluded("!a/**/b.ts", "a/x/b.ts")).IsTrue();
        await Assert.That(Excluded("!a/**/b.ts", "a/x/c.ts")).IsFalse();
        await Assert.That(Excluded("!**/x.ts", "x/x.ts")).IsTrue();
        await Assert.That(Excluded("!**/x.ts", ".dot/x.ts")).IsTrue();
        await Assert.That(Excluded("!**/x.ts", "deep/y/z/x.ts")).IsTrue();
        await Assert.That(Excluded("!**/x/*", "a/x/b.ts")).IsTrue();
        await Assert.That(Excluded("!**/x/*", "deep/x.ts")).IsFalse();
        await Assert.That(Excluded("!ax.ts/**", "ax.ts")).IsFalse();
        await Assert.That(Excluded("!ax.ts/**", "ax.ts/z.ts")).IsTrue();
        await Assert.That(Excluded("!ay/**", "ay/z.ts")).IsTrue();
        await Assert.That(Excluded("!ay", "ay/z.ts")).IsTrue();
        await Assert.That(Excluded("!ay", "ay.ts")).IsFalse();
        await Assert.That(Excluded("!deep/**/z", "deep/y/z/x.ts")).IsTrue();
        await Assert.That(Excluded("!deep/**/z", "deep/x.ts")).IsFalse();
        await Assert.That(Excluded("!src/DotNet/**/wwwroot/js/**", "src/DotNet/wwwroot/js/x.js")).IsTrue();
        await Assert.That(Excluded("!src/DotNet/**/wwwroot/js/**", "src/DotNet/Library/wwwroot/js/dataflow-visualizer.js")).IsTrue();
        await Assert.That(Excluded("!src/DotNet/**/wwwroot/js/**", "src/wwwroot/js/y.js")).IsFalse();
        await Assert.That(Excluded("!src/DotNet/**/wwwroot/js/**", "src/DotNet/Library/wwwroot/js-helper.ts")).IsFalse();
        await Assert.That(Excluded("!Src/**", "src/app.ts")).IsFalse();
        await Assert.That(Excluded("!**", "anything/at/all.ts")).IsTrue();
        await Assert.That(Excluded("!!.dot/*", ".dot/x.ts")).IsTrue();
    }

    [Test]
    public async Task ConsumerExclusionsAreCompiledOnceAndAnyMatchingPatternExcludes()
    {
        BiomeExclusions exclusions = BiomeExclusions.Compile(Exclusions);
        await Assert.That(exclusions.Count).IsEqualTo(4);
        await Assert.That(string.Join("|", exclusions.Spellings)).IsEqualTo(string.Join("|", Exclusions));
        await Assert.That(exclusions.IsExcluded("docs/_generated/notes.md")).IsTrue();
        await Assert.That(exclusions.IsExcluded("docs/_generated2/notes.md")).IsFalse();
        await Assert.That(exclusions.IsExcluded("nested/a.snapshot.json")).IsTrue();
        await Assert.That(exclusions.IsExcluded("root.snapshot.json.keep.json")).IsFalse();
        await Assert.That(BiomeExclusions.None.IsExcluded("docs/_generated/notes.md")).IsFalse();
    }

    [Test]
    public async Task UnsupportedNegativeSpellingsAreRefusedWithPreciseReasons()
    {
        string[] invalid = ["!", "!!", "!{a,b}/x", "!a\\b", "!../x", "!/abs/x", "!a/", "!a//b", "!a**b", "!**/**/x", "!a?.ts", "![ab].ts", "!x\u0001", "!!!x", "a/b"];
        foreach (string spelling in invalid)
        {
            ProductException? error = Capture(() => BiomeExclusions.Compile([spelling]));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Unsupported Biome root exclusion");
        }
    }

    [Test]
    public async Task AdoptedExclusionsAreByteStableUnderExplicitInit()
    {
        string root = CreateRoot();
        try
        {
            string text = BiomePolicy.Render(Exclusions);
            await File.WriteAllTextAsync(Path.Combine(root, "biome.json"), text);
            await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Adopted);
            BiomePolicy.BiomeInitOutcome outcome = BiomePolicy.InitializeWithOutcome(root);
            await Assert.That(outcome.State).IsEqualTo(BiomePolicy.BiomeInitState.Ready);
            await Assert.That(outcome.PreservedExclusions).IsEqualTo(4);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "biome.json"))).IsEqualTo(text);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task RenderingWithoutExclusionsIsTheCanonicalPolicy()
    {
        await Assert.That(BiomePolicy.Render([])).IsEqualTo(BiomePolicy.CanonicalText);
        string rendered = BiomePolicy.Render(["!a/**"]);
        await Assert.That(rendered.Contains("\"!a/**\"")).IsTrue();
        await Assert.That(rendered.Replace(",\n            \"!a/**\"", string.Empty)).IsEqualTo(BiomePolicy.CanonicalText);
    }

    [Test]
    public async Task BroadScopeAndWorkbenchOwnedDriftAreRepairedWhilePreservingTheExclusions()
    {
        string root = CreateRoot();
        try
        {
            const string drift = "{\"files\":{\"includes\":[\"**\",\"!src/DotNet/**/wwwroot/js/**\",\"!!assets/generated\"]},\"formatter\":{\"enabled\":true,\"lineWidth\":80}}";
            string path = Path.Combine(root, "biome.json");
            await File.WriteAllTextAsync(path, drift);
            await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Conflict);

            BiomePolicy.BiomeInitOutcome outcome = BiomePolicy.InitializeWithOutcome(root);
            await Assert.That(outcome.State).IsEqualTo(BiomePolicy.BiomeInitState.Repaired);
            await Assert.That(outcome.PreservedExclusions).IsEqualTo(2);
            string repaired = await File.ReadAllTextAsync(path);
            await Assert.That(repaired).IsEqualTo(BiomePolicy.Render(["!src/DotNet/**/wwwroot/js/**", "!!assets/generated"]));
            await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Adopted);

            await Assert.That(BiomePolicy.InitializeWithOutcome(root).State).IsEqualTo(BiomePolicy.BiomeInitState.Ready);
            await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(repaired);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task UnsupportedSelectionIsRefusedBeforeAnyWrite()
    {
        string[] cases =
        [
            "{\"files\":{\"includes\":[\"**\"],\"includes\":[\"**\"]}}",
            "{\"files\":{\"includes\":[\"**\",3]}}",
            "{\"files\":{\"includes\":[\"**\",\"!a\",\"b\"]}}",
            "{\"files\":{\"includes\":[\"src/**\",\"!a\"]}}",
            "{\"extends\":[\"base.json\"],\"files\":{\"includes\":[\"**\"]}}",
            "{\"overrides\":[],\"files\":{\"includes\":[\"**\"]}}",
            "{\"vcs\":{\"enabled\":true,\"clientKind\":\"git\",\"useIgnoreFile\":true},\"files\":{\"includes\":[\"**\"]}}",
            "{\"files\":{\"includes\":[\"**\",\"!{a,b}/x\"]}}",
            "{\"files\":{\"experimentalScannerIgnores\":[\"x\"],\"includes\":[\"**\"]}}",
            "{\"files\":{\"includes\":[\"**\"]},\"linter\":{\"includes\":[\"**/*.ts\"]}}",
            "{ \"files\": ",
            "[]",
        ];
        foreach (string text in cases)
        {
            string root = CreateRoot();
            try
            {
                string path = Path.Combine(root, "biome.json");
                await File.WriteAllTextAsync(path, text);
                ProductException? error = Capture(() => BiomePolicy.InitializeWithOutcome(root));
                await Assert.That(error).IsNotNull();
                await Assert.That(error!.Message).Contains("Reconcile it manually");
                await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(text);
                await Assert.That(File.Exists(Path.Combine(root, ".editorconfig"))).IsFalse();
            }
            finally { DeleteTree(root); }
        }
    }

    [Test]
    public async Task AnInvalidExclusionInAnOtherwiseAdoptedPolicyIsAnActionableErrorNotAbsence()
    {
        string root = CreateRoot();
        try
        {
            string path = Path.Combine(root, "biome.json");
            string text = BiomePolicy.Render(["!{a,b}/x"]);
            await File.WriteAllTextAsync(path, text);

            ProductException? classify = Capture(() => BiomePolicy.Classify(root));
            await Assert.That(classify).IsNotNull();
            await Assert.That(classify!.Message).Contains("unsupported exclusion");
            await Assert.That(classify.Message).Contains("brace alternatives");
            ProductException? init = Capture(() => BiomePolicy.InitializeWithOutcome(root));
            await Assert.That(init).IsNotNull();
            await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(text);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AnOldShapedBiome1RootIsRefusedByTheCurrentPolicyValidationWithoutAnyWrite()
    {
        // A1: no Biome 1.x migration. A root with files.include or files.ignore is an unsupported selection mechanism, refused before any write.
        foreach (string legacy in new[]
        {
            "{\"files\":{\"include\":[\"**\"],\"ignore\":[\"**/dist/**\"]}}",
            "{\"files\":{\"include\":[\"src/**\"]},\"formatter\":{\"enabled\":true}}",
        })
        {
            string root = CreateRoot();
            try
            {
                string path = Path.Combine(root, "biome.json");
                await File.WriteAllTextAsync(path, legacy);
                await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Conflict);
                ProductException? error = Capture(() => BiomePolicy.InitializeWithOutcome(root));
                await Assert.That(error).IsNotNull();
                await Assert.That(error!.Message).Contains("unsupported file selection mechanism");
                await Assert.That(error.Message).Contains("negative 'files.includes' patterns");
                await Assert.That(error.Message).Contains("Reconcile it manually");
                await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(legacy);
                await Assert.That(File.Exists(Path.Combine(root, ".editorconfig"))).IsFalse();
            }
            finally { DeleteTree(root); }
        }
    }

    [Test]
    public async Task ImplicitSelectionExcludesBeforePreflightAndGuardsOnlyContextFiles()
    {
        string root = CreateAdoptedWithExclusions(["!gen", "!**/*.snapshot.json"]);
        try
        {
            File.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            File.WriteAllText(Path.Combine(root, "keep.ts"), "let k = 1;\n");
            Directory.CreateDirectory(Path.Combine(root, "gen", "sub"));
            // Larger than the native bound and syntactically broken: excluded files are never preflighted, parsed or formatted.
            File.WriteAllText(Path.Combine(root, "gen", "bundle.js"), "var a=1;\n" + new string(' ', (int)BiomePolicy.MaxSourceBytes + 10));
            File.WriteAllText(Path.Combine(root, "gen", "sub", "x.ts"), "let   broken = ;\n");
            File.WriteAllText(Path.Combine(root, "keep.snapshot.json"), "{}\n");
            CommitAll(root, "sources");
            string bundleBefore = await File.ReadAllTextAsync(Path.Combine(root, "gen", "bundle.js"));

            var calls = new List<string[]>();
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)));
            await Assert.That(string.Join("|", result.SelectedPaths)).IsEqualTo("app.ts|keep.ts");
            await Assert.That(result.TargetCount).IsEqualTo(2);
            await Assert.That(string.Join("|", result.ExecutedPhases)).IsEqualTo("biome-check");
            await Assert.That(string.Join("|", result.Notices)).Contains("Skipped 3 Biome source(s) excluded by the project's Biome configuration.");
            await Assert.That(calls.Count).IsEqualTo(1);
            await Assert.That(calls[0].Any(argument => argument.StartsWith("./gen", StringComparison.Ordinal) || argument.Contains("snapshot", StringComparison.Ordinal))).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "gen", "bundle.js"))).IsEqualTo(bundleBefore);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "gen", "sub", "x.ts"))).IsEqualTo("let   broken = ;\n");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "keep.snapshot.json"))).IsEqualTo("{}\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ExcludedOnlySelectionsHaveNoPhaseAndNeedNoNativeProcess()
    {
        string root = CreateAdoptedWithExclusions(["!gen", "!**/*.snapshot.json"]);
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "gen"));
            File.WriteAllText(Path.Combine(root, "gen", "a.ts"), "let   a = 1;\n");
            File.WriteAllText(Path.Combine(root, "gen", "b.ts"), "let   b = 1;\n");
            File.WriteAllText(Path.Combine(root, "keep.snapshot.json"), "{}\n");
            CommitAll(root, "excluded");
            var calls = new List<string[]>();

            RewriteResult folder = AutoformatCoordinator.Run(root, "format", ["gen"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)));
            await Assert.That(folder.ExecutedPhases.Count).IsEqualTo(0);
            await Assert.That(folder.SelectedPaths.Count).IsEqualTo(0);
            await Assert.That(string.Join("|", folder.Notices)).Contains("Skipped 2 Biome source(s) excluded");

            RewriteResult file = AutoformatCoordinator.Run(root, "format", ["keep.snapshot.json"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)));
            await Assert.That(file.ExecutedPhases.Count).IsEqualTo(0);
            await Assert.That(string.Join("|", file.Notices)).Contains("Skipped explicit Biome source excluded by the project's Biome configuration: keep.snapshot.json");
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "gen", "a.ts"))).IsEqualTo("let   a = 1;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AnEligibleOversizedSourceStillFailsPreflightBeforeAnyWrite()
    {
        string root = CreateAdoptedWithExclusions(["!gen"]);
        try
        {
            File.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            File.WriteAllText(Path.Combine(root, "huge.ts"), "let big = 1;\n" + new string(' ', (int)BiomePolicy.MaxSourceBytes + 1));
            CommitAll(root, "sources");
            var calls = new List<string[]>();
            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "format", [], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls))));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("native 1048576-byte limit");
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "app.ts"))).IsEqualTo("let x = 1;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AGitHiddenWriteToAConsumerExcludedFileIsCaughtAsContext()
    {
        string root = CreateAdoptedWithExclusions(["!gen"]);
        try
        {
            File.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            Directory.CreateDirectory(Path.Combine(root, "gen"));
            File.WriteAllText(Path.Combine(root, "gen", "x.ts"), "let   g = 1;\n");
            CommitAll(root, "sources");
            // Git no longer reports changes to the excluded file, so only the ledger's read-only context guard can observe the write.
            Git(root, "update-index", "--skip-worktree", "gen/x.ts");

            (int, string) Rogue(string executable, IReadOnlyList<string> arguments)
            {
                FakeNative(root, [])(executable, arguments);
                File.WriteAllText(Path.Combine(root, "gen", "x.ts"), "let mutated = 1;\n");
                return (0, "Checked 1 file in 1ms. No fixes applied.");
            }

            // The implicit run places the excluded file in the requested scope, so it is guarded as read-only context.
            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(Rogue)));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("changed context import 'gen/x.ts'");
            await Assert.That(error.Message).Contains("left for inspection");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AGitHiddenWriteToAnExcludedFileIsCaughtWhenNoBiomeWorkRemains()
    {
        // M0046 A1 (F02): the explicit excluded file is the only Biome path, so no native work exists; it is still read-only context during the C# phase.
        string root = CreateExcludedCSharpFixture(out string excluded);
        try
        {
            Git(root, "update-index", "--skip-worktree", "gen/x.ts");
            var calls = new List<string[]>();
            var csharp = new CSharpSeams((_, phase, _, _, _, _) =>
            {
                if (phase == "sdk-combined") { File.WriteAllText(excluded, "let mutated = 1;\n"); }
                return (0, string.Empty);
            }, _ => (0, string.Empty));

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "gen/x.ts"], noRestore: true,
                ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)), csharp));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("C# formatting changed context import 'gen/x.ts'");
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(File.ReadAllText(excluded)).IsEqualTo("let mutated = 1;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AnUntouchedExcludedFileIsContextWithoutAnyNativeProcessWhenOnlyCSharpRuns()
    {
        string root = CreateExcludedCSharpFixture(out string excluded);
        try
        {
            var calls = new List<string[]>();
            var phases = new List<string>();
            var csharp = new CSharpSeams((_, phase, _, _, _, _) => { phases.Add(phase); return (0, string.Empty); }, _ => (0, string.Empty));

            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "gen/x.ts"], noRestore: true,
                ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)), csharp);
            await Assert.That(result.TargetCount).IsEqualTo(1);
            await Assert.That(result.ExecutedPhases.Any(phase => phase.StartsWith("biome-", StringComparison.Ordinal))).IsFalse();
            await Assert.That(result.ExecutedPhases.Contains("sdk-combined")).IsTrue();
            await Assert.That(result.Notices.Any(notice => notice.Contains("gen/x.ts", StringComparison.Ordinal))).IsTrue();
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(File.ReadAllText(excluded)).IsEqualTo("let   g = 1;\n");
        }
        finally { DeleteTree(root); }
    }

    /// <summary>A committed adopted repository with an SDK project (Modern.cs) and a consumer-excluded `gen/x.ts` under the root `!gen` negative.</summary>
    private static string CreateExcludedCSharpFixture(out string excluded)
    {
        string root = LifecycleTestSupport.CreateRepository(true);
        File.WriteAllText(Path.Combine(root, "biome.json"), BiomePolicy.Render(["!gen"]), new System.Text.UTF8Encoding(false));
        Directory.CreateDirectory(Path.Combine(root, "gen"));
        excluded = Path.Combine(root, "gen", "x.ts");
        File.WriteAllText(excluded, "let   g = 1;\n");
        CommitAll(root, "excluded context");
        return root;
    }

    private static BiomeSeams Seams(Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> runner) =>
        new(_ => new BiomeTool("fixture/biome.exe", BiomePolicy.FixtureVersion), runner);

    /// <summary>A deterministic stand-in for native Biome: each selected argument becomes a fixed form, and the summary is native-shaped.</summary>
    private static Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> FakeNative(string root, List<string[]> calls) => (_, arguments) =>
    {
        calls.Add(arguments.ToArray());
        string[] files = arguments.Where(argument => argument.StartsWith("./", StringComparison.Ordinal)).ToArray();
        foreach (string argument in files)
        {
            File.WriteAllText(Path.Combine(root, argument[2..].Replace('/', Path.DirectorySeparatorChar)), "const formatted = 1;\n");
        }

        string verb = arguments[0] == "format" ? "Formatted" : "Checked";
        return (0, $"{verb} {files.Length} file{(files.Length == 1 ? "" : "s")} in 1ms.");
    };

    private static ProductException? Capture(Action action)
    {
        try { action(); return null; }
        catch (ProductException error) { return error; }
    }

    private static string CreateRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "biome-exclusions-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string CreateAdoptedWithExclusions(string[] negatives)
    {
        string root = CreateRoot();
        Git(root, "init", "-q");
        Git(root, "config", "core.autocrlf", "false");
        Git(root, "config", "user.email", "fixture@example.invalid");
        Git(root, "config", "user.name", "fixture");
        File.WriteAllText(Path.Combine(root, ".gitignore"), "package.json\n");
        File.WriteAllText(Path.Combine(root, "README.txt"), "fixture\n");
        File.WriteAllText(Path.Combine(root, "biome.json"), BiomePolicy.Render(negatives), new System.Text.UTF8Encoding(false));
        CommitAll(root, "adopt");
        return root;
    }

    private static void CommitAll(string root, string message)
    {
        Git(root, "add", "-A");
        Git(root, "commit", "-q", "-m", message);
    }

    private static void Git(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        using Process process = Process.Start(start)!;
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) { throw new InvalidOperationException("git " + string.Join(' ', arguments) + " failed: " + error); }
    }

    private static void DeleteTree(string root)
    {
        if (!Directory.Exists(root)) { return; }
        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) { File.SetAttributes(path, FileAttributes.Normal); }
        Directory.Delete(root, true);
    }
}
