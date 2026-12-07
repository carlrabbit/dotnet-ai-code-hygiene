using System.Diagnostics;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// Real native Biome interoperability. It needs an externally provisioned fixture: a committed Git repository whose root carries the
/// canonical adopted biome.json, a package.json declaring the exact fixture version 2.6.10, and an installed node_modules/@biomejs tree
/// (for example `bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10`). The test clones it into a scratch directory, so the
/// fixture itself is never mutated. Without AUTOFORMAT_BIOME_FIXTURE the test is skipped with that reason.
/// </summary>
public sealed class BiomeNativeInteropTests
{
    private const string FixtureVariable = "AUTOFORMAT_BIOME_FIXTURE";

    [Test]
    public async Task NativeNormalizeAndFormatCoverTheFixedPolicyMatrixAndPreservesExclusions()
    {
        string fixture = FixtureOrSkip();
        string root = CloneFixture(fixture);
        try
        {
            WriteFixtureSources(root);
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "matrix");
            string head = Git(root, "rev-parse", "HEAD").Trim();
            Dictionary<string, string> untouched = Read(root, "dist/bundle.js", "vendor/lib.js", "src/app.min.js", "package-lock.json", "src/keep.generated.ts", "src/biome-keep.ts");

            RewriteResult normalized = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(string.Join("|", normalized.ExecutedPhases)).IsEqualTo("biome-check");
            await Assert.That(normalized.SelectedPaths.Contains("src/sample.ts")).IsTrue();
            await Assert.That(normalized.SelectedPaths.Contains("src/UPPER.TS")).IsTrue();
            await Assert.That(normalized.SelectedPaths.Contains("-dash.yml")).IsTrue();
            await Assert.That(normalized.SelectedPaths.Contains("src/with space.ts")).IsTrue();
            await Assert.That(normalized.SelectedPaths.Any(path => path.StartsWith("dist/", StringComparison.Ordinal) || path.StartsWith("vendor/", StringComparison.Ordinal))).IsFalse();
            await Assert.That(normalized.SelectedPaths.Contains("package-lock.json")).IsFalse();
            await Assert.That(normalized.SelectedPaths.Contains("src/app.min.js")).IsFalse();
            await Assert.That(normalized.SelectedPaths.Contains("src/keep.generated.ts")).IsFalse();

            string sample = await File.ReadAllTextAsync(Path.Combine(root, "src", "sample.ts"));
            await Assert.That(sample).Contains("const legacy = 1;");
            await Assert.That(sample).Contains("const constant = 2;");
            await Assert.That(sample).Contains("import type { Foo } from \"./foo\";");
            await Assert.That(sample).Contains("Green = 5,");
            await Assert.That(sample).Contains("const unusedVariable = 3;");
            await Assert.That(sample).Contains("as any");
            await Assert.That(sample).Contains("    ");
            await Assert.That(sample).DoesNotContain("\r");

            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "src", "UPPER.TS"))).Contains("const upper = 1;");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "src", "biome-keep.ts"))).Contains("let kept = 1;");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "data.json"))).Contains("    \"a\": 1");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "styles.scss"))).Contains("color");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "page.html"))).Contains("var a = 1;");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "readme.md"))).Contains("const   x=1");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "config.yaml"))).Contains("    - a");
            foreach (string name in new[] { "src/x.js", "src/x.jsx", "src/x.mjs", "src/x.cjs", "src/x.mts", "src/x.cts", "src/x.tsx" })
            {
                await Assert.That(normalized.SelectedPaths.Contains(name)).IsTrue();
                await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)))).Contains("const a = 1;");
            }

            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "x.jsonc"))).Contains("    \"a\": 1");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "x.css"))).Contains("color: red;");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "x.yml"))).Contains("k: v");

            foreach (KeyValuePair<string, string> entry in untouched)
            {
                await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, entry.Key))).IsEqualTo(entry.Value);
            }

            await Assert.That(Git(root, "rev-parse", "HEAD").Trim()).IsEqualTo(head);
            await Assert.That(Git(root, "diff", "--cached", "--name-only").Trim()).IsEqualTo("");

            // The modernization candidates of src/modern.ts are really rewritten by normalize (native evidence, not configuration parsing).
            string modern = await File.ReadAllTextAsync(Path.Combine(root, "src", "modern.ts"));
            await Assert.That(modern).Contains("const ok = obj?.a;");
            await Assert.That(modern).Contains("list: number[]");
            await Assert.That(modern).Contains("import type { Foo2 } from \"./foo2\";");
            await Assert.That(modern).Contains("import { alpha, zeta } from \"./named\";");
            int bEffect = modern.IndexOf("import \"./b-effect\";", StringComparison.Ordinal), aEffect = modern.IndexOf("import \"./a-effect\";", StringComparison.Ordinal);
            await Assert.That(bEffect).IsGreaterThan(-1);
            await Assert.That(aEffect).IsGreaterThan(bEffect);
            // Unused locals and imports are preserved: the policy never enables the unused-declaration rules.
            await Assert.That(modern).Contains("const unusedLocal = 1;");
            await Assert.That(modern).Contains("import { unusedImport } from \"./unused\";");

            // Format-only runs the formatter alone: the same committed baseline keeps every modernization candidate.
            Git(root, "reset", "--hard", "-q", head);
            RewriteResult formatted = AutoformatCoordinator.Run(root, "format", ["src/modern.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(string.Join("|", formatted.ExecutedPhases)).IsEqualTo("biome-format");
            await Assert.That(formatted.SelectedRuleIds.Count).IsEqualTo(0);
            string formattedModern = await File.ReadAllTextAsync(Path.Combine(root, "src", "modern.ts"));
            await Assert.That(formattedModern).Contains("const ok = obj && obj.a;");
            await Assert.That(formattedModern).Contains("list: Array<number>");
            await Assert.That(formattedModern).Contains("import { Foo2 } from \"./foo2\";");
            await Assert.That(formattedModern).Contains("import { zeta, alpha } from \"./named\";");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task NativeParseFailureFailsTheRunTruthfullyAndLeavesTheSourceUnchanged()
    {
        string fixture = FixtureOrSkip();
        string root = CloneFixture(fixture);
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src"));
            await File.WriteAllTextAsync(Path.Combine(root, "src", "broken.ts"), "const = ;\n");
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "broken");
            ProductException? error = null;
            try { AutoformatCoordinator.Run(root, "normalize", ["src/broken.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null); }
            catch (ProductException observed) { error = observed; }
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("exited with code 1");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "src", "broken.ts"))).IsEqualTo("const = ;\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task NativeRunRefusesAnOversizedSelectedSourceBeforeAnyWrite()
    {
        string fixture = FixtureOrSkip();
        string root = CloneFixture(fixture);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "small.ts"), "let small = 1;\n");
            await File.WriteAllTextAsync(Path.Combine(root, "huge.ts"), "let big = 1;\n" + new string(' ', (int)BiomePolicy.MaxSourceBytes + 1));
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "oversized");
            ProductException? error = null;
            try { AutoformatCoordinator.Run(root, "format", ["small.ts", "huge.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null); }
            catch (ProductException observed) { error = observed; }
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("native 1048576-byte limit");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "small.ts"))).IsEqualTo("let small = 1;\n");
        }
        finally { DeleteTree(root); }
    }

    /// <summary>The consumer exclusions of the M0046 field-test matrix (canonical positives followed by these negatives, in this order).</summary>
    private static readonly string[] MatrixExclusions = ["!src/DotNet/**/wwwroot/js/**", "!!assets/generated", "!**/*.snapshot.json", "!docs/_generated"];

    /// <summary>The field-test bundle size reported by the owner (3,354,926 bytes), reproduced exactly so the 1 MiB bound is genuinely exceeded.</summary>
    private const int FieldBundleBytes = 3354926;

    [Test]
    public async Task NativeConsumerExclusionsSelectOnlyEligibleSourcesAndNeverTouchTheExcludedArtifacts()
    {
        string fixture = FixtureOrSkip();
        string root = CloneFixture(fixture);
        try
        {
            WriteExclusionMatrix(root);
            await File.WriteAllTextAsync(Path.Combine(root, "biome.json"), BiomePolicy.Render(MatrixExclusions));
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "matrix");
            string head = Git(root, "rev-parse", "HEAD").Trim();
            string[] excluded = ["src/DotNet/Library/wwwroot/js/dataflow-visualizer.js", "src/DotNet/Library/wwwroot/js/small-artifact.js",
                "src/DotNet/wwwroot/js/zero-depth.js", "assets/generated/file.ts", "assets/generated/broken.ts", "root.snapshot.json",
                "nested/a.snapshot.json", "docs/_generated/notes.md"];
            Dictionary<string, byte[]> before = Bytes(root, excluded);

            // Excluded-only selections: no native phase, no restore, no change, and the 3 MB excluded bundle is never preflighted.
            RewriteResult bundleFolder = AutoformatCoordinator.Run(root, "format", ["src/DotNet/Library/wwwroot/js"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(bundleFolder.ExecutedPhases.Count).IsEqualTo(0);
            RewriteResult artifactFile = AutoformatCoordinator.Run(root, "format", ["assets/generated/file.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(artifactFile.ExecutedPhases.Count).IsEqualTo(0);
            await Assert.That(string.Join("|", artifactFile.Notices)).Contains("excluded by the project's Biome configuration");

            // The implicit normalize selects exactly the eligible sources and runs one native check over them.
            RewriteResult normalized = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            // The fixture's committed package.json is an ordinary supported .json source; biome.json is fixed-excluded.
            string[] eligible = ["src/app.ts", "src/DotNet/Library/wwwroot/js-helper.ts", "src/wwwroot/js/outside.js", "assets/generated-other/file.ts",
                "root.snapshot.json.keep.json", "docs/_generated2/notes.md", "package.json"];
            await Assert.That(string.Join("|", normalized.SelectedPaths)).IsEqualTo(string.Join("|", eligible.Order(StringComparer.Ordinal)));
            await Assert.That(string.Join("|", normalized.ExecutedPhases)).IsEqualTo("biome-check");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "src", "app.ts"))).IsEqualTo("const a = 1;\n");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "assets", "generated-other", "file.ts"))).IsEqualTo("const a = 1;\n");
            await Assert.That(normalized.ChangedPaths.Any(path => excluded.Contains(path))).IsFalse();
            foreach (KeyValuePair<string, byte[]> entry in before)
            {
                await Assert.That(await File.ReadAllBytesAsync(Path.Combine(root, entry.Key.Replace('/', Path.DirectorySeparatorChar)))).IsEquivalentTo(entry.Value);
            }

            await Assert.That(Git(root, "rev-parse", "HEAD").Trim()).IsEqualTo(head);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task NativeOversizedEligibleSourceStillFailsWhileTheExcludedBundleIsNotPreflighted()
    {
        string fixture = FixtureOrSkip();
        string root = CloneFixture(fixture);
        try
        {
            WriteExclusionMatrix(root);
            await File.WriteAllTextAsync(Path.Combine(root, "biome.json"), BiomePolicy.Render(MatrixExclusions));
            await File.WriteAllTextAsync(Path.Combine(root, "src", "huge.ts"), "let big = 1;\n" + new string(' ', (int)BiomePolicy.MaxSourceBytes + 1));
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "contrast");
            ProductException? error = null;
            try { AutoformatCoordinator.Run(root, "format", ["src"], noRestore: true, ExecutionInvocation.Disabled.Root, null); }
            catch (ProductException observed) { error = observed; }
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("native 1048576-byte limit");
            await Assert.That(error.Message).Contains("src/huge.ts");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "src", "app.ts"))).IsEqualTo("const   a=1\n");
            await Assert.That(new FileInfo(Path.Combine(root, "src", "DotNet", "Library", "wwwroot", "js", "dataflow-visualizer.js")).Length).IsEqualTo((long)FieldBundleBytes);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task NativeLegacyMigrationPreservesTheObservedRootExclusionsAndIsStableOnReinit()
    {
        string fixture = FixtureOrSkip();
        string root = CloneFixture(fixture);
        try
        {
            // The BlazorFlowGraph main legacy root configuration (provenance f384015a0cd751c51225dff429b0fb1865ad26a9), byte for byte.
            const string legacy = """
                {"$schema":"https://biomejs.dev/schemas/1.9.4/schema.json","files":{"include":["**"],"ignore":["**/dist/**","**/node_modules/**","artifacts/**","**/bin/**","**/obj/**","src/DotNet/**/wwwroot/js/**","**/coverage/**","**/*.tsbuildinfo",".guide/system/**",".agenttrace/**","tests/E2E/test-results/**","tests/E2E/playwright-report/**"]},"formatter":{"enabled":true,"indentStyle":"space","indentWidth":2,"lineWidth":100},"organizeImports":{"enabled":true},"linter":{"enabled":true,"rules":{"recommended":true,"performance":{"noDelete":"off"},"style":{"noNonNullAssertion":"off"}}}}
                """ + "\n";
            File.WriteAllText(Path.Combine(root, "biome.json"), legacy, new System.Text.UTF8Encoding(false));
            Directory.CreateDirectory(Path.Combine(root, "src", "DotNet", "Library", "wwwroot", "js"));
            File.WriteAllText(Path.Combine(root, "src", "DotNet", "Library", "wwwroot", "js", "dataflow-visualizer.js"), new string(' ', FieldBundleBytes));
            File.WriteAllText(Path.Combine(root, "src", "app.ts"), "const   a=1\n");
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "legacy");
            await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Conflict);

            BiomePolicy.BiomeInitOutcome migrated = BiomePolicy.InitializeWithOutcome(root, null);
            await Assert.That(migrated.State).IsEqualTo(BiomePolicy.BiomeInitState.Migrated);
            string[] expected =
            [
                "!**/dist/**", "!**/node_modules/**", "!**/artifacts/**", "!**/bin/**", "!**/obj/**", "!**/src/DotNet/**/wwwroot/js/**",
                "!**/coverage/**", "!**/*.tsbuildinfo", "!**/.guide/system/**", "!**/.agenttrace/**", "!**/tests/E2E/test-results/**",
                "!**/tests/E2E/playwright-report/**",
            ];
            await Assert.That(migrated.PreservedExclusions).IsEqualTo(expected.Length);
            string migratedText = await File.ReadAllTextAsync(Path.Combine(root, "biome.json"));
            await Assert.That(migratedText).IsEqualTo(BiomePolicy.Render(expected));
            await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Adopted);
            await Assert.That(BiomePolicy.InitializeWithOutcome(root, null).State).IsEqualTo(BiomePolicy.BiomeInitState.Ready);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "biome.json"))).IsEqualTo(migratedText);

            // The migrated exclusions govern a real implicit format: the bundle stays byte-identical and the eligible source is formatted.
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "adopt legacy");
            RewriteResult formatted = AutoformatCoordinator.Run(root, "format", [], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(formatted.SelectedPaths.Any(path => path.Contains("wwwroot/js/", StringComparison.Ordinal))).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "src", "app.ts"))).IsEqualTo("const a = 1;\n");
            await Assert.That(new FileInfo(Path.Combine(root, "src", "DotNet", "Library", "wwwroot", "js", "dataflow-visualizer.js")).Length).IsEqualTo((long)FieldBundleBytes);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task NativeProcessedSetAgreesWithTheExclusionMatcherForEverySupportedPatternShape()
    {
        string fixture = FixtureOrSkip();
        string root = CloneFixture(fixture);
        try
        {
            WriteParityMatrix(root);
            string biome = Path.Combine(root, "node_modules", "@biomejs", "cli-win32-x64", "biome.exe");
            string[] patterns = ["*.ts", "src/*", "a/**/b.ts", "**/x.ts", ".hidden.ts", ".dot/*", "**/x/*", "deep/**", "deep/**/z", "deep/y", "src/x", "**/b.ts",
                "a/x/**", "src", "*/x.ts", "ax.ts/**", "ax.ts", "ay/**", "ay", "src/DotNet/**/wwwroot/js/**", "!assets/generated", "**/*.snapshot.json",
                "docs/_generated", "Src/**", "**", "src/DotNet/Library/wwwroot/js/d.js"];
            var mismatches = new List<string>();
            foreach (string pattern in patterns)
            {
                string spelling = pattern.StartsWith('!') ? "!!" + pattern[1..] : "!" + pattern;
                await File.WriteAllTextAsync(Path.Combine(root, "biome.json"), BiomePolicy.Render([spelling]));
                HashSet<string> processed = NativeProcessed(biome, root);
                BiomeExclusions exclusions = BiomeExclusions.Compile([spelling]);
                foreach (string file in ParityFiles)
                {
                    bool nativeProcessed = processed.Contains(file);
                    bool ours = !exclusions.IsExcluded(file);
                    if (nativeProcessed != ours) { mismatches.Add($"{spelling} {file} native={nativeProcessed} matcher={ours}"); }
                }
            }

            await Assert.That(string.Join("; ", mismatches)).IsEqualTo(string.Empty);
        }
        finally { DeleteTree(root); }
    }

    private static readonly string[] ParityFiles =
    [
        "a.ts", "src/app.ts", "src/x/b.ts", "a/b.ts", "a/x/b.ts", "a/x/c.ts", ".hidden.ts", ".dot/x.ts", "x/x.ts", "deep/x.ts", "deep/y/z/x.ts",
        "src/Up.ts", "ax.ts", "ay.ts", "ay/z.ts", "src/DotNet/wwwroot/js/x.js", "src/wwwroot/js/y.js", "src/DotNet/Library/wwwroot/js/d.js",
        "src/DotNet/Library/wwwroot/js-helper.ts", "assets/generated/file.ts", "assets/generated-other/file.ts", "root.snapshot.json",
        "nested/a.snapshot.json", "docs/_generated/notes.md", "docs/_generated2/notes.md", "ASSETS.ts",
    ];

    private static void WriteParityMatrix(string root)
    {
        foreach (string file in ParityFiles)
        {
            string full = Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "const   a=1\n");
        }
    }

    private static void WriteExclusionMatrix(string root)
    {
        void Write(string relative, string content)
        {
            string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        Write("src/app.ts", "const   a=1\n");
        Write("src/DotNet/Library/wwwroot/js/dataflow-visualizer.js", new string(' ', FieldBundleBytes));
        Write("src/DotNet/Library/wwwroot/js/small-artifact.js", "const   s=1\n");
        Write("src/DotNet/wwwroot/js/zero-depth.js", "const   z=1\n");
        Write("src/DotNet/Library/wwwroot/js-helper.ts", "const   a=1\n");
        Write("src/wwwroot/js/outside.js", "const   a=1\n");
        Write("assets/generated/file.ts", "const   a=1\n");
        Write("assets/generated/broken.ts", "const = ;\n");
        Write("assets/generated-other/file.ts", "const   a=1\n");
        Write("root.snapshot.json", "{\"a\":   1}\n");
        Write("root.snapshot.json.keep.json", "{\"a\":   1}\n");
        Write("nested/a.snapshot.json", "{\"a\":   1}\n");
        Write("docs/_generated/notes.md", "# generated   notes\n");
        Write("docs/_generated2/notes.md", "# notes\n");
    }

    /// <summary>The processed file paths of one native verbose run over the repository (no write): the native enumeration is the oracle.</summary>
    private static HashSet<string> NativeProcessed(string biome, string root)
    {
        var start = new ProcessStartInfo(biome) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("format");
        start.ArgumentList.Add("--verbose");
        start.ArgumentList.Add(".");
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        var processed = new HashSet<string>(StringComparer.Ordinal);
        bool inList = false;
        foreach (string raw in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.Contains("Files processed:", StringComparison.Ordinal)) { inList = true; continue; }
            if (!inList) { continue; }
            if (line.Contains("VERBOSE", StringComparison.Ordinal) || line.Contains("Files fixed", StringComparison.Ordinal)) { break; }
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                string path = trimmed[2..].Trim().Replace('\\', '/');
                if (path.StartsWith("./", StringComparison.Ordinal)) { path = path[2..]; }
                processed.Add(path);
            }
        }

        return processed;
    }

    private static Dictionary<string, byte[]> Bytes(string root, IEnumerable<string> relatives)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string relative in relatives) { result[relative] = File.ReadAllBytes(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar))); }
        return result;
    }

    private static string FixtureOrSkip()
    {
        string? fixture = Environment.GetEnvironmentVariable(FixtureVariable);
        if (string.IsNullOrWhiteSpace(fixture))
        {
            Skip.Test($"Set {FixtureVariable} to a committed, Biome-2.6.10-adopted fixture repository that ignores node_modules (bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10, then dotnet autoformat init --biome) to run native interoperability.");
        }

        return fixture!;
    }

    /// <summary>Clones the committed fixture and copies its installed Biome package tree, so native execution happens in scratch only.</summary>
    private static string CloneFixture(string fixture)
    {
        string root = Path.Combine(Path.GetTempPath(), "biome-native-" + Guid.NewGuid().ToString("N"));
        Process.Start(new ProcessStartInfo("git", ["clone", "--no-hardlinks", "-q", fixture, root]) { WorkingDirectory = Path.GetTempPath(), UseShellExecute = false })!.WaitForExit();
        Git(root, "config", "core.autocrlf", "false");
        Git(root, "config", "user.email", "fixture@example.invalid");
        Git(root, "config", "user.name", "fixture");
        string sourceModules = Path.Combine(fixture, "node_modules", "@biomejs");
        if (!Directory.Exists(sourceModules)) { throw new InvalidOperationException($"{FixtureVariable} has no node_modules/@biomejs installation."); }
        CopyTree(sourceModules, Path.Combine(root, "node_modules", "@biomejs"));
        return root;
    }

    private static void WriteFixtureSources(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "src"));
        Directory.CreateDirectory(Path.Combine(root, "dist"));
        Directory.CreateDirectory(Path.Combine(root, "vendor"));
        File.WriteAllText(Path.Combine(root, "src", "sample.ts"), """
            import type { Foo } from "./foo";
            import { bar } from "./bar";
            var legacy = 1;
            let constant = 2;
            export enum Color { Red, Green = 5, Blue }
            export function run(input: string, obj?: { a?: { b: number } }) {
              const unusedVariable = 3;
              const maybe = obj?.a?.b;
              const val = (input as any);
              return [legacy, constant, maybe, val, bar] as const;
            }

            """);
        // Modernization candidates the native policy really rewrites under normalize: optional chaining, a type-only import used
        // in a type position, Array<T> shorthand, unsorted named specifiers, and side-effect imports whose order must remain.
        File.WriteAllText(Path.Combine(root, "src", "modern.ts"), """
            import { zeta, alpha } from "./named";
            import "./b-effect";
            import "./a-effect";
            import { Foo2 } from "./foo2";
            import { unusedImport } from "./unused";
            export function pick(obj: { a?: number } | undefined, list: Array<number>, t: Foo2) {
              const unusedLocal = 1;
              const ok = obj && obj.a;
              return [ok, list, t, zeta, alpha];
            }

            """);
        File.WriteAllText(Path.Combine(root, "src", "UPPER.TS"), "let upper = 1;\n");
        File.WriteAllText(Path.Combine(root, "src", "with space.ts"), "let spaced = 1;\n");
        File.WriteAllText(Path.Combine(root, "-dash.yml"), "key:   value\n");
        File.WriteAllText(Path.Combine(root, "src", "biome-keep.ts"), "// biome-ignore lint/style/useConst: native suppression fixture\nlet kept = 1;\n");
        File.WriteAllText(Path.Combine(root, "data.json"), "{\"a\":1}\n");
        File.WriteAllText(Path.Combine(root, "styles.scss"), "$v:red;.a{.b{color:$v}}\n");
        File.WriteAllText(Path.Combine(root, "page.html"), "<!doctype html><html><body><script>var a = 1;</script></body></html>\n");
        File.WriteAllText(Path.Combine(root, "readme.md"), "# Title\n\n```js\nconst   x=1\n```\n");
        File.WriteAllText(Path.Combine(root, "config.yaml"), "key:   value\nlist:\n- a\n- b\n");
        File.WriteAllText(Path.Combine(root, "dist", "bundle.js"), "var   bundle=1\n");
        File.WriteAllText(Path.Combine(root, "vendor", "lib.js"), "var   lib=1\n");
        File.WriteAllText(Path.Combine(root, "src", "app.min.js"), "var   min=1\n");
        File.WriteAllText(Path.Combine(root, "package-lock.json"), "{\"lock\":1}\n");
        File.WriteAllText(Path.Combine(root, "src", "keep.generated.ts"), "var   generated=1\n");
        // One unformatted file per remaining supported extension (the JS/TS family, JSONC, CSS, YML), so every extension is exercised.
        foreach (string name in new[] { "x.js", "x.jsx", "x.mjs", "x.cjs", "x.mts", "x.cts", "x.tsx" })
        {
            File.WriteAllText(Path.Combine(root, "src", name), "let a=1\n");
        }
        File.WriteAllText(Path.Combine(root, "x.jsonc"), "{\"a\":1}\n");
        File.WriteAllText(Path.Combine(root, "x.css"), "a{color:red}\n");
        File.WriteAllText(Path.Combine(root, "x.yml"), "k:   v\n");
    }

    private static Dictionary<string, string> Read(string root, params string[] relatives)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string relative in relatives) { result[relative] = File.ReadAllText(Path.Combine(root, relative)); }
        return result;
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static string Git(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) { throw new InvalidOperationException("git " + string.Join(' ', arguments) + " failed: " + error); }
        return output;
    }

    private static void DeleteTree(string root)
    {
        if (!Directory.Exists(root)) { return; }
        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) { File.SetAttributes(path, FileAttributes.Normal); }
        Directory.Delete(root, true);
    }
}
