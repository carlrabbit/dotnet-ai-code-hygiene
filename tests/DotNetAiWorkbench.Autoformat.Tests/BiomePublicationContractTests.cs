using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// M0049 C1 F05 and F06: non-replacing Biome root publication, and the single root classification of authorized Biome candidates in every run.
/// </summary>
public sealed class BiomePublicationContractTests
{
    [Test]
    public async Task ConcurrentJsonCreationBeforePublicationIsRefusedAndNeverReplaced()
    {
        string root = LifecycleTestSupport.CreateRepository(adopt: false);
        try
        {
            string json = Path.Combine(root, "biome.json");
            Exception? error = null;
            try
            {
                BiomePolicy.InitializeWithOutcome(root, beforePublish: () => NativeText.WriteAllText(json, "{\"concurrent\":true}\n"));
            }
            catch (Exception observed) { error = observed; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("created concurrently");
            await Assert.That(await NativeText.ReadAllTextLfAsync(json)).IsEqualTo("{\"concurrent\":true}\n");
            await Assert.That(Directory.EnumerateFiles(root, "biome.json.autoformat-*").Any()).IsFalse();
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task ConcurrentJsoncCreationBeforePublicationIsRefusedAndTheTemplateIsNotWritten()
    {
        string root = LifecycleTestSupport.CreateRepository(adopt: false);
        try
        {
            string jsonc = Path.Combine(root, "biome.jsonc");
            Exception? error = null;
            try
            {
                BiomePolicy.InitializeWithOutcome(root, beforePublish: () => NativeText.WriteAllText(jsonc, "// owned\n{}\n"));
            }
            catch (Exception observed) { error = observed; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("created concurrently");
            await Assert.That(File.Exists(Path.Combine(root, "biome.json"))).IsFalse();
            await Assert.That(await NativeText.ReadAllTextLfAsync(jsonc)).IsEqualTo("// owned\n{}\n");
            await Assert.That(Directory.EnumerateFiles(root, "*.autoformat-*").Any()).IsFalse();
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task DirectoryAtARootConfigurationNameIsRefusedWithoutChangingIt()
    {
        string root = LifecycleTestSupport.CreateRepository(adopt: false);
        try
        {
            string directory = Path.Combine(root, "biome.json");
            Directory.CreateDirectory(directory);
            NativeText.WriteAllText(Path.Combine(directory, "keep.txt"), "owned\n");
            ProductException? error = null;
            try { BiomePolicy.InitializeWithOutcome(root); }
            catch (ProductException observed) { error = observed; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("is a directory");
            await Assert.That(await NativeText.ReadAllTextLfAsync(Path.Combine(directory, "keep.txt"))).IsEqualTo("owned\n");
            await Assert.That(Directory.EnumerateFiles(root, "*.autoformat-*").Any()).IsFalse();
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task ImplicitRunWithBothRootConfigurationsFailsBeforeAnyFormatterAndChangesNoBytes()
    {
        string root = LifecycleTestSupport.CreateRepository(adopt: false);
        NativeText.WriteAllText(Path.Combine(root, "biome.json"), "{}\n");
        NativeText.WriteAllText(Path.Combine(root, "biome.jsonc"), "{}\n");
        NativeText.WriteAllText(Path.Combine(root, "Orphan.cs"), "class Orphan { void Run() { var   x = 1; } }\n");
        NativeText.WriteAllText(Path.Combine(root, "web.ts"), "let   value = 1;\n");
        LifecycleTestSupport.CommitAll(root, "both roots");
        byte[] before = File.ReadAllBytes(Path.Combine(root, "web.ts"));
        byte[] csBefore = File.ReadAllBytes(Path.Combine(root, "Orphan.cs"));
        var phases = new List<string>();
        var calls = new List<string[]>();
        try
        {
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            ProductException? error = null;
            try
            {
                AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, invocation.Root,
                    LifecycleTestSupport.Seams(LifecycleTestSupport.FakeNative(root, calls)), LifecycleTestSupport.RecordingSdk(phases));
            }
            catch (ProductException observed) { error = observed; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("both a root biome.json and a biome.jsonc exist");
            await Assert.That(phases.Count).IsEqualTo(0);
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(File.ReadAllBytes(Path.Combine(root, "web.ts")).AsSpan().SequenceEqual(before)).IsTrue();
            await Assert.That(File.ReadAllBytes(Path.Combine(root, "Orphan.cs")).AsSpan().SequenceEqual(csBefore)).IsTrue();
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task ImplicitRunWithoutAnyRootConfigurationSkipsBiomeCandidatesWithANoticeAndStillFormatsCSharp()
    {
        string root = LifecycleTestSupport.CreateRepository(adopt: false);
        NativeText.WriteAllText(Path.Combine(root, "web.ts"), "let   value = 1;\n");
        NativeText.WriteAllText(Path.Combine(root, "Orphan.cs"), "class Orphan { void Run() { var   x = 1; } }\n");
        LifecycleTestSupport.CommitAll(root, "absent root");
        var phases = new List<string>();
        var calls = new List<string[]>();
        try
        {
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, invocation.Root,
                LifecycleTestSupport.Seams(LifecycleTestSupport.FakeNative(root, calls)), LifecycleTestSupport.RecordingSdk(phases));

            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(result.Notices.Any(notice => notice.Contains("Skipped 1 Biome candidate(s)", StringComparison.Ordinal))).IsTrue();
            await Assert.That(NativeText.ReadAllTextLf(Path.Combine(root, "web.ts"))).IsEqualTo("let   value = 1;\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }
}
