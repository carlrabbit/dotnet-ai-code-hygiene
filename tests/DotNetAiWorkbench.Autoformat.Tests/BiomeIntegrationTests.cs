using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>Deterministic M0042 coverage: adoption, toolchain layout, selection, batching, native output verification and coordinator routing through a controlled native runner.</summary>
public sealed class BiomeIntegrationTests
{
    [Test]
    public async Task InitCreatesOnlyTheCanonicalRootPolicyAndIsByteStable()
    {
        string root = CreateRoot();
        try
        {
            await Assert.That(BiomePolicy.Initialize(root)).IsTrue();
            // The written template is the canonical text byte for byte, with the platform-native line endings.
            string written = await File.ReadAllTextAsync(Path.Combine(root, "biome.json"));
            await Assert.That(written).IsEqualTo(BiomePolicy.CanonicalText);
            await Assert.That(File.Exists(Path.Combine(root, ".editorconfig"))).IsFalse();
            await Assert.That(BiomePolicy.Initialize(root)).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "biome.json"))).IsEqualTo(written);
        }
        finally { DeleteTree(root); }
    }





    [Test]
    public async Task ToolchainResolvesTheExactLayoutAndRejectsDriftBeforeMutation()
    {
        string root = CreateRoot();
        try
        {
            CreateToolLayout(root, "2.6.10");
            BiomeTool tool = BiomeToolchain.Resolve(root, windows: true, Architecture.X64);
            await Assert.That(tool.Version).IsEqualTo("2.6.10");
            await Assert.That(tool.Executable.Replace('\\', '/')).EndsWith("node_modules/@biomejs/cli-win32-x64/biome.exe");

            CreateToolLayout(root, "2.6.10", arch: "arm64");
            await Assert.That(BiomeToolchain.Resolve(root, windows: true, Architecture.Arm64).Executable.Replace('\\', '/')).EndsWith("cli-win32-arm64/biome.exe");

            await Assert.That(Capture(() => BiomeToolchain.Resolve(root, windows: false, Architecture.X64))!.Message).Contains("Windows x64 and arm64 only");
            await Assert.That(Capture(() => BiomeToolchain.Resolve(root, windows: true, Architecture.X86))!.Message).Contains("not X86");

            CreateToolLayout(root, "2.6.10", platformVersion: "2.6.11");
            await Assert.That(Capture(() => BiomeToolchain.Resolve(root, windows: true, Architecture.X64))!.Message).Contains("do not agree");

            CreateToolLayout(root, "2.6.9", declared: "2.6.9");
            await Assert.That(Capture(() => BiomeToolchain.Resolve(root, windows: true, Architecture.X64))!.Message).Contains("not a supported version");

            CreateToolLayout(root, "2.6.10", exe: false);
            ProductException? missing = Capture(() => BiomeToolchain.Resolve(root, windows: true, Architecture.X64));
            await Assert.That(missing!.Message).Contains("not installed");
            await Assert.That(missing.Message).Contains("bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task SupportedVersionIsTwoSixWithPatchTenOrLaterAndNoPrerelease()
    {
        await Assert.That(BiomeToolchain.IsSupported("2.6.10")).IsTrue();
        await Assert.That(BiomeToolchain.IsSupported("2.6.11")).IsTrue();
        await Assert.That(BiomeToolchain.IsSupported("2.6.9")).IsFalse();
        await Assert.That(BiomeToolchain.IsSupported("2.7.0")).IsFalse();
        await Assert.That(BiomeToolchain.IsSupported("2.6.10-beta.1")).IsFalse();
        await Assert.That(BiomeToolchain.IsSupported("1.9.4")).IsFalse();
    }





    [Test]
    public async Task ImplicitRunOnAnUnadoptedRepositorySkipsBiomeCandidatesWithANotice()
    {
        string root = CreateCommittedRepo();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            CommitAll(root, "source");
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(Ok));
            await Assert.That(result.CSharpOutcome.TargetCount).IsEqualTo(0);
            await Assert.That(result.ExecutedPhases.Count).IsEqualTo(0);
            await Assert.That(string.Join("|", result.Notices)).Contains("Skipped 1 Biome candidate(s)");
            await Assert.That(await NativeText.ReadAllTextLfAsync(Path.Combine(root, "app.ts"))).IsEqualTo("let x = 1;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AdoptedImplicitNormalizeFormatsOnlyEligibleBiomeSourcesThroughTheNativeRunner()
    {
        string root = CreateAdoptedRepo();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            NativeText.WriteAllText(Path.Combine(root, "style.CSS"), "a{color:red}\n");
            Directory.CreateDirectory(Path.Combine(root, "node_modules", "pkg"));
            NativeText.WriteAllText(Path.Combine(root, "node_modules", "pkg", "index.js"), "var y = 2;\n");
            CommitAll(root, "sources");
            var calls = new List<string[]>();
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)));
            await Assert.That(result.CSharpOutcome.TargetCount).IsEqualTo(0);
            await Assert.That(string.Join("|", result.ChangedPaths)).IsEqualTo("app.ts|style.CSS");
            await Assert.That(string.Join("|", result.ChangedPaths)).IsEqualTo("app.ts|style.CSS");
            await Assert.That(string.Join("|", result.ExecutedPhases)).IsEqualTo("biome-check");
            await Assert.That(calls.Count).IsEqualTo(1);
            await Assert.That(calls[0][0]).IsEqualTo("check");
            await Assert.That(await NativeText.ReadAllTextLfAsync(Path.Combine(root, "node_modules", "pkg", "index.js"))).IsEqualTo("var y = 2;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task FormatModeReportsItsPhaseWithoutAnyNormalizationRule()
    {
        string root = CreateAdoptedRepo();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "data.json"), "{\"a\":1}\n");
            NativeText.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            CommitAll(root, "sources");
            var calls = new List<string[]>();
            RewriteResult result = AutoformatCoordinator.Run(root, "format", ["app.ts", "data.json"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)));
            await Assert.That(string.Join("|", result.ExecutedPhases)).IsEqualTo("biome-format");
            await Assert.That(result.CSharpOutcome.RuleIds.Count).IsEqualTo(0);
            await Assert.That(calls[0][0]).IsEqualTo("format");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ExplicitBiomePathOnAnUnadoptedRepositoryFailsBeforeAnyMutation()
    {
        string root = CreateCommittedRepo();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            CommitAll(root, "source");
            var calls = new List<string[]>();
            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "format", ["app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls))));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Biome is not adopted");
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(await NativeText.ReadAllTextLfAsync(Path.Combine(root, "app.ts"))).IsEqualTo("let x = 1;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AdoptedRepositoryWithoutTheExactDependencyFailsInsteadOfFallingBack()
    {
        string root = CreateAdoptedRepo();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            CommitAll(root, "source");
            // No seam: the real repository-local resolver must refuse, never fall back to PATH, Bun or a global binary.
            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "format", ["app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10");
            await Assert.That(await NativeText.ReadAllTextLfAsync(Path.Combine(root, "app.ts"))).IsEqualTo("let x = 1;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task UnexpectedTrackedChangeOutsideTheSelectionFailsAndIsLeftForInspection()
    {
        string root = CreateAdoptedRepo();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            NativeText.WriteAllText(Path.Combine(root, "other.ts"), "const z = 3;\n");
            CommitAll(root, "sources");
            var calls = new List<string[]>();
            (int, string) Rogue(string exe, IReadOnlyList<string> args)
            {
                FakeNative(root, calls)(exe, args);
                NativeText.WriteAllText(Path.Combine(root, "other.ts"), "let z = 3;\n");
                return (0, "Formatted 1 file in 1ms. Fixed 1 file.");
            }
            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "format", ["app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(Rogue)));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("outside the selected set");
            await Assert.That(await NativeText.ReadAllTextLfAsync(Path.Combine(root, "other.ts"))).IsEqualTo("let z = 3;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task NativeNonzeroExitFailsWithItsOutputAndNoRollback()
    {
        string root = CreateAdoptedRepo();
        try
        {
            NativeText.WriteAllText(Path.Combine(root, "app.ts"), "let x = 1;\n");
            CommitAll(root, "source");
            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "format", ["app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root,
                Seams((_, _) => (1, "app.ts:1:1 parse error"))));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("failed with exit code 1");
            await Assert.That(error.Message).Contains("parse error");
        }
        finally { DeleteTree(root); }
    }

    private static BiomeSeams Seams(Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> runner) =>
        new(_ => new BiomeTool("fixture/biome.exe", BiomePolicy.FixtureVersion), runner);

    private static (int ExitCode, string Output) Ok(string exe, IReadOnlyList<string> args) => (0, "Checked 0 files in 1ms.");

    /// <summary>A deterministic stand-in for the native rewrite: each selected file becomes a fixed formatted form, and the summary is native-shaped.</summary>
    private static Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> FakeNative(string root, List<string[]> calls) => (exe, args) =>
    {
        calls.Add(args.ToArray());
        string[] files = args.Where(argument => argument.StartsWith("./", StringComparison.Ordinal)).ToArray();
        foreach (string argument in files)
        {
            NativeText.WriteAllText(Path.Combine(root, argument[2..].Replace('/', Path.DirectorySeparatorChar)), "const formatted = 1;\n");
        }

        string verb = args[0] == "format" ? "Formatted" : "Checked";
        return (0, $"{verb} {files.Length} file{(files.Length == 1 ? "" : "s")} in 1ms.");
    };

    private static void CreateToolLayout(string root, string version, string platformVersion = "", string arch = "x64", bool exe = true, string declared = "")
    {
        string declaredVersion = declared.Length == 0 ? version : declared;
        string platform = platformVersion.Length == 0 ? version : platformVersion;
        NativeText.WriteAllText(Path.Combine(root, "package.json"), "{\"devDependencies\":{\"@biomejs/biome\":\"" + declaredVersion + "\"}}");
        string core = Path.Combine(root, "node_modules", "@biomejs", "biome");
        string native = Path.Combine(root, "node_modules", "@biomejs", "cli-win32-" + arch);
        Directory.CreateDirectory(core);
        Directory.CreateDirectory(native);
        NativeText.WriteAllText(Path.Combine(core, "package.json"), "{\"version\":\"" + version + "\"}");
        NativeText.WriteAllText(Path.Combine(native, "package.json"), "{\"version\":\"" + platform + "\"}");
        string executable = Path.Combine(native, "biome.exe");
        if (exe) { NativeText.WriteAllText(executable, "placeholder"); } else if (File.Exists(executable)) { File.Delete(executable); }
    }

    private static string Reorder(string canonical)
    {
        // Compact the canonical policy and reverse the root property order: structurally identical, textually different.
        using JsonDocument document = JsonDocument.Parse(canonical);
        var reversed = document.RootElement.EnumerateObject().Reverse().Select(property => "\"" + property.Name + "\":" + property.Value.GetRawText());
        return "{" + string.Join(",", reversed) + "}";
    }

    private static ProductException? Capture(Action action)
    {
        try { action(); return null; }
        catch (ProductException error) { return error; }
    }

    private static string CreateRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "biome-contract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string CreateCommittedRepo()
    {
        string root = CreateRoot();
        Git(root, "init", "-q");
        Git(root, "config", "core.autocrlf", NativeText.GitAutocrlf);
        Git(root, "config", "user.email", "fixture@example.invalid");
        Git(root, "config", "user.name", "fixture");
        // Package manifests are untracked fixtures here; the root README is not a Biome extension.
        NativeText.WriteAllText(Path.Combine(root, ".gitignore"), "package.json\n");
        NativeText.WriteAllText(Path.Combine(root, "README.txt"), "fixture\n");
        CommitAll(root, "baseline");
        return root;
    }

    private static string CreateAdoptedRepo()
    {
        string root = CreateCommittedRepo();
        BiomePolicy.Initialize(root);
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
