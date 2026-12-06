using System.Diagnostics;
using DotNetAiCodeHygiene.Core;
using DotNetAiWorkbench.Autoformat.Core;
using TUnit.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Hygiene's delegated C# formatting at its production boundary: the mapped result and exceptions of <see cref="HygieneFormatting"/>, reaching the
/// real C# lifecycle. The explicit-file rejection needs no SDK; the delegation regression runs the real SDK on a disposable repository.
/// </summary>
[Category("Interop")]
public sealed class HygieneFormattingInteropTests
{
    [Test]
    public async Task UnsupportedExplicitFileIsRejectedBeforeAnyFormatterRuns()
    {
        string root = ControlledDependencies.CreateRepository("hygiene-rewrite-routing");
        try
        {
            ProductException error = Assert.Throws<ProductException>(() => HygieneFormatting.Run(root, "normalize", ["--changed"]));
            await Assert.That(error.Message).IsEqualTo("Target does not exist: --changed");
        }
        finally { Directory.Delete(root, true); }
    }

    // A3.4: the production Hygiene operation normalizes an explicit C# source in a repository with a pre-existing dirty unrelated source, an
    // adopted Biome policy and no native Biome package. The C# mutation succeeds, the Biome source and the unrelated edit are byte-preserved,
    // and no Biome phase or rule is reported.
    [Test]
    public async Task DelegatedCSharpNormalizationSucceedsInADirtyWorktreeWithoutTouchingBiome()
    {
        string root = Path.Combine(Path.GetTempPath(), "hygiene-delegation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Git(root, "init", "-q");
            Git(root, "config", "core.autocrlf", "false");
            Git(root, "config", "user.email", "fixture@example.invalid");
            Git(root, "config", "user.name", "fixture");
            await File.WriteAllTextAsync(Path.Combine(root, ".gitignore"), "**/obj/\n**/bin/\n");
            await File.WriteAllTextAsync(Path.Combine(root, "Fixture.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(root, "Sample.cs"), "class Sample { static void Run(string[] args) { var count = 0; if (count > 1) { count--; } } }\n");
            await File.WriteAllTextAsync(Path.Combine(root, "Unrelated.cs"), "class Unrelated { }\n");
            await File.WriteAllTextAsync(Path.Combine(root, "app.ts"), "let value = 1;\n");
            BiomePolicy.Initialize(root);
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "baseline");

            // The pre-existing, unrelated, uncommitted edit that Hygiene's delegation must not revert.
            const string unrelatedEdit = "class Unrelated   {   public int Kept;   }\n";
            await File.WriteAllTextAsync(Path.Combine(root, "Unrelated.cs"), unrelatedEdit);

            RewriteResult result = HygieneFormatting.Run(root, "normalize", ["Sample.cs"]);

            await Assert.That(result.ChangedPaths.Contains("Sample.cs")).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Sample.cs"))).Contains("int count = 0;");
            await Assert.That(result.SelectedRuleIds.Any(rule => rule.StartsWith("biome.", StringComparison.Ordinal))).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "app.ts"))).IsEqualTo("let value = 1;\n");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Unrelated.cs"))).IsEqualTo(unrelatedEdit);
        }
        finally { DeleteTree(root); }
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
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        foreach (string path in Directory.EnumerateFileSystemEntries(root, "*", options)) { File.SetAttributes(path, FileAttributes.Normal); }
        Directory.Delete(root, true);
    }
}
