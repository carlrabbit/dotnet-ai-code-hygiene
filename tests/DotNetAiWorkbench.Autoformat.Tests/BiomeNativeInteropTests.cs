using System.Diagnostics;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// Real native Biome interoperability (M0049 C1 F01). Each test clones an externally provisioned fixture into scratch, so the fixture is never
/// mutated, and runs the source-built Autoformat coordinator against the real Biome 2.6.10 executable. Expectations were observed from the native
/// executable on the same inputs; no test asserts a Workbench-side selection rule. Without AUTOFORMAT_BIOME_FIXTURE the tests are skipped with that
/// reason; an unprovisioned fixture is a blocker for acceptance, not a success.
/// </summary>
public sealed class BiomeNativeInteropTests
{
    private const string FixtureVariable = "AUTOFORMAT_BIOME_FIXTURE";

    /// <summary>The field bundle size reported by the owner (3,354,926 bytes), so the oversize and exclusion boundaries are real.</summary>
    private const int FieldBundleBytes = 3354926;

    [Test]
    public async Task FormatIsWhitespaceOnlyAndNormalizeAppliesCuratedModernizationWithSuppressionsKept()
    {
        string root = CloneFixture(FixtureOrSkip());
        try
        {
            WriteSample(root, "src/sample.ts", SampleTs);
            WriteSample(root, "src/modern.ts", ModernTs);
            WriteSample(root, "src/biome-keep.ts", "// biome-ignore lint/style/useConst: native suppression fixture\nlet kept = 1;\n");
            Commit(root, "sources");

            RewriteResult formatted = AutoformatCoordinator.Run(root, "format", ["src"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            string afterFormat = File.ReadAllText(Path.Combine(root, "src", "sample.ts"));
            await Assert.That(formatted.ChangedPaths.Contains("src/sample.ts")).IsTrue();
            // Whitespace only: declarations keep var/let, imports keep their order, and expression bodies are not rewritten.
            await Assert.That(afterFormat).Contains("var legacy = 1;");
            await Assert.That(afterFormat).Contains("let constant = 2;");
            await Assert.That(afterFormat).Contains("const val = input as any;");
            await Assert.That(afterFormat).Contains("    Red,");
            Commit(root, "formatted");

            RewriteResult normalized = AutoformatCoordinator.Run(root, "normalize", ["src"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            string sample = File.ReadAllText(Path.Combine(root, "src", "sample.ts"));
            string modern = File.ReadAllText(Path.Combine(root, "src", "modern.ts"));
            // Curated modernization the native policy really applies: var to const, type-only import, optional chaining, Array shorthand and
            // sorted named specifiers, all observed from the native executable.
            await Assert.That(sample).Contains("const legacy = 1;");
            await Assert.That(sample).Contains("import type { Foo } from \"./foo\";");
            await Assert.That(modern).Contains("const ok = obj?.a;");
            await Assert.That(modern).Contains("list: number[]");
            await Assert.That(modern).Contains("import { alpha, zeta } from \"./named\";");
            await Assert.That(modern).Contains("import type { Foo2 } from \"./foo2\";");
            // Preserved semantics: unused bindings and side-effect import order are not removed or reordered.
            await Assert.That(modern).Contains("const unusedLocal = 1;");
            await Assert.That(modern).Contains("import { unusedImport } from \"./unused\";");
            await Assert.That(modern.IndexOf("\"./b-effect\"", StringComparison.Ordinal)).IsLessThan(modern.IndexOf("\"./a-effect\"", StringComparison.Ordinal));
            // The biome-ignore suppression is respected: the suppressed declaration keeps let.
            await Assert.That(File.ReadAllText(Path.Combine(root, "src", "biome-keep.ts"))).Contains("let kept = 1;");
            await Assert.That(normalized.ChangedPaths.Contains("src/modern.ts")).IsTrue();
            await Assert.That(normalized.ChangedPaths.Contains("src/biome-keep.ts")).IsFalse();
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task RestrictedScopeAndProjectConfigurationLeaveExcludedAndAdjacentFilesByteIdentical()
    {
        string root = CloneFixture(FixtureOrSkip());
        try
        {
            // Project-owned selection, expressed in native syntax: negated patterns for generated and vendored output.
            string config = File.ReadAllText(Path.Combine(root, "biome.json")).Replace(
                "\"**/*.{ts,tS,Ts,TS}\"", "\"**/*.{ts,tS,Ts,TS}\", \"!**/dist\", \"!**/vendor\"", StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(root, "biome.json"), config);
            WriteSample(root, "src/requested.ts", "let   requested=1\n");
            WriteSample(root, "src/adjacent.ts", "let   adjacent=1\n");
            WriteSample(root, "dist/bundle.ts", "let   bundle=1\n");
            WriteSample(root, "vendor/lib.ts", "let   lib=1\n");
            Commit(root, "selection");
            byte[] adjacentBefore = File.ReadAllBytes(Path.Combine(root, "src", "adjacent.ts"));

            RewriteResult result = AutoformatCoordinator.Run(root, "format", ["src/requested.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(result.ChangedPaths).IsEquivalentTo(["src/requested.ts"]);
            await Assert.That(File.ReadAllText(Path.Combine(root, "src", "requested.ts"))).Contains("let requested = 1;");
            await Assert.That(File.ReadAllBytes(Path.Combine(root, "src", "adjacent.ts")).AsSpan().SequenceEqual(adjacentBefore)).IsTrue();

            // An explicit request for ignored-only input succeeds with no change (the native switch makes an unmatched request a non-error).
            byte[] bundleBefore = File.ReadAllBytes(Path.Combine(root, "dist", "bundle.ts"));
            RewriteResult ignored = AutoformatCoordinator.Run(root, "format", ["dist/bundle.ts", "vendor/lib.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(ignored.ChangedPaths.Count).IsEqualTo(0);
            await Assert.That(File.ReadAllBytes(Path.Combine(root, "dist", "bundle.ts")).AsSpan().SequenceEqual(bundleBefore)).IsTrue();
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task MalformedProjectConfigurationFailsWithTheNativeExitAndLeavesEveryByteUnchanged()
    {
        string root = CloneFixture(FixtureOrSkip());
        try
        {
            const string malformed = "{ \"formatter\": ";
            File.WriteAllText(Path.Combine(root, "biome.json"), malformed);
            WriteSample(root, "src/a.ts", "let   a=1\n");
            Commit(root, "malformed");
            byte[] sourceBefore = File.ReadAllBytes(Path.Combine(root, "src", "a.ts"));

            ProductException? error = null;
            try { AutoformatCoordinator.Run(root, "normalize", ["src/a.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null); }
            catch (ProductException observed) { error = observed; }
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("failed with exit code 1");
            await Assert.That(File.ReadAllText(Path.Combine(root, "biome.json"))).IsEqualTo(malformed);
            await Assert.That(File.ReadAllBytes(Path.Combine(root, "src", "a.ts")).AsSpan().SequenceEqual(sourceBefore)).IsTrue();
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task FieldRegressionExcludesTheGeneratedBundleAndKeepsNativeOversizeAndSyntaxBehavior()
    {
        string root = CloneFixture(FixtureOrSkip());
        try
        {
            // The owner's generated bundle is excluded by project configuration; the adjacent TypeScript change is formatted.
            string config = File.ReadAllText(Path.Combine(root, "biome.json")).Replace(
                "\"**/*.{ts,tS,Ts,TS}\"", "\"**/*.{ts,tS,Ts,TS}\", \"!**/generated\"", StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(root, "biome.json"), config);
            Directory.CreateDirectory(Path.Combine(root, "generated"));
            File.WriteAllText(Path.Combine(root, "generated", "bundle.ts"), new string(' ', FieldBundleBytes) + "let x=1\n");
            WriteSample(root, "src/change.ts", "let   change=1\n");
            Commit(root, "field");
            byte[] bundleBefore = File.ReadAllBytes(Path.Combine(root, "generated", "bundle.ts"));

            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["src/change.ts", "generated/bundle.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(result.ChangedPaths).IsEquivalentTo(["src/change.ts"]);
            await Assert.That(File.ReadAllBytes(Path.Combine(root, "generated", "bundle.ts")).AsSpan().SequenceEqual(bundleBefore)).IsTrue();

            // Oversized eligible input: the native executable skips it with a positioned warning and exits 0; the coordinator reports it as a notice.
            WriteSample(root, "src/oversize.ts", new string(' ', 1100000) + "let x=1;\n");
            Commit(root, "oversize");
            RewriteResult oversize = AutoformatCoordinator.Run(root, "normalize", ["src/oversize.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null);
            await Assert.That(oversize.ChangedPaths.Count).IsEqualTo(0);
            await Assert.That(oversize.Notices.Any(notice => notice.Contains("oversize.ts", StringComparison.Ordinal))).IsTrue();

            // Genuine syntax failure is a native error, never a success, and the source is left unchanged.
            WriteSample(root, "src/broken.ts", "const = ;\n");
            Commit(root, "broken");
            ProductException? error = null;
            try { AutoformatCoordinator.Run(root, "normalize", ["src/broken.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, null); }
            catch (ProductException observed) { error = observed; }
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("failed with exit code 1");
            await Assert.That(File.ReadAllText(Path.Combine(root, "src", "broken.ts"))).IsEqualTo("const = ;\n");
        }
        finally { DeleteTree(root); }
    }

    private const string SampleTs = """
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

        """;

    private const string ModernTs = """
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

        """;

    private static string FixtureOrSkip()
    {
        string? fixture = Environment.GetEnvironmentVariable(FixtureVariable);
        if (string.IsNullOrWhiteSpace(fixture))
        {
            Skip.Test($"Set {FixtureVariable} to a committed Biome 2.6.10 fixture repository (package.json, biome.json, installed node_modules/@biomejs; see the M0049 C1 correction).");
        }

        return fixture!;
    }

    /// <summary>Clones the committed fixture into scratch and copies its installed Biome package tree; the fixture itself is never mutated.</summary>
    private static string CloneFixture(string fixture)
    {
        string root = Path.Combine(Path.GetTempPath(), "biome-native-" + Guid.NewGuid().ToString("N"));
        Git(Path.GetTempPath(), "clone", "--no-hardlinks", "-q", fixture, root);
        Git(root, "config", "core.autocrlf", "false");
        Git(root, "config", "user.email", "fixture@localhost");
        Git(root, "config", "user.name", "fixture");
        string sourceModules = Path.Combine(fixture, "node_modules", "@biomejs");
        if (!Directory.Exists(sourceModules)) { throw new InvalidOperationException($"{FixtureVariable} has no node_modules/@biomejs installation."); }
        CopyTree(sourceModules, Path.Combine(root, "node_modules", "@biomejs"));
        return root;
    }

    private static void WriteSample(string root, string relative, string content)
    {
        string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private static void Commit(string root, string message)
    {
        Git(root, "add", "-A");
        Git(root, "commit", "-q", "--allow-empty", "-m", message);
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
