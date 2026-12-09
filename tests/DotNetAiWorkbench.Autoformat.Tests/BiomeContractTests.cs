using DotNetAiWorkbench.Autoformat.Core;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>M0049 A2 presence-only Biome adoption, native invocation arguments and the C# effective-preference predicate.</summary>
public sealed class BiomeContractTests
{
    [Test]
    public async Task AbsentRootConfigurationIsClassifiedAbsent()
    {
        string root = CreateRoot();
        try { await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Absent); }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AnyExistingSingleRootConfigurationIsAdoptedWithoutParsingItsContent()
    {
        string root = CreateRoot();
        try
        {
            await NativeText.WriteAllTextAsync(Path.Combine(root, "biome.jsonc"), "{ not even json");
            await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Adopted);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task BothRootConfigurationsAreAConflictAndInitializationRefusesWithoutWriting()
    {
        string root = CreateRoot();
        try
        {
            await NativeText.WriteAllTextAsync(Path.Combine(root, "biome.json"), "{}");
            await NativeText.WriteAllTextAsync(Path.Combine(root, "biome.jsonc"), "{}");
            await Assert.That(BiomePolicy.Classify(root)).IsEqualTo(BiomePolicy.AdoptionState.Conflict);
            Exception? error = null;
            try { BiomePolicy.InitializeWithOutcome(root); }
            catch (Exception caught) { error = caught; }
            await Assert.That(error).IsNotNull();
            await Assert.That(await NativeText.ReadAllTextLfAsync(Path.Combine(root, "biome.json"))).IsEqualTo("{}");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ExistingRootConfigurationIsPreservedByteForByteAndCreatesNothing()
    {
        string root = CreateRoot();
        try
        {
            const string custom = "{\n  \"linter\": { \"enabled\": false }\n}\r\n";
            await NativeText.WriteAllTextAsync(Path.Combine(root, "biome.json"), custom);
            BiomePolicy.BiomeInitOutcome outcome = BiomePolicy.InitializeWithOutcome(root);
            await Assert.That(outcome.State).IsEqualTo(BiomePolicy.BiomeInitState.Ready);
            await Assert.That(outcome.Changed).IsFalse();
            // Byte preservation: the existing file's raw bytes are unchanged (the fixture wrote them with native line endings).
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "biome.json"))).IsEqualTo(NativeText.Convert(custom));
            await Assert.That(File.Exists(Path.Combine(root, ".editorconfig"))).IsFalse();
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task BatchArgumentsUseNativeDiscoveryAndNeverPassAConfigPath()
    {
        var tool = new BiomeTool("biome", "2.6.10");
        var work = new BiomeWork("normalize", ["src/a.ts", "src/b.json"], tool);
        IReadOnlyList<string[]> batches = BiomePipeline.Batches(work);
        await Assert.That(batches.Count).IsEqualTo(1);
        string[] arguments = batches[0];
        await Assert.That(arguments[0]).IsEqualTo("check");
        await Assert.That(arguments).Contains("--no-errors-on-unmatched");
        await Assert.That(arguments.Any(argument => argument.StartsWith("--config-path", StringComparison.Ordinal))).IsFalse();
        await Assert.That(arguments.Any(argument => argument.StartsWith("--config", StringComparison.Ordinal))).IsFalse();
    }


    private static string CreateRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "biome-contract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        return root;
    }

    private static void DeleteTree(string root)
    {
        if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
    }

    /// <summary>A minimal effective-option source backed by a dictionary; absent keys are unset.</summary>
    private sealed class FakeOptions(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            if (values.TryGetValue(key, out string? found)) { value = found; return true; }
            value = string.Empty;
            return false;
        }
    }
}
