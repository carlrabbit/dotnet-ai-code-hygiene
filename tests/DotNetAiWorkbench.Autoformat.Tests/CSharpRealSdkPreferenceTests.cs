using System.Diagnostics;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// M0049 C2 F03: real SDK format and normalize through the production C# pipeline (no fake phase runner). A root configuration and a nested
/// configuration choose different indentation. Format applies each one to its own file; a selected nested normalize refuses the recognized
/// indent_size conflict before any write, while an unselected nested conflict does not block the root.
/// </summary>
public sealed class CSharpRealSdkPreferenceTests
{
    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>";
    private const string RootEditorConfig = "root = true\n\n[*.cs]\nindent_style = space\nindent_size = 4\n";
    private const string NestedEditorConfig = "[*.cs]\nindent_style = space\nindent_size = 2\n";
    private const string Source = "namespace Sample\n{\nclass Type\n{\nvoid Method()\n{\nint value = 1;\n}\n}\n}\n";

    [Test]
    public async Task RealSdkFormatRespectsDistinctRootAndNestedIndentAndNormalizeRefusesOnlyTheSelectedNestedConflict()
    {
        string root = await FixtureAsync(
            ("Fixture.csproj", Project),
            (".editorconfig", RootEditorConfig),
            ("Root.cs", Source),
            ("nested/.editorconfig", NestedEditorConfig),
            ("nested/Nested.cs", Source));
        try
        {
            string rootFile = Path.Combine(root, "Root.cs");
            string nestedFile = Path.Combine(root, "nested", "Nested.cs");
            byte[] rootConfig = await File.ReadAllBytesAsync(Path.Combine(root, ".editorconfig"));
            byte[] nestedConfig = await File.ReadAllBytesAsync(Path.Combine(root, "nested", ".editorconfig"));

            // Format: real SDK, no preflight. Root applies 4 spaces; the nested configuration applies 2 spaces to its own file.
            AutoformatCoordinator.RunCSharp(root, "format", [rootFile, nestedFile], noRestore: false, ExecutionInvocation.Disabled.Root, requireCleanCheckpoint: false, csharpSeams: null);
            string formattedRoot = await NativeText.ReadAllTextLfAsync(rootFile);
            string formattedNested = await NativeText.ReadAllTextLfAsync(nestedFile);
            // Method sits at depth two (namespace, class): 4-space root gives 8 spaces; 2-space nested gives 4 spaces.
            await Assert.That(formattedRoot).Contains("\n        void Method()");
            await Assert.That(formattedNested).Contains("\n    void Method()");
            await Assert.That(formattedNested.Contains("\n        void Method()", StringComparison.Ordinal)).IsFalse();

            // Selected nested normalize: indent_size=2 is not the compatible layout step, so it is refused before any write.
            byte[] nestedBefore = await File.ReadAllBytesAsync(nestedFile);
            ProductException? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [nestedFile], noRestore: false, ExecutionInvocation.Disabled.Root, requireCleanCheckpoint: false, csharpSeams: null); }
            catch (ProductException observed) { error = observed; }
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("indent_size");
            await Assert.That((await File.ReadAllBytesAsync(nestedFile)).AsSpan().SequenceEqual(nestedBefore)).IsTrue();

            // Unselected nested conflict does not block the compatible root: the root normalize runs and succeeds.
            RewriteResult rootNormalized = AutoformatCoordinator.RunCSharp(root, "normalize", [rootFile], noRestore: false, ExecutionInvocation.Disabled.Root, requireCleanCheckpoint: false, csharpSeams: null);
            await Assert.That(rootNormalized.ExecutedPhases.Count).IsGreaterThan(0);

            // Configuration bytes are never changed by format or normalize.
            await Assert.That((await File.ReadAllBytesAsync(Path.Combine(root, ".editorconfig"))).AsSpan().SequenceEqual(rootConfig)).IsTrue();
            await Assert.That((await File.ReadAllBytesAsync(Path.Combine(root, "nested", ".editorconfig"))).AsSpan().SequenceEqual(nestedConfig)).IsTrue();
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>A disposable project with the given files and a restored SDK project (same provisioning as the workspace preference tests).</summary>
    private static async Task<string> FixtureAsync(params (string Path, string Content)[] files)
    {
        string root = Path.Combine(Path.GetTempPath(), "csharp-sdk-preference-" + Guid.NewGuid().ToString("N"));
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
