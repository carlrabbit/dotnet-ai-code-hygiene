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


    /// <summary>The consumer exclusions of the M0046 field-test matrix (canonical positives followed by these negatives, in this order).</summary>
    private static readonly string[] MatrixExclusions = ["!src/DotNet/**/wwwroot/js/**", "!!assets/generated", "!**/*.snapshot.json", "!docs/_generated"];

    /// <summary>The field-test bundle size reported by the owner (3,354,926 bytes), reproduced exactly so the 1 MiB bound is genuinely exceeded.</summary>
    private const int FieldBundleBytes = 3354926;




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
