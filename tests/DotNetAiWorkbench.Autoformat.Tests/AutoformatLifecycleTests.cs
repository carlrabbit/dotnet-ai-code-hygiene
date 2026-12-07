using System.Diagnostics;
using System.Text.Json;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;
using static DotNetAiWorkbench.Autoformat.Tests.LifecycleTestSupport;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// A2 lifecycle coverage through the one standalone coordinator: real SDK project membership, mixed C#/Biome ordering, boundary and restore
/// proofs, refusals before any write or C# evaluation, Windows path and junction rules, native diagnostics, derived rule identifiers and the
/// actual execution records. Native processes are replaced by controlled seams here; the native fixture tests cover the real binary.
/// </summary>
public sealed class AutoformatLifecycleTests
{
    [Test]
    public async Task MixedSelectionRunsCSharpFirstThenBiomeOnTheUnionInOneCheckpoint()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            string original = await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"));
            string seenByBiome = "";
            var calls = new List<string[]>();
            var sdk = new List<string>();
            var native = FakeNative(root, calls);
            (int, string) Runner(string exe, IReadOnlyList<string> args)
            {
                seenByBiome = File.ReadAllText(Path.Combine(root, "Modern.cs"));
                return native(exe, args);
            }

            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: true, invocation.Root, Seams(Runner), RecordingSdk(sdk));
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

            await Assert.That(string.Join("|", result.ExecutedPhases)).IsEqualTo("csharp-canonicalization|sdk-combined|final-csharp-layout|biome-check");
            await Assert.That(sdk).Contains("sdk-combined");
            // The Biome runner observed the C# output, which differs from the original bytes.
            await Assert.That(seenByBiome).IsNotEqualTo(original);
            await Assert.That(string.Join("|", result.SelectedPaths)).IsEqualTo("Modern.cs|app.ts");
            await Assert.That(string.Join("|", result.ChangedPaths)).IsEqualTo("Modern.cs|app.ts");
            await Assert.That(calls.Count).IsEqualTo(1);
            await Assert.That(record.Spans.Count(span => span.Name == "checkpoint")).IsEqualTo(1);
            await Assert.That(record.Workload.Counters.GetValueOrDefault("selectedFiles")).IsEqualTo(2);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ImplicitMixedRunRecordsTheUnionTotalOnceAndOneInventoryWalk()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts", "b.ts", "c.ts");
            var calls = new List<string[]>();
            var sdk = new List<string>();
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, invocation.Root, Seams(FakeNative(root, calls)), RecordingSdk(sdk));
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

            // Two C# sources and three Biome sources: one union total, never a second count per language.
            await Assert.That(result.TargetCount).IsEqualTo(5);
            await Assert.That(record.Workload.Counters.GetValueOrDefault("selectedFiles")).IsEqualTo(5);
            await Assert.That(record.Spans.Count(span => span.Name == "repositoryInventory")).IsEqualTo(1);
            await Assert.That(calls.Count).IsEqualTo(1);
            await Assert.That(result.ExecutedPhases.Last()).IsEqualTo("biome-check");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task BiomeOnlyFolderRecordsItsTotalAndNeverAcquiresCSharpProjects()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "web/a.ts", "web/b.ts", "web/c.ts");
            var calls = new List<string[]>();
            var sdk = new List<string>();
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["web"], noRestore: true, invocation.Root, Seams(FakeNative(root, calls)), RecordingSdk(sdk));
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

            await Assert.That(string.Join("|", result.ExecutedPhases)).IsEqualTo("biome-check");
            await Assert.That(record.Workload.Counters.GetValueOrDefault("selectedFiles")).IsEqualTo(3);
            await Assert.That(sdk.Count).IsEqualTo(0);
            foreach (string name in new[] { "workspace.create", "projectAcquisition", "repositoryInventory", "batchPlan", "restore", "policy.managedBlock" })
            {
                await Assert.That(record.Spans.Any(span => span.Name == name)).IsFalse();
            }
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task CSharpCandidateOutsideEveryProjectClaimsNoWorkWhenBiomeIsTheOnlyEligibleWork()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            // Orphan.cs is beneath the folder but no project compiles it, so it is discovered and then excluded from every owner.
            Directory.CreateDirectory(Path.Combine(root, "loose"));
            File.WriteAllText(Path.Combine(root, "loose", "Orphan.cs"), "class Orphan\n{\n    public int[] Values() { return new int[] { 9 }; }\n}\n");
            AddBiomeSources(root, "loose/a.ts");
            var calls = new List<string[]>();
            var sdk = new List<string>();
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["loose"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)), RecordingSdk(sdk));

            await Assert.That(string.Join("|", result.ExecutedPhases)).IsEqualTo("biome-check");
            await Assert.That(result.SelectedRuleIds.Any(rule => rule.StartsWith("modernization.", StringComparison.Ordinal))).IsFalse();
            await Assert.That(result.SelectedRuleIds.Any(rule => rule.StartsWith("biome.", StringComparison.Ordinal))).IsTrue();
            await Assert.That(sdk.Count).IsEqualTo(0);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "loose", "Orphan.cs"))).Contains("new int[] { 9 }");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task CSharpSdkMutationOfAPendingBiomeSourceFailsAtTheCSharpBoundaryBeforeNative()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            var calls = new List<string[]>();
            var sdk = new List<string>();
            var csharp = new CSharpSeams((_, _, _, _, _, _) => { File.WriteAllText(Path.Combine(root, "app.ts"), "tampered\n"); return (0, string.Empty); }, _ => (0, string.Empty));

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)), csharp));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("C# formatting changed tracked files outside the selected set");
            await Assert.That(error.Message).Contains("app.ts");
            await Assert.That(calls.Count).IsEqualTo(0);
            // Partial output stays inspectable: the tampered bytes are not reset.
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "app.ts"))).IsEqualTo("tampered\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task CSharpSdkMutationOfAnUnrelatedTrackedFileFailsAtTheCSharpBoundary()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            var calls = new List<string[]>();
            var csharp = new CSharpSeams((_, _, _, _, _, _) => { File.WriteAllText(Path.Combine(root, "notes.txt"), "changed\n"); return (0, string.Empty); }, _ => (0, string.Empty));

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)), csharp));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("notes.txt");
            await Assert.That(calls.Count).IsEqualTo(0);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task BiomeMutationOfAnAlreadyProcessedCSharpFileFailsAtTheBiomeBoundary()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            var sdk = new List<string>();
            (int, string) Rogue(string exe, IReadOnlyList<string> args)
            {
                File.WriteAllText(Path.Combine(root, "Modern.cs"), "class Rogue {}\n");
                return (0, "Checked 1 file in 1ms. Fixed 1 file.");
            }

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(Rogue), RecordingSdk(sdk)));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Biome changed the C# source 'Modern.cs'");
            // The C# output is retained and inspectable after the failure.
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"))).IsEqualTo("class Rogue {}\n");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task RestoreThatChangesASelectedBiomeFileIsRejectedBeforeAnyFormatter()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            var calls = new List<string[]>();
            var sdk = new List<string>();
            var csharp = RecordingSdk(sdk, _ => { File.WriteAllText(Path.Combine(root, "app.ts"), "restored\n"); return (0, string.Empty); });

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: false, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)), csharp));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("dotnet restore changed Biome source file 'app.ts'");
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(sdk.Count).IsEqualTo(0);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ResolverFailureInAMixedSelectionLeavesCSharpBytesRestoreAndSdkUntouched()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            string original = await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"));
            var restoreCalls = new List<string>();
            var sdk = new List<string>();
            var biome = new BiomeSeams(_ => throw new ProductException("native package missing"), (_, _) => (0, string.Empty));

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: false, ExecutionInvocation.Disabled.Root, biome,
                RecordingSdk(sdk, workspace => { restoreCalls.Add(workspace); return (0, string.Empty); })));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("native package missing");
            await Assert.That(restoreCalls.Count).IsEqualTo(0);
            await Assert.That(sdk.Count).IsEqualTo(0);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"))).IsEqualTo(original);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task AnUnadoptedExplicitBiomeTargetRefusesTheMixedSelectionBeforeAnyCSharpWork()
    {
        string root = CreateRepository(adopt: false);
        try
        {
            AddBiomeSources(root, "app.ts");
            string original = await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"));
            var sdk = new List<string>();
            var restoreCalls = new List<string>();
            var calls = new List<string[]>();

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: false, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)),
                RecordingSdk(sdk, workspace => { restoreCalls.Add(workspace); return (0, string.Empty); })));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("Biome is not adopted");
            await Assert.That(sdk.Count).IsEqualTo(0);
            await Assert.That(restoreCalls.Count).IsEqualTo(0);
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"))).IsEqualTo(original);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task CSharpOnlySelectionIgnoresAMissingBiomeInstall()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            var sdk = new List<string>();
            var missing = new BiomeSeams(_ => throw new ProductException("Biome is not installed."), (_, _) => (0, string.Empty));

            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["Modern.cs"], noRestore: true, ExecutionInvocation.Disabled.Root, missing, RecordingSdk(sdk));

            await Assert.That(string.Join("|", result.ExecutedPhases)).DoesNotContain("biome");
            await Assert.That(sdk).Contains("sdk-combined");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task DirtyCheckpointPreventsEveryMutation()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            File.WriteAllText(Path.Combine(root, "notes.txt"), "uncommitted\n");
            string original = await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"));
            var calls = new List<string[]>();
            var sdk = new List<string>();

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)), RecordingSdk(sdk)));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("clean Git worktree");
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(sdk.Count).IsEqualTo(0);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"))).IsEqualTo(original);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ExplicitFileThroughAJunctionIsRefusedAndAFolderCandidateThroughItIsExcludedWithANotice()
    {
        if (!OperatingSystem.IsWindows()) { Skip.Test("Junction creation is a Windows filesystem behavior."); }
        string root = CreateRepository(adopt: true);
        string outside = CreateRoot();
        string junction = Path.Combine(root, "web", "linked");
        try
        {
            // The tracked folder is replaced by a junction to an outside target holding identical bytes, so the worktree stays clean.
            AddBiomeSources(root, "web/linked/x.ts", "app.ts");
            const string original = "let value = 1;\n";
            Directory.CreateDirectory(Path.Combine(outside, "linked"));
            File.WriteAllText(Path.Combine(outside, "linked", "x.ts"), original);
            Directory.Delete(Path.Combine(root, "web", "linked"), true);
            Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", junction, Path.Combine(outside, "linked")]) { WorkingDirectory = root, UseShellExecute = false })!.WaitForExit();
            if (!Directory.Exists(junction)) { Skip.Test("Windows did not create a junction for this run."); }

            var calls = new List<string[]>();
            ProductException? explicitError = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["web/linked/x.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls))));
            await Assert.That(explicitError).IsNotNull();
            await Assert.That(explicitError!.Message).Contains("symbolic link or junction");
            await Assert.That(calls.Count).IsEqualTo(0);

            RewriteResult implicitResult = AutoformatCoordinator.Run(root, "normalize", [], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)));
            await Assert.That(string.Join("|", implicitResult.Notices)).Contains("Skipped Biome source below a symbolic link or junction: web/linked/x.ts");
            await Assert.That(implicitResult.SelectedPaths.Contains("web/linked/x.ts")).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(outside, "linked", "x.ts"))).IsEqualTo(original);
        }
        finally
        {
            if (Directory.Exists(junction)) { Directory.Delete(junction, false); }
            DeleteTree(root);
            DeleteTree(outside);
        }
    }

    [Test]
    public async Task WindowsMatchingUsesGitSpellingDirectorySegmentsAndRootRelativeLeadingDashPaths()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "Src/App/Main.ts", "Src/Application/Other.ts", "-dash.ts", "sub/deep/x.ts");
            var calls = new List<string[]>();
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["src/app", "SRC/APP/MAIN.TS", "-dash.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)));

            // Git spelling, one entry per file, ordinal order; "src/app" never matches "Src/Application".
            await Assert.That(string.Join("|", result.SelectedPaths)).IsEqualTo("-dash.ts|Src/App/Main.ts");
            string[] arguments = calls.SelectMany(call => call).ToArray();
            await Assert.That(arguments.Count(argument => argument == "./Src/App/Main.ts")).IsEqualTo(1);
            await Assert.That(arguments.Contains("./-dash.ts")).IsTrue();
            await Assert.That(arguments.Any(argument => argument.Contains("Application", StringComparison.Ordinal))).IsFalse();
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task CaseCollidingTrackedNamesRefuseTheSelectionBeforeAnyChange()
    {
        var inventory = new BiomeInventory(["Case.ts", "case.ts"], new HashSet<string>(["Case.ts", "case.ts"], StringComparer.Ordinal));
        ProductException? error = Capture(() => BiomePipeline.Select(inventory, implicitRun: true, [], [], []));
        await Assert.That(error).IsNotNull();
        await Assert.That(error!.Message).Contains("differ only by letter case");
    }

    [Test]
    public async Task NativeDiagnosticsSurfaceAsNoticesWhileACleanSummaryDoesNot()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            (int, string) Warned(string exe, IReadOnlyList<string> args) =>
                (0, "app.ts:1:1 lint/style/useConst ━━━━━━━━━━━━━━━━━━━━━━━━━\n  ! Use const instead of let.\nChecked 1 file in 5ms. Fixed 0 files.");
            RewriteResult warned = AutoformatCoordinator.Run(root, "normalize", ["app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(Warned));
            await Assert.That(string.Join("|", warned.Notices)).Contains("biome-check batch 1: ! Use const instead of let.");
            await Assert.That(string.Join("|", warned.Notices)).DoesNotContain("Checked 1 file");

            RewriteResult clean = AutoformatCoordinator.Run(root, "normalize", ["app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root,
                Seams((_, _) => (0, "Checked 1 file in 5ms. No fixes applied.")));
            await Assert.That(clean.Notices.Any(notice => notice.StartsWith("biome-check batch", StringComparison.Ordinal))).IsFalse();
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ReportedRuleIdentifiersEqualTheEnabledCanonicalRules()
    {
        // The expectation is derived here from the embedded canonical text, independently of the production derivation.
        using JsonDocument document = JsonDocument.Parse(BiomePolicy.CanonicalText);
        var expected = new List<string>();
        foreach (JsonProperty group in document.RootElement.GetProperty("linter").GetProperty("rules").EnumerateObject())
        {
            if (group.Value.ValueKind != JsonValueKind.Object) { continue; }
            foreach (JsonProperty rule in group.Value.EnumerateObject())
            {
                if (rule.Value.GetProperty("level").GetString() != "off") { expected.Add("biome." + group.Name + "." + rule.Name); }
            }
        }

        await Assert.That(string.Join("|", BiomePolicy.SelectedRuleIds)).IsEqualTo(string.Join("|", expected));
        await Assert.That(BiomePolicy.SelectedRuleIds.Count).IsEqualTo(16);
        await Assert.That(BiomePolicy.OrganizeImportsEnabled).IsTrue();
        await Assert.That(string.Join("|", AutoformatCoordinator.BiomeRules("normalize", ["a.ts"]))).Contains("biome.assist.organizeImports");
        await Assert.That(AutoformatCoordinator.BiomeRules("format", ["a.ts"]).Count).IsEqualTo(0);
        await Assert.That(AutoformatCoordinator.BiomeRules("normalize", ["readme.md"]).Count).IsEqualTo(0);
    }

    [Test]
    public async Task ZeroEligibleSelectionReportsNoWorkNoPhaseAndNoRule()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            var calls = new List<string[]>();
            var sdk = new List<string>();
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["notes.txt"], noRestore: true, invocation.Root, Seams(FakeNative(root, calls)), RecordingSdk(sdk));
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

            await Assert.That(result.TargetCount).IsEqualTo(0);
            await Assert.That(result.ExecutedPhases.Count).IsEqualTo(0);
            await Assert.That(result.SelectedRuleIds.Count).IsEqualTo(0);
            await Assert.That(string.Join("|", result.Notices)).Contains("Skipped unsupported explicit file: notes.txt");
            await Assert.That(record.Workload.Counters.ContainsKey("selectedFiles")).IsFalse();
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(sdk.Count).IsEqualTo(0);
        }
        finally { DeleteTree(root); }
    }

    // A3.2: one C# discovery policy for every mode. node_modules is never a project source, and an explicit node_modules scope is
    // rejected before its subtree is walked.
    [Test]
    public async Task InstalledDependencyTreesAreNeverDiscoveredOrWalked()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "node_modules", "pkg"));
            File.WriteAllText(Path.Combine(root, "node_modules", "pkg", "Dep.cs"), "class Dep {}\n");
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            using var session = new RepositorySession(root, invocation.Root);
            await Assert.That(session.ResolveTargets([]).Any(path => path.Contains("node_modules", StringComparison.Ordinal))).IsFalse();
            await Assert.That(session.ResolveTargets(["node_modules"]).Length).IsEqualTo(0);
            await Assert.That(session.ResolveTargets(["node_modules/pkg/Dep.cs"]).Length).IsEqualTo(0);
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);
            await Assert.That(record.Spans.Any(span => span.Name == "directoryDiscovery")).IsFalse();
        }
        finally { DeleteTree(root); }
    }

    // A3.2: overlapping and repeated folder selections resolve exactly like the covering folder, with one scoped walk. A sibling that shares
    // a name prefix (src/Backend and src/Backend2) is not an ancestor.
    [Test]
    public async Task OverlappingFolderSelectionsResolveOnceWithOneScopedWalk()
    {
        string root = CreateRepository(adopt: false);
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src", "Backend"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Backend2"));
            File.WriteAllText(Path.Combine(root, "src", "Program.cs"), "class Program {}\n");
            File.WriteAllText(Path.Combine(root, "src", "Backend", "A.cs"), "class A {}\n");
            File.WriteAllText(Path.Combine(root, "src", "Backend2", "B.cs"), "class B {}\n");

            ExecutionInvocation alone = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            using var single = new RepositorySession(root, alone.Root);
            string[] expected = single.ResolveTargets(["src"]);
            alone.Complete(ExecutionOutcome.Complete, 0);

            ExecutionInvocation overlapping = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            using var repeated = new RepositorySession(root, overlapping.Root);
            string[] actual = repeated.ResolveTargets(["src/", "src/Backend", "SRC/backend", "src"]);
            ExecutionRecord overlapRecord = overlapping.Complete(ExecutionOutcome.Complete, 0);

            await Assert.That(string.Join("|", actual)).IsEqualTo(string.Join("|", expected));
            await Assert.That(actual.Length).IsEqualTo(3);
            await Assert.That(overlapRecord.Spans.Count(span => span.Name == "directoryDiscovery")).IsEqualTo(1);
            await Assert.That(overlapRecord.Spans.Any(span => span.Name == "repositoryInventory")).IsFalse();

            using var sibling = new RepositorySession(root, ExecutionInvocation.Disabled.Root);
            string[] backendOnly = sibling.ResolveTargets(["src/Backend"]);
            await Assert.That(backendOnly.Length).IsEqualTo(1);
            await Assert.That(backendOnly.Any(path => path.EndsWith("B.cs", StringComparison.Ordinal))).IsFalse();
        }
        finally { DeleteTree(root); }
    }

    // A3.2: selecting the repository root uses the single lazy inventory exactly once and never starts a separate root directory walk.
    [Test]
    public async Task ExplicitRootSelectionUsesTheSingleInventoryAndNoRootWalk()
    {
        string root = CreateRepository(adopt: false);
        try
        {
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            using var session = new RepositorySession(root, invocation.Root);
            string[] explicitRoot = session.ResolveTargets(["."]);
            string[] implicitRoot = session.ResolveTargets([]);
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

            await Assert.That(string.Join("|", explicitRoot)).IsEqualTo(string.Join("|", implicitRoot));
            await Assert.That(explicitRoot.Length).IsEqualTo(2);
            await Assert.That(record.Spans.Count(span => span.Name == "repositoryInventory")).IsEqualTo(1);
            await Assert.That(record.Spans.Any(span => span.Name == "directoryDiscovery")).IsFalse();
        }
        finally { DeleteTree(root); }
    }
    // A3.3: on Windows an explicitly named C# source may differ in case from Git's tracked spelling. It is the same file, so a successful
    // normalization is not refused as an unexpected change.
    [Test]
    public async Task ExplicitMixedCaseCSharpSelectionOfATrackedSourceIsNotAFalseUnexpectedChange()
    {
        if (!OperatingSystem.IsWindows()) { Skip.Test("Case-insensitive path semantics are the Windows behavior under test."); }
        string root = CreateRepository(adopt: false);
        try
        {
            File.WriteAllText(Path.Combine(root, "Modern.cs"), "class Modern { static void Run(string[] args) { var count = 0; if (count > 1) { count--; } } }\n");
            CommitAll(root, "sample");
            var sdk = new List<string>();

            RewriteResult result = AutoformatCoordinator.Run(root, "normalize", ["modern.cs"], noRestore: true, ExecutionInvocation.Disabled.Root, null, RecordingSdk(sdk));

            await Assert.That(result.TargetCount).IsEqualTo(1);
            await Assert.That(result.ChangedPaths.Any(path => path.Equals("modern.cs", StringComparison.OrdinalIgnoreCase))).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Modern.cs"))).Contains("int count = 0;");
        }
        finally { DeleteTree(root); }
    }

    // A3.3: a pending Biome source changed through a path Git does not report (assume-unchanged hides it from the tracked inventory) is refused
    // by the byte-level pending-source guard before any native process runs. The partial C# output stays inspectable.
    [Test]
    public async Task PendingBiomeBytesChangedThroughAGitInvisiblePathAreRefusedBeforeNative()
    {
        string root = CreateRepository(adopt: true);
        try
        {
            AddBiomeSources(root, "app.ts");
            Git(root, "update-index", "--assume-unchanged", "app.ts");
            var calls = new List<string[]>();
            var seams = new CSharpSeams((_, phase, _, _, _, _) =>
            {
                if (phase == "sdk-combined") { File.WriteAllText(Path.Combine(root, "app.ts"), "tampered\n"); }
                return (0, string.Empty);
            }, null);

            ProductException? error = Capture(() => AutoformatCoordinator.Run(root, "normalize", ["Modern.cs", "app.ts"], noRestore: true, ExecutionInvocation.Disabled.Root, Seams(FakeNative(root, calls)), seams));

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("C# formatting changed pending Biome source file 'app.ts'");
            await Assert.That(calls.Count).IsEqualTo(0);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "app.ts"))).IsEqualTo("tampered\n");
        }
        finally { DeleteTree(root); }
    }
}
