using System.Diagnostics;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// M0049 C1 F02: the C# compatibility preflight through the real MSBuildWorkspace provider. Each fixture is a disposable committed project with
/// an authored .editorconfig; the formatter seam records every phase so a refused normalize proves zero writes. Format never runs the preflight.
/// </summary>
public sealed class CSharpWorkspacePreferenceTests
{
    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>";
    private const string Conflict = "[*.cs]\ncsharp_style_var_elsewhere = true:warning\n";
    private const string Compatible = "[*.cs]\ncsharp_style_var_elsewhere = false:warning\n";
    private const string Source = "class Sample { }\n";
    private const string GlobalConfigProject = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><GlobalAnalyzerConfigFiles Include=\"Fixture.globalconfig\" /></ItemGroup></Project>";
    private const string GlobalConflict = "is_global = true\nglobal_level = 1\ncsharp_style_var_elsewhere = true:warning\n";

    [Test]
    public async Task RootIncompatibleEffectivePreferenceRefusesNormalizeBeforeAnyPhaseAndChangesNoBytes()
    {
        string root = await FixtureAsync(("Fixture.csproj", Project), (".editorconfig", Conflict), ("Sample.cs", "class Sample { var   x = 1; }\n"));
        try
        {
            var phases = new List<string>();
            string source = Path.Combine(root, "Sample.cs");
            byte[] before = await File.ReadAllBytesAsync(source);
            ProductException? error = null;
            try { Run(root, "normalize", source, phases); }
            catch (ProductException observed) { error = observed; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("csharp_style_var_elsewhere=true");
            await Assert.That(error.Message).Contains("e.g. Sample.cs");
            await Assert.That(phases.Count).IsEqualTo(0);
            await Assert.That((await File.ReadAllBytesAsync(source)).AsSpan().SequenceEqual(before)).IsTrue();
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>
    /// M0049 A3 (.globalconfig coverage): a recognized incompatible preference supplied by a global analyzer configuration is effective for
    /// the selected source through the real workspace and is refused by the normalize preflight before any phase, with unchanged bytes.
    /// </summary>
    [Test]
    public async Task GlobalConfigIncompatibleEffectivePreferenceRefusesNormalizeBeforeAnyPhaseAndChangesNoBytes()
    {
        string root = await FixtureAsync(("Fixture.csproj", GlobalConfigProject), ("Fixture.globalconfig", GlobalConflict), ("Sample.cs", "class Sample { var   x = 1; }\n"));
        try
        {
            var phases = new List<string>();
            string source = Path.Combine(root, "Sample.cs");
            byte[] before = await File.ReadAllBytesAsync(source);
            ProductException? error = null;
            try { Run(root, "normalize", source, phases); }
            catch (ProductException observed) { error = observed; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("csharp_style_var_elsewhere=true");
            await Assert.That(error.Message).Contains("e.g. Sample.cs");
            await Assert.That(phases.Count).IsEqualTo(0);
            await Assert.That((await File.ReadAllBytesAsync(source)).AsSpan().SequenceEqual(before)).IsTrue();
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public async Task NestedIncompatibleEffectivePreferenceRefusesOnlyItsOwnScopeAndPreservesTheCompatibleSibling()
    {
        string root = await FixtureAsync(
            ("Fixture.csproj", Project),
            ("nested/.editorconfig", Conflict),
            ("nested/Bad.cs", Source),
            ("Good.cs", Source));
        try
        {
            var phases = new List<string>();
            string bad = Path.Combine(root, "nested", "Bad.cs");
            ProductException? error = null;
            try { Run(root, "normalize", bad, phases); }
            catch (ProductException observed) { error = observed; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("e.g. nested");
            await Assert.That(phases.Count).IsEqualTo(0);

            // The compatible root-scope file is not blocked by the nested conflict when it is the only selected target.
            var compatiblePhases = new List<string>();
            Run(root, "normalize", Path.Combine(root, "Good.cs"), compatiblePhases);
            await Assert.That(compatiblePhases.Count).IsGreaterThan(0);
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public async Task CompatibleSeededPreferenceAndAbsentConfigurationAreAcceptedByNormalize()
    {
        string seeded = await FixtureAsync(("Fixture.csproj", Project), (".editorconfig", Compatible), ("Sample.cs", Source));
        string absent = await FixtureAsync(("Fixture.csproj", Project), ("Sample.cs", Source));
        try
        {
            var seededPhases = new List<string>();
            Run(seeded, "normalize", Path.Combine(seeded, "Sample.cs"), seededPhases);
            await Assert.That(seededPhases.Count).IsGreaterThan(0);

            var absentPhases = new List<string>();
            Run(absent, "normalize", Path.Combine(absent, "Sample.cs"), absentPhases);
            await Assert.That(absentPhases.Count).IsGreaterThan(0);
        }
        finally
        {
            Directory.Delete(seeded, true);
            Directory.Delete(absent, true);
        }
    }

    [Test]
    public async Task FormatNeverRunsThePreflightAndSucceedsWithAnIncompatibleEffectivePreference()
    {
        string root = await FixtureAsync(("Fixture.csproj", Project), (".editorconfig", Conflict), ("Sample.cs", Source));
        try
        {
            var phases = new List<string>();
            Run(root, "format", Path.Combine(root, "Sample.cs"), phases);
            await Assert.That(phases.Count).IsGreaterThan(0);
        }
        finally { Directory.Delete(root, true); }
    }

    private static void Run(string root, string mode, string file, List<string> phases)
    {
        var seams = new CSharpSeams((_, phase, _, _, _) =>
        {
            phases.Add(phase);
            return (0, string.Empty);
        }, null);
        AutoformatCoordinator.RunCSharp(root, mode, [file], true, ExecutionInvocation.Disabled.Root, false, seams);
    }

    /// <summary>A disposable repository with a real restored project and the given files; no git is required by the C# pipeline path.</summary>
    private static async Task<string> FixtureAsync(params (string Path, string Content)[] files)
    {
        string root = Path.Combine(Path.GetTempPath(), "csharp-preference-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        foreach ((string relative, string content) in files)
        {
            string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await NativeText.WriteAllTextAsync(full, content);
        }

        using Process process = Process.Start(new ProcessStartInfo("dotnet", ["restore", Path.Combine(root, "Fixture.csproj"), "--ignore-failed-sources"]) { WorkingDirectory = root, UseShellExecute = false })!;
        await process.WaitForExitAsync();
        await Assert.That(process.ExitCode).IsEqualTo(0);
        return root;
    }
}
