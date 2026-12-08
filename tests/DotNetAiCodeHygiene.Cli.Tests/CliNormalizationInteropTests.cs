using System.Diagnostics;
using System.Text.Json;
using DotNetAiCodeHygiene.Cli;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;
using TUnit.Core;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// The one real normalization delegation: a disposable Git repository holding one small committed SDK project, a valid
/// profile written in-process with controlled evaluation (no CLI lifecycle), and exactly one real Autoformat normalize pass
/// through <see cref="HygieneDependencies.Production"/>. Independent expectations: the protected native IDE0090 suppression and
/// its eligible neighbouring rewrite in the changed file, an unchanged neighbouring file, the exact changed path, and HEAD and
/// the index left as the checkpoint made them. Removed-option rejection and argument forwarding belong to Unit and Autoformat.
/// </summary>
[Category("Interop")]
public sealed class CliNormalizationInteropTests
{
    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>";

    [Test]
    public async Task NormalizeRewritesOnlyTheEligibleAdjacentSourceAndPreservesTheProtectedNativeSuppression()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-normalize-interop-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "app"));
            Git(repo, "init", "-q", "-b", "main");
            Git(repo, "config", "user.email", "fixture@example.invalid");
            Git(repo, "config", "user.name", "Normalization Fixture");
            await File.WriteAllTextAsync(Path.Combine(repo, "app", "app.csproj"), Project);
            string native = Path.Combine(repo, "app", "Native.cs");
            await File.WriteAllTextAsync(native,
                "public class Native\n{\n#pragma warning disable IDE0090 // This explicit construction is required by the serializer contract.\n    public object Explicit = new object();\n#pragma warning restore IDE0090\n    public object Ordinary = new object();\n    public int Count = default(int);\n}\n");
            string neighbour = Path.Combine(repo, "app", "Neighbour.cs");
            const string unchanged = "public class Neighbour\n{\n    public string Name { get; } = \"fixed\";\n}\n";
            await File.WriteAllTextAsync(neighbour, unchanged);

            // The valid profile is written in-process with controlled evaluation: setup runs no CLI lifecycle and no SDK evaluation.
            _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();
            Git(repo, "add", "-A");
            Git(repo, "commit", "-q", "-m", "normalization fixture");
            string headBefore = Git(repo, "rev-parse", "HEAD");

            Invocation normalize = await RunProduction(repo, "normalize", "--output", "json");

            await Assert.That(normalize.ExitCode).IsEqualTo(0);
            using (JsonDocument json = JsonDocument.Parse(normalize.StandardOutput))
            {
                await Assert.That(json.RootElement.GetProperty("changedPaths").EnumerateArray().Select(path => path.GetString()).ToArray()).IsEquivalentTo(new[] { "app/Native.cs" });
            }
            string rewritten = await File.ReadAllTextAsync(native);
            await Assert.That(rewritten).Contains("public object Explicit = new object();");
            await Assert.That(rewritten).Contains("public object Ordinary = new();");
            await Assert.That(rewritten).Contains("public int Count = default;");
            await Assert.That(await File.ReadAllTextAsync(neighbour)).IsEqualTo(unchanged);

            // Hygiene never commits, stages or resets: HEAD is the checkpoint it started from and nothing is staged.
            await Assert.That(Git(repo, "rev-parse", "HEAD")).IsEqualTo(headBefore);
            await Assert.That(Git(repo, "diff", "--cached", "--name-only")).IsEmpty();
        }
        finally { CliTestFiles.DeleteTree(repo); }
    }

    /// <summary>
    /// M0049 C1 F02, delegated Hygiene normalize: an incompatible effective preference in a nested configuration is refused by the same
    /// targeted preflight before any write, with HEAD, the index and the selected bytes unchanged.
    /// </summary>
    [Test]
    public async Task NormalizeRefusesAnIncompatibleNestedPreferenceBeforeAnyWriteThroughTheProductionDelegation()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-normalize-preference-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "app"));
            Git(repo, "init", "-q", "-b", "main");
            Git(repo, "config", "user.email", "fixture@example.invalid");
            Git(repo, "config", "user.name", "Normalization Fixture");
            await File.WriteAllTextAsync(Path.Combine(repo, "app", "app.csproj"), Project);
            string native = Path.Combine(repo, "app", "Native.cs");
            const string source = "public class Native\n{\n    public object Ordinary = new object();\n}\n";
            await File.WriteAllTextAsync(native, source);
            // The nested configuration overrides the seeded root value with an incompatible effective preference.
            await File.WriteAllTextAsync(Path.Combine(repo, "app", ".editorconfig"), "[*.cs]\ncsharp_style_var_elsewhere = true:warning\n");

            _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();
            Git(repo, "add", "-A");
            Git(repo, "commit", "-q", "-m", "preference fixture");
            string headBefore = Git(repo, "rev-parse", "HEAD");
            byte[] before = await File.ReadAllBytesAsync(native);

            Invocation normalize = await RunProduction(repo, "normalize", "--output", "json");

            await Assert.That(normalize.ExitCode).IsNotEqualTo(0);
            await Assert.That(normalize.StandardError).Contains("csharp_style_var_elsewhere=true");
            await Assert.That((await File.ReadAllBytesAsync(native)).AsSpan().SequenceEqual(before)).IsTrue();
            await Assert.That(Git(repo, "rev-parse", "HEAD")).IsEqualTo(headBefore);
            await Assert.That(Git(repo, "diff", "--cached", "--name-only")).IsEmpty();
        }
        finally { CliTestFiles.DeleteTree(repo); }
    }

    private sealed record Invocation(int ExitCode, string StandardOutput, string StandardError);

    /// <summary>Runs the real command composition with the production Git and Autoformat boundaries, rooted at <paramref name="repo"/>.</summary>
    private static async Task<Invocation> RunProduction(string repo, params string[] arguments)
    {
        using var standardOutput = new StringWriter();
        using var standardError = new StringWriter();
        CliInvocation invocation = CliInvocation.Host() with
        {
            Out = standardOutput,
            Error = standardError,
            WorkingDirectory = repo,
            Dependencies = HygieneDependencies.Production,
        };
        int exitCode = await HygieneCommandLine.InvokeAsync(arguments, invocation);
        return new Invocation(exitCode, standardOutput.ToString(), standardError.ToString());
    }

    private static string Git(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) { throw new InvalidOperationException("git " + string.Join(' ', arguments) + ": " + error); }
        return output.Trim();
    }
}
