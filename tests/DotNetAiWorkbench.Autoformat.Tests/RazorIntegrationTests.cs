using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.Autoformat.Core.Razor;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// The Razor lifecycle through the shared coordinator on real Git repositories: the real consumer SDK host for formatting, exact oracle bytes,
/// selection and policy routing, lazy discovery counts, the single bounded rediscovery, and controlled faults at every owner boundary. Fault
/// assertions name the owner-specific ledger wording, so an incidental failure cannot satisfy them.
/// </summary>
public sealed class RazorIntegrationTests
{
    /// <summary>A committed repository of the given files (path, content), with the C# project and optional Biome policy of the lifecycle fixture.</summary>
    private static string Fixture(bool adopt, params (string Path, string Content)[] files)
    {
        string root = LifecycleTestSupport.CreateRepository(adopt);
        foreach ((string path, string content) in files)
        {
            string full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }

        if (files.Length > 0) { LifecycleTestSupport.CommitAll(root, "razor fixture"); }
        return root;
    }

    [Test]
    public async Task RazorOnlyNormalizeWritesTheLiteralOracleBytesThroughTheRealSdkHost()
    {
        string root = Fixture(false, ("A.razor", RazorFormattingTests.OracleABefore), ("B.razor", RazorFormattingTests.OracleBBefore),
            ("C.razor", RazorFormattingTests.OracleCBefore), ("D.razor", RazorFormattingTests.OracleDBefore));
        var calls = new List<string[]>();
        var sdk = new List<string>();
        try
        {
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["A.razor", "B.razor", "C.razor", "D.razor"], noRestore: true,
                invocation.Root, LifecycleTestSupport.Seams(LifecycleTestSupport.FakeNative(root, calls)), LifecycleTestSupport.RecordingSdk(sdk));

            await Assert.That(File.ReadAllText(Path.Combine(root, "A.razor"))).IsEqualTo(RazorFormattingTests.OracleAAfter);
            await Assert.That(File.ReadAllText(Path.Combine(root, "B.razor"))).IsEqualTo(RazorFormattingTests.OracleBAfter);
            await Assert.That(File.ReadAllText(Path.Combine(root, "C.razor"))).IsEqualTo(RazorFormattingTests.OracleCAfter);
            await Assert.That(File.ReadAllText(Path.Combine(root, "D.razor"))).IsEqualTo(RazorFormattingTests.OracleDAfter);
            await Assert.That(string.Join("|", result.ExecutedPhases)).IsEqualTo("razor-layout");
            await Assert.That(sdk.Count).IsEqualTo(0);
            await Assert.That(calls.Count).IsEqualTo(0);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task CSharpAndBiomeOnlySelectionNeverDiscoversTheRazorSdk()
    {
        string root = Fixture(true, ("web/app.ts", "let value = 1;\n"));
        int discoveries = 0;
        var seams = new RazorSeams((scope, path) => { discoveries++; return RazorSdkDiscovery.Discover(scope, path); }, RazorCompilerHost.Create);
        var calls = new List<string[]>();
        try
        {
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "web/app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root,
                LifecycleTestSupport.Seams(LifecycleTestSupport.FakeNative(root, calls)), LifecycleTestSupport.RecordingSdk([]), seams);
            await Assert.That(result).IsNotNull();
            await Assert.That(discoveries).IsEqualTo(0);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task ComponentWithoutADiscoverableSdkFailsAfterExactlyTwoDiscoveriesAndWritesNothing()
    {
        string root = Fixture(false, ("Widget.razor", "<div><A/></div>\n"));
        string before = File.ReadAllText(Path.Combine(root, "Widget.razor"));
        int discoveries = 0;
        var seams = new RazorSeams((_, _) => { discoveries++; throw new EnvironmentException($"discovery attempt {discoveries} failed"); }, (_, _) => throw new RazorAdapterException("unused"));
        try
        {
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Widget.razor"], noRestore: true,
                ExecutionInvocation.Disabled.Root, null, LifecycleTestSupport.RecordingSdk([]), seams));
            await Assert.That(error).IsNotNull();
            await Assert.That(discoveries).IsEqualTo(2);
            await Assert.That(error!.Message).Contains("First attempt: discovery attempt 1 failed");
            await Assert.That(error.Message.Contains("No changes were made.", StringComparison.Ordinal)).IsTrue();
            await Assert.That(File.ReadAllText(Path.Combine(root, "Widget.razor"))).IsEqualTo(before);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task CshtmlSelectionDoesNoWorkAndNeverDiscovers()
    {
        string root = Fixture(false, ("Page.cshtml", "@page\n<div><A/></div>\n"));
        int discoveries = 0;
        var seams = new RazorSeams((scope, path) => { discoveries++; return RazorSdkDiscovery.Discover(scope, path); }, RazorCompilerHost.Create);
        try
        {
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["Page.cshtml"], noRestore: true, ExecutionInvocation.Disabled.Root,
                null, LifecycleTestSupport.RecordingSdk([]), seams);
            await Assert.That(result.ExecutedPhases.Count).IsEqualTo(0);
            await Assert.That(discoveries).IsEqualTo(0);
            await Assert.That(File.ReadAllText(Path.Combine(root, "Page.cshtml"))).IsEqualTo("@page\n<div><A/></div>\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task MixedSelectionRunsTheCSharpThenRazorThenBiomeOrderAndCountsEachSourceOnce()
    {
        // M0046 A1 (F03): the committed root excludes gen/, and the explicit browser bundle in the requested scope is a consumer-excluded file.
        string root = Fixture(true, ("biome.json", BiomePolicy.Render(["!gen"])), ("Widget.razor", RazorFormattingTests.OracleBBefore),
            ("web/app.ts", "let value = 1;\n"), ("gen/bundle.js", "var bundle = 1;\n"));
        var phases = new List<string>();
        var calls = new List<string[]>();
        try
        {
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "Widget.razor", "web/app.ts", "gen/bundle.js"], noRestore: true,
                invocation.Root, LifecycleTestSupport.Seams(LifecycleTestSupport.FakeNative(root, calls)), LifecycleTestSupport.RecordingSdk(phases));
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);
            string sequence = string.Join("|", result.ExecutedPhases);
            int razor = sequence.IndexOf("razor-layout", StringComparison.Ordinal);
            await Assert.That(razor).IsGreaterThan(-1);
            await Assert.That(razor).IsGreaterThan(sequence.LastIndexOf("csharp-canonicalization", StringComparison.Ordinal));
            await Assert.That(sequence.IndexOf("biome-check", StringComparison.Ordinal)).IsGreaterThan(razor);
            await Assert.That(File.ReadAllText(Path.Combine(root, "Widget.razor"))).IsEqualTo(RazorFormattingTests.OracleBAfter);
            await Assert.That(result.ChangedPaths.Count(path => path == "Widget.razor")).IsEqualTo(1);
            await Assert.That(result.TargetCount).IsEqualTo(3);
            // One selectedFiles workload total for the eligible union of the three sources, never one per language.
            await Assert.That(record.Workload.Counters.GetValueOrDefault("selectedFiles")).IsEqualTo(3);
            // The excluded bundle is never a native argument, never changed, and is reported once as an exclusion notice.
            await Assert.That(calls.SelectMany(call => call).Any(argument => argument.Contains("bundle", StringComparison.Ordinal))).IsFalse();
            await Assert.That(result.ChangedPaths.Contains("gen/bundle.js")).IsFalse();
            await Assert.That(File.ReadAllText(Path.Combine(root, "gen", "bundle.js"))).IsEqualTo("var bundle = 1;\n");
            await Assert.That(result.Notices.Count(notice => notice.Contains("excluded by the project's Biome configuration: gen/bundle.js", StringComparison.Ordinal))).IsEqualTo(1);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task ValidTrueDirectiveInAnUnselectedAncestorBlocksEvenWhenTheSelectionIsCSharpAndBiome()
    {
        string root = Fixture(true, ("src/_Imports.razor", "@preservewhitespace true\n"), ("src/Widget.razor", "<div><A/></div>\n"), ("web/app.ts", "let value = 1;\n"));
        var calls = new List<string[]>();
        var restores = new List<string>();
        var phases = new List<string>();
        try
        {
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "src/Widget.razor", "web/app.ts"],
                noRestore: false, ExecutionInvocation.Disabled.Root, LifecycleTestSupport.Seams(LifecycleTestSupport.FakeNative(root, calls)),
                LifecycleTestSupport.RecordingSdk(phases, restore: command => { restores.Add(command); return (0, string.Empty); })));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Razor whitespace-preservation policy violation");
            await Assert.That(restores.Count).IsEqualTo(0);
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(phases.Count).IsEqualTo(0);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task DirectiveTextInsideACommentOrCSharpStringNeverBlocksTheRun()
    {
        // A6: the policy reads parser-owned directive nodes only; directive text inside a Razor comment or a C# string is not a directive.
        const string source = "@* @preservewhitespace true *@\n@code {\n    private string S = \"@preservewhitespace true\";\n}\n<div><A/></div>\n";
        string root = Fixture(false, ("src/Widget.razor", source));
        try
        {
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["src/Widget.razor"], noRestore: true, ExecutionInvocation.Disabled.Root,
                null, LifecycleTestSupport.RecordingSdk([]));
            await Assert.That(result.ExecutedPhases.Contains("razor-layout")).IsTrue();
            await Assert.That(File.ReadAllText(Path.Combine(root, "src/Widget.razor"))).Contains("<div>\n    <A />\n</div>\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task OverriddenFalseDirectiveInAnUnselectedAncestorDoesNotBlock()
    {
        string root = Fixture(false, ("src/_Imports.razor", "@preservewhitespace false\n"), ("src/Widget.razor", "<div><A/></div>\n"));
        try
        {
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["src/Widget.razor"], noRestore: true, ExecutionInvocation.Disabled.Root,
                null, LifecycleTestSupport.RecordingSdk([]));
            await Assert.That(File.ReadAllText(Path.Combine(root, "src/Widget.razor"))).IsEqualTo("<div>\n    <A />\n</div>\n");
            await Assert.That(result.ExecutedPhases.Contains("razor-layout")).IsTrue();
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task RestoreWritingAPendingRazorSourceIsRejectedAsARestoreOwnerViolation()
    {
        string root = Fixture(false, ("Widget.razor", "<div><A/></div>\n"));
        var sdk = new List<string>();
        try
        {
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "Widget.razor"], noRestore: false,
                ExecutionInvocation.Disabled.Root, null, LifecycleTestSupport.RecordingSdk(sdk, restore: _ =>
                {
                    File.WriteAllText(Path.Combine(root, "Widget.razor"), "<div>changed by restore</div>\n");
                    return (0, string.Empty);
                })));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("dotnet restore changed Razor source file 'Widget.razor'");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task PendingRazorSourceChangedThroughAGitInvisiblePathIsRejectedByTheByteLedger()
    {
        string root = Fixture(false, ("Widget.razor", "<div><A/></div>\n"));
        try
        {
            // Hidden from Git before the run: the tracked-change and selected-set checks cannot see the write, so only the byte ledger can reject it.
            LifecycleTestSupport.Git(root, "update-index", "--assume-unchanged", "Widget.razor");
            var csharp = new CSharpSeams((_, phase, _, _, _, _) =>
            {
                if (phase == "sdk-combined") { File.WriteAllText(Path.Combine(root, "Widget.razor"), "<div>changed by csharp</div>\n"); }
                return (0, string.Empty);
            }, _ => (0, string.Empty));
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "Widget.razor"], noRestore: true,
                ExecutionInvocation.Disabled.Root, null, csharp));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("C# formatting changed pending Razor source file 'Widget.razor'");
            // The Razor owner never ran on the tampered bytes: they remain exactly as the C# write left them.
            await Assert.That(File.ReadAllText(Path.Combine(root, "Widget.razor"))).IsEqualTo("<div>changed by csharp</div>\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task CompletedRazorSourceChangedThroughAGitInvisiblePathIsCaughtByTheLedgerNotByGit()
    {
        string root = Fixture(true, ("Widget.razor", "<div><A/></div>\n"), ("web/app.ts", "let value = 1;\n"));
        try
        {
            LifecycleTestSupport.Git(root, "update-index", "--assume-unchanged", "Widget.razor");
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Widget.razor", "web/app.ts"], noRestore: true,
                ExecutionInvocation.Disabled.Root, LifecycleTestSupport.Seams((_, _) =>
                {
                    File.WriteAllText(Path.Combine(root, "Widget.razor"), "<div>changed by biome</div>\n");
                    return (0, "Checked 1 file in 1ms. Fixed 0 files.");
                }), LifecycleTestSupport.RecordingSdk([])));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Biome changed the Razor source 'Widget.razor' that Razor formatting had already processed");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task RazorAfterPublishMutationOfAHiddenPendingBiomeFileIsRejectedWithoutAnyBiomeInvocation()
    {
        string root = Fixture(true, ("Widget.razor", "<div><A/></div>\n"), ("web/app.ts", "let value = 1;\n"));
        var calls = new List<string[]>();
        var seams = new RazorSeams(RazorSdkDiscovery.Discover, RazorCompilerHost.Create, repository =>
        {
            File.WriteAllText(Path.Combine(repository, "web", "app.ts"), "tampered\n");
        });
        try
        {
            LifecycleTestSupport.Git(root, "update-index", "--assume-unchanged", "web/app.ts");
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Widget.razor", "web/app.ts"], noRestore: true,
                ExecutionInvocation.Disabled.Root, LifecycleTestSupport.Seams(LifecycleTestSupport.FakeNative(root, calls)), LifecycleTestSupport.RecordingSdk([]), seams));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("'web/app.ts'");
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(File.ReadAllText(Path.Combine(root, "web", "app.ts"))).IsEqualTo("tampered\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task HiddenReadOnlyImportContextChangedByCSharpIsRejectedByTheSameByteGuard()
    {
        string root = Fixture(false, ("_Imports.razor", "@using System\n"), ("Widget.razor", "<div><A/></div>\n"));
        try
        {
            LifecycleTestSupport.Git(root, "update-index", "--assume-unchanged", "_Imports.razor");
            var csharp = new CSharpSeams((_, phase, _, _, _, _) =>
            {
                if (phase == "sdk-combined") { File.WriteAllText(Path.Combine(root, "_Imports.razor"), "@using Tampered\n"); }
                return (0, string.Empty);
            }, _ => (0, string.Empty));
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "Widget.razor"], noRestore: true,
                ExecutionInvocation.Disabled.Root, null, csharp));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("C# formatting changed context import '_Imports.razor'");
            await Assert.That(File.ReadAllText(Path.Combine(root, "_Imports.razor"))).IsEqualTo("@using Tampered\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task BiomeWritingACompletedRazorSourceIsRejected()
    {
        string root = Fixture(true, ("Widget.razor", "<div><A/></div>\n"), ("web/app.ts", "let value = 1;\n"));
        try
        {
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Widget.razor", "web/app.ts"], noRestore: true,
                ExecutionInvocation.Disabled.Root, LifecycleTestSupport.Seams((_, _) =>
                {
                    File.WriteAllText(Path.Combine(root, "Widget.razor"), "<div>changed by biome</div>\n");
                    return (0, "Checked 1 file in 1ms. Fixed 0 files.");
                }), LifecycleTestSupport.RecordingSdk([])));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Biome changed the Razor source 'Widget.razor' that Razor formatting had already processed");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task RazorAfterPublishWritingACompletedCSharpSourceIsRejectedAtTheBoundary()
    {
        string root = Fixture(true, ("Widget.razor", "<div><A/></div>\n"));
        var seams = new RazorSeams(RazorSdkDiscovery.Discover, RazorCompilerHost.Create, _ => File.WriteAllText(Path.Combine(root, "Second.cs"), "class Second { }\n"));
        try
        {
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "Second.cs", "Widget.razor"],
                noRestore: true, ExecutionInvocation.Disabled.Root, null, LifecycleTestSupport.RecordingSdk([]), seams));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("changed the C# source 'Second.cs' that C# formatting had already processed");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task SelectedRazorSourceChangedAfterPreparationIsRejectedBeforeAnyFormatting()
    {
        string root = Fixture(false, ("Widget.razor", "<div><A/></div>\n"));
        var phases = new List<string>();
        var seams = new RazorSeams(RazorSdkDiscovery.Discover, RazorCompilerHost.Create,
            AfterPreparation: repository =>
            {
                // A committed change after preparation: the worktree stays clean, so only the ledger's byte proof can reject the stale plan.
                File.WriteAllText(Path.Combine(repository, "Widget.razor"), "<div><B/></div>\n");
                LifecycleTestSupport.CommitAll(repository, "concurrent change");
            });
        try
        {
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Widget.razor"], noRestore: true,
                ExecutionInvocation.Disabled.Root, null, LifecycleTestSupport.RecordingSdk(phases), seams));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Autoformat preflight changed Razor source file 'Widget.razor'; no formatting was applied");
            await Assert.That(File.ReadAllText(Path.Combine(root, "Widget.razor"))).IsEqualTo("<div><B/></div>\n");
            await Assert.That(phases.Count).IsEqualTo(0);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task SelectedRazorSourceChangedAfterPreparationStopsBeforeRestoreWhenRestoreIsEnabled()
    {
        string root = Fixture(false, ("Widget.razor", "<div><A/></div>\n"));
        var phases = new List<string>();
        var restores = new List<string>();
        var seams = new RazorSeams(RazorSdkDiscovery.Discover, RazorCompilerHost.Create,
            AfterPreparation: repository =>
            {
                // A committed change after preparation: the worktree stays clean, so only the ledger's byte proof can reject the stale plan.
                File.WriteAllText(Path.Combine(repository, "Widget.razor"), "<div><B/></div>\n");
                LifecycleTestSupport.CommitAll(repository, "concurrent change");
            });
        try
        {
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "Widget.razor"], noRestore: false,
                ExecutionInvocation.Disabled.Root, null, LifecycleTestSupport.RecordingSdk(phases, restore: command => { restores.Add(command); return (0, string.Empty); }), seams));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Autoformat preflight changed Razor source file 'Widget.razor'");
            await Assert.That(restores.Count).IsEqualTo(0);
            await Assert.That(phases.Count).IsEqualTo(0);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task GuardedUnselectedImportChangedAfterPreparationIsRejectedBeforeAnyFormatting()
    {
        string root = Fixture(false, ("src/_Imports.razor", "@preservewhitespace false\n"), ("src/Widget.razor", "<div><A/></div>\n"));
        var seams = new RazorSeams(RazorSdkDiscovery.Discover, RazorCompilerHost.Create,
            AfterPreparation: repository =>
            {
                File.WriteAllText(Path.Combine(repository, "src", "_Imports.razor"), "@using System.Text\n");
                LifecycleTestSupport.CommitAll(repository, "concurrent import change");
            });
        try
        {
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["src/Widget.razor"], noRestore: true,
                ExecutionInvocation.Disabled.Root, null, LifecycleTestSupport.RecordingSdk([]), seams));
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Autoformat preflight changed context import 'src/_Imports.razor'");
            await Assert.That(File.ReadAllText(Path.Combine(root, "src", "Widget.razor"))).IsEqualTo("<div><A/></div>\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task ProjectFreeRazorOnlyRepositoryFormatsWithoutAnySdkProject()
    {
        string root = LifecycleTestSupport.CreateRoot();
        LifecycleTestSupport.Git(root, "init", "-q");
        LifecycleTestSupport.Git(root, "config", "core.autocrlf", "false");
        LifecycleTestSupport.Git(root, "config", "user.email", "fixture@example.invalid");
        LifecycleTestSupport.Git(root, "config", "user.name", "fixture");
        File.WriteAllText(Path.Combine(root, "Widget.razor"), "<div><A/></div>\n");
        LifecycleTestSupport.CommitAll(root, "project-free razor");
        var sdk = new List<string>();
        try
        {
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["Widget.razor"], noRestore: true, ExecutionInvocation.Disabled.Root,
                null, LifecycleTestSupport.RecordingSdk(sdk));
            await Assert.That(File.ReadAllText(Path.Combine(root, "Widget.razor"))).IsEqualTo("<div>\n    <A />\n</div>\n");
            await Assert.That(string.Join("|", result.ExecutedPhases)).IsEqualTo("razor-layout");
            await Assert.That(sdk.Count).IsEqualTo(0);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task UntrackedExplicitRazorFileIsNotedAndNeverFormatted()
    {
        string root = Fixture(false);
        File.WriteAllText(Path.Combine(root, "Loose.razor"), "<div><A/></div>\n");
        try
        {
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["Loose.razor"], noRestore: true, ExecutionInvocation.Disabled.Root,
                null, LifecycleTestSupport.RecordingSdk([]));
            await Assert.That(File.ReadAllText(Path.Combine(root, "Loose.razor"))).IsEqualTo("<div><A/></div>\n");
            await Assert.That(result.Notices.Count).IsGreaterThan(0);
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task ImplicitRunPrunesNodeModulesRazorFilesAndFormatsTheRest()
    {
        string root = Fixture(false, ("Widget.razor", "<div><A/></div>\n"), ("node_modules/pkg/Dependency.razor", "<div><A/></div>\n"));
        try
        {
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, ExecutionInvocation.Disabled.Root,
                null, LifecycleTestSupport.RecordingSdk([]));
            await Assert.That(File.ReadAllText(Path.Combine(root, "Widget.razor"))).IsEqualTo("<div>\n    <A />\n</div>\n");
            await Assert.That(File.ReadAllText(Path.Combine(root, "node_modules/pkg/Dependency.razor"))).IsEqualTo("<div><A/></div>\n");
            await Assert.That(result.ExecutedPhases.Contains("razor-layout")).IsTrue();
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task CSharpWritingRazorImportContextIsRejectedAsContextChange()
    {
        string root = Fixture(false, ("src/_Imports.razor", "@using System\n"), ("src/Widget.razor", "<div><A/></div>\n"));
        try
        {
            var csharp = new CSharpSeams((_, _, _, _, _, _) =>
            {
                File.WriteAllText(Path.Combine(root, "src/_Imports.razor"), "@using System.Text\n");
                return (0, string.Empty);
            }, _ => (0, string.Empty));
            ProductException? error = LifecycleTestSupport.Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "src/Widget.razor"], noRestore: true,
                ExecutionInvocation.Disabled.Root, null, csharp));
            await Assert.That(error).IsNotNull();
            // The C# pipeline's own selected-set check reports the context file before the ledger's context-import wording is reached.
            await Assert.That(error!.Message).Contains("C# formatting changed tracked files outside the selected set ('src/_Imports.razor')");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }
}
