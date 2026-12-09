using System.Diagnostics;
using DotNetAiWorkbench.Autoformat.Core;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>Shared fixture helpers for the lifecycle tests: a committed repository with a real SDK project and adopted or unadopted Biome.</summary>
internal static class LifecycleTestSupport
{
    internal const string ProjectFile = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include=\"Modern.cs\" /><Compile Include=\"Second.cs\" /></ItemGroup></Project>";

    /// <summary>A committed repository: an SDK project owning Modern.cs and Second.cs, the managed .editorconfig, and optionally the canonical biome.json.</summary>
    internal static string CreateRepository(bool adopt)
    {
        string root = CreateRoot();
        Git(root, "init", "-q");
        Git(root, "config", "core.autocrlf", NativeText.GitAutocrlf);
        Git(root, "config", "user.email", "fixture@example.invalid");
        Git(root, "config", "user.name", "fixture");
        NativeText.WriteAllText(Path.Combine(root, ".gitignore"), "**/obj/\n**/bin/\n");
        NativeText.WriteAllText(Path.Combine(root, "Fixture.csproj"), ProjectFile);
        AutoformatPolicy.Initialize(root);
        NativeText.WriteAllText(Path.Combine(root, "Modern.cs"), "class Modern\n{\n    public int[] Values() { return new int[] { 1, 2 }; }\n}\n");
        NativeText.WriteAllText(Path.Combine(root, "Second.cs"), "class Second\n{\n    public int[] Values() { return new int[] { 3, 4 }; }\n}\n");
        NativeText.WriteAllText(Path.Combine(root, "notes.txt"), "notes\n");
        if (adopt) { BiomePolicy.Initialize(root); }
        CommitAll(root, "baseline");
        return root;
    }

    internal static void AddBiomeSources(string root, params string[] relatives)
    {
        foreach (string relative in relatives)
        {
            string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            NativeText.WriteAllText(full, "let value = 1;\n");
        }

        CommitAll(root, "biome sources");
    }

    internal static BiomeSeams Seams(Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> runner) =>
        new(_ => new BiomeTool("fixture/biome.exe", BiomePolicy.FixtureVersion), runner);

    /// <summary>Records each SDK phase call and returns success without touching sources.</summary>
    internal static CSharpSeams RecordingSdk(List<string> phases, Func<string, (int ExitCode, string Output)>? restore = null) =>
        new((_, phase, _, _, _) => { phases.Add(phase); return (0, string.Empty); }, restore ?? (_ => (0, string.Empty)));

    /// <summary>A deterministic native stand-in: each selected file becomes a fixed form and the summary is native-shaped.</summary>
    internal static Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> FakeNative(string root, List<string[]> calls) => (_, args) =>
    {
        calls.Add(args.ToArray());
        string[] files = args.Where(argument => argument.StartsWith("./", StringComparison.Ordinal)).ToArray();
        foreach (string argument in files)
        {
            NativeText.WriteAllText(Path.Combine(root, argument[2..].Replace('/', Path.DirectorySeparatorChar)), "const formatted = 1;\n");
        }

        string verb = args[0] == "format" ? "Formatted" : "Checked";
        return (0, $"{verb} {files.Length} file{(files.Length == 1 ? "" : "s")} in 1ms. Fixed {files.Length} file{(files.Length == 1 ? "" : "s")}.");
    };

    internal static ProductException? Capture(Action action)
    {
        try { action(); return null; }
        catch (ProductException error) { return error; }
    }

    internal static string CreateRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "lifecycle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    internal static void CommitAll(string root, string message)
    {
        Git(root, "add", "-A");
        Git(root, "commit", "-q", "-m", message);
    }

    internal static void Git(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        using Process process = Process.Start(start)!;
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) { throw new InvalidOperationException("git " + string.Join(' ', arguments) + " failed: " + error); }
    }

    internal static void DeleteTree(string root)
    {
        if (!Directory.Exists(root)) { return; }
        // Git object files are read-only; clear attributes on everything beneath the root without following junctions or symbolic links.
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        foreach (string path in Directory.EnumerateFileSystemEntries(root, "*", options)) { File.SetAttributes(path, FileAttributes.Normal); }
        File.SetAttributes(root, FileAttributes.Normal);
        Directory.Delete(root, true);
    }
}
