using System.Diagnostics;
using System.Text.Json;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

public class AutoformatContractTests
{
    [Test]
    public async Task ApprovedDiagnosticSetRemainsFixed()
        => await Assert.That(AutoformatPolicy.ApprovedDiagnostics).IsEquivalentTo(new[] { "IDE0011", "IDE0036", "IDE0040", "IDE0090", "IDE0034", "IDE0037" });

    // M0040 (AC-01/AC-03, F01): one portfolio derives the normalize plan; phases, SDK allowlist and reported rules all come from it.
    [Test]
    public async Task NormalizePlanIsDerivedFromThePortfolioInExecutionOrder()
    {
        ExecutionPlan plan = ExecutionPlan.For("normalize");
        await Assert.That(string.Join(",", plan.PhaseNames)).IsEqualTo("csharp-canonicalization,sdk-combined,final-csharp-layout");
        await Assert.That(string.Join(",", plan.SdkDiagnostics)).IsEqualTo("IDE0011,IDE0036,IDE0040,IDE0090,IDE0034,IDE0037");
        await Assert.That(plan.RequiresEvaluatedProjects).IsTrue();
        await Assert.That(string.Join(",", plan.ReportedRuleIds)).IsEqualTo(
            string.Join(",", AutoformatPortfolio.Rules.Where(rule => rule.Modes.HasFlag(ModeSet.Normalize)).Select(rule => rule.ReportedId)));
        await Assert.That(string.Join(",", plan.Phases[0].RuleIds)).IsEqualTo(string.Join(",", Enumerable.Range(0, 9).Select(i => AutoformatPortfolio.Rules[i].ReportedId)));
        await Assert.That(plan.Phases[1].RuleIds).Contains("format.csharp.sdk.whitespace");
        await Assert.That(plan.Phases[1].RuleIds).Contains("sdk.IDE0011");
        await Assert.That(string.Join(",", plan.Phases[2].RuleIds)).IsEqualTo("readability.visual-block,readability.parameters,readability.long-line,readability.comments");
        await Assert.That(ExecutionPlan.For("normalize").PhaseNames).IsEquivalentTo(plan.PhaseNames);
    }

    // M0040 (F01): format's plan is the SDK whitespace-only phase with no style allowlist, from the same portfolio.
    [Test]
    public async Task FormatPlanIsWhitespaceOnlyAndDerivedFromTheSamePortfolio()
    {
        ExecutionPlan plan = ExecutionPlan.For("format");
        await Assert.That(string.Join(",", plan.PhaseNames)).IsEqualTo("sdk-whitespace");
        await Assert.That(plan.SdkDiagnostics.Count).IsEqualTo(0);
        await Assert.That(string.Join(",", plan.ReportedRuleIds)).IsEqualTo("format.csharp.sdk.whitespace");
        await Assert.That(plan.RequiresEvaluatedProjects).IsTrue();
        await Assert.That(ExecutionPlan.For("format").PhaseNames).IsEquivalentTo(plan.PhaseNames);
    }

    // M0040 (AC-01): IDE0004 and IDE0005 are retired from the approved set and from every derived plan and report.
    [Test]
    public async Task RetiredDiagnosticsAreNotSelectedInAnyPlan()
    {
        await Assert.That(AutoformatPolicy.ApprovedDiagnostics).DoesNotContain("IDE0004");
        await Assert.That(AutoformatPolicy.ApprovedDiagnostics).DoesNotContain("IDE0005");
        foreach (string command in new[] { "normalize", "format" })
        {
            ExecutionPlan plan = ExecutionPlan.For(command);
            await Assert.That(plan.ReportedRuleIds).DoesNotContain("sdk.IDE0004");
            await Assert.That(plan.ReportedRuleIds).DoesNotContain("sdk.IDE0005");
            await Assert.That(plan.SdkDiagnostics).DoesNotContain("IDE0004");
            await Assert.That(plan.SdkDiagnostics).DoesNotContain("IDE0005");
        }
    }

    [Test]
    public async Task InvalidModeIsRejectedBeforeWorkspaceCreation()
    {
        string root = CreateRepo();
        try { await Assert.That(() => AutoformatCoordinator.RunCSharp(root, "analyzers", [], false, ExecutionInvocation.Disabled.Root, true, null)).Throws<ArgumentException>(); }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public async Task RemovedFormatterSwitchesAreRejectedBeforeMutation()
    {
        string root = CreateRepo();
        try
        {
            string source = Path.Combine(root, "Sample.cs");
            const string original = "public class Sample{ }\n";
            await NativeText.WriteAllTextAsync(source, original);
            foreach (string[] args in new[] { new[] { "--check" }, new[] { "--changed" }, new[] { "format", "Sample.cs", "--check" }, new[] { "normalize", "--changed" } })
            {
                (int exitCode, _) = await RunAutoformatCliAsync(root, args);
                await Assert.That(exitCode).IsNotEqualTo(0);
                await Assert.That(await NativeText.ReadAllTextLfAsync(source)).IsEqualTo(original);
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public async Task RewriteUsesDirectBatchedSdkPhasesAndForwardsRestoreChoice()
    {
        string root = CreateRepo();
        string project = Path.Combine(root, "Fixture.csproj"), source = Path.Combine(root, "Sample.cs");
        await NativeText.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        await NativeText.WriteAllTextAsync(source, "class Sample { }\n");
        await RestoreProjectAsync(root, project);
        try
        {
            var calls = new List<(string Phase, bool NoRestore, string Diagnostics)>();
            var seams = new CSharpSeams((_, phase, files, diagnostics, noRestore) =>
            {
                calls.Add((phase, noRestore, string.Join(",", diagnostics)));
                if (phase == "sdk-combined") { NativeText.WriteAllText(files[0], "class Sample { int Value; }\n"); }
                return (0, string.Empty);
            }, null);
            RewriteResult result = AutoformatCoordinator.RunCSharp(root, "normalize", [source], true, ExecutionInvocation.Disabled.Root, false, seams);
            // Orchestration follows the derived plan: one combined SDK invocation per necessary workspace, carrying the plan's allowlist.
            ExecutionPlan plan = ExecutionPlan.For("normalize");
            await Assert.That(calls).IsEquivalentTo(new[] { ("sdk-combined", true, string.Join(",", plan.SdkDiagnostics)) });
            await Assert.That(string.Join(",", result.CSharpOutcome.RuleIds)).IsEqualTo(string.Join(",", plan.ReportedRuleIds));
            await Assert.That(result.ChangedPaths).IsEquivalentTo(new[] { "Sample.cs" });
            await Assert.That(await NativeText.ReadAllTextLfAsync(source)).Contains("Value");
        }
        finally { Directory.Delete(root, true); }
    }

    // M0040 (F01): format's orchestration runs exactly the whitespace-only plan phase with no style allowlist.
    [Test]
    public async Task FormatOrchestrationFollowsTheWhitespaceOnlyPlan()
    {
        string root = CreateRepo();
        string project = Path.Combine(root, "Fixture.csproj"), source = Path.Combine(root, "Sample.cs");
        try
        {
            await NativeText.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            await NativeText.WriteAllTextAsync(source, "class Sample { }\n");
            await RestoreProjectAsync(root, project);
            var calls = new List<(string Phase, string Diagnostics)>();
            var seams = new CSharpSeams((_, phase, _, diagnostics, _) =>
            {
                calls.Add((phase, string.Join(",", diagnostics)));
                return (0, string.Empty);
            }, null);
            RewriteResult result = AutoformatCoordinator.RunCSharp(root, "format", [source], true, ExecutionInvocation.Disabled.Root, false, seams);
            await Assert.That(calls).IsEquivalentTo(new[] { ("sdk-whitespace", "") });
            await Assert.That(string.Join(",", result.CSharpOutcome.RuleIds)).IsEqualTo("format.csharp.sdk.whitespace");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public async Task CombinedSdkPhaseReceivesModernizedSourceWithoutReadabilityLayout()
    {
        string root = CreateRepo();
        string project = Path.Combine(root, "Fixture.csproj"), source = Path.Combine(root, "Sample.cs");
        await NativeText.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        await NativeText.WriteAllTextAsync(source, "class Sample { static void Run(string[] args) { var count = 0; if (count > 1) { count--; } } }\n");
        _ = AutoformatPolicy.Initialize(root);
        await RestoreProjectAsync(root, project);
        try
        {
            string? styleInput = null;
            var seams = new CSharpSeams((_, phase, files, _, _) =>
            {
                if (phase == "sdk-combined") { styleInput = NativeText.ReadAllTextLf(files[0]); }
                return (0, string.Empty);
            }, null);
            RewriteResult result = AutoformatCoordinator.RunCSharp(root, "normalize", [source], true, ExecutionInvocation.Disabled.Root, false, seams);
            await Assert.That(styleInput).IsNotNull();
            // Phase 1 (modernizations only): the SDK style phase must see the compact source, not a preliminary layout.
            await Assert.That(styleInput!).Contains("class Sample { static void Run(string[] args) {");
            // Phase 4 (single readability layout): the custom layout's own blank-line ownership is applied once after
            // SDK whitespace. Brace expansion is SDK-owned and this stubbed run has no SDK, so the braces stay compact.
            await Assert.That(await NativeText.ReadAllTextLfAsync(source)).Contains("int count = 0;\n\nif (count > 1)");
            await Assert.That(result.CSharpOutcome.ChangedCount).IsEqualTo(1);
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public async Task FailedSdkPhaseReportsPartialEditsWithoutRollingThemBack()
    {
        string root = CreateRepo();
        string project = Path.Combine(root, "Fixture.csproj"), source = Path.Combine(root, "Sample.cs");
        await NativeText.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        await NativeText.WriteAllTextAsync(source, "public class Sample { }\n");
        await RestoreProjectAsync(root, project);
        try
        {
            var seams = new CSharpSeams((_, phase, files, _, _) =>
            {
                if (phase == "sdk-combined") { NativeText.WriteAllText(files[0], "public class Sample { public int Value = 1; }\n"); return (17, "forced SDK failure"); }
                return (0, string.Empty);
            }, null);
            ProductException? observed = null;
            try { _ = AutoformatCoordinator.RunCSharp(root, "normalize", [], false, ExecutionInvocation.Disabled.Root, false, seams); } catch (ProductException error) { observed = error; }
            await Assert.That(observed).IsNotNull();
            await Assert.That(observed!.Message).Contains("formatting is incomplete");
            await Assert.That(await NativeText.ReadAllTextLfAsync(source)).Contains("Value = 1");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public async Task HeadOrIndexChangesDuringMutationAreReportedIncomplete()
    {
        foreach (string mutation in new[] { "head", "index" })
        {
            string root = Path.Combine(Path.GetTempPath(), "autoformat-git-contract-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string project = Path.Combine(root, "Fixture.csproj"), source = Path.Combine(root, "Sample.cs");
            await NativeText.WriteAllTextAsync(Path.Combine(root, ".gitignore"), "**/obj/\n**/bin/\n");
            await NativeText.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            await NativeText.WriteAllTextAsync(source, "class Sample { }\n");
            await GitAsync(root, "init", "-q", "-b", "main");
            await GitAsync(root, "config", "user.email", "test@example.invalid");
            await GitAsync(root, "config", "user.name", "Test");
            await GitAsync(root, "add", ".");
            await GitAsync(root, "commit", "-qm", "baseline");
            await RestoreProjectAsync(root, project);
            try
            {
                var seams = new CSharpSeams((_, _, _, _, _) =>
                {
                    if (mutation == "head") { RunGit(root, "commit", "--allow-empty", "-qm", "concurrent"); }
                    else { NativeText.WriteAllText(Path.Combine(root, "Other.cs"), "class Other {}\n"); RunGit(root, "add", "Other.cs"); }
                    return (0, string.Empty);
                }, null);
                ProductException? error = null;
                try { _ = AutoformatCoordinator.RunCSharp(root, "format", [], false, ExecutionInvocation.Disabled.Root, false, seams); } catch (ProductException observed) { error = observed; }
                await Assert.That(error).IsNotNull();
                await Assert.That(error!.Message).Contains("HEAD or index changed");
            }
            finally { DeleteTree(root); }
        }
    }

    private static string CreateRepo() { string root = Path.Combine(Path.GetTempPath(), "autoformat-contract-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path.Combine(root, ".git")); return root; }
    private static async Task RestoreProjectAsync(string root, string project)
    {
        using Process process = Process.Start(new ProcessStartInfo("dotnet", ["restore", project, "--ignore-failed-sources"]) { WorkingDirectory = root, UseShellExecute = false })!;
        await process.WaitForExitAsync(); await Assert.That(process.ExitCode).IsEqualTo(0);
    }
    private static async Task GitAsync(string root, params string[] args)
    {
        using Process process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) { throw new InvalidOperationException(await process.StandardError.ReadToEndAsync()); }
    }
    private static void RunGit(string root, params string[] args)
    {
        using Process process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = root, UseShellExecute = false })!;
        process.WaitForExit();
        if (process.ExitCode != 0) { throw new InvalidOperationException("Concurrent Git mutation failed."); }
    }
    private static void DeleteTree(string root)
    {
        if (!Directory.Exists(root)) { return; }
        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) { File.SetAttributes(path, FileAttributes.Normal); }
        Directory.Delete(root, true);
    }
    private static async Task<(int ExitCode, string Output)> RunAutoformatCliAsync(string root, string[] args)
    {
        (int exitCode, string stdout, string stderr) = await RunAutoformatCliDetailedAsync(root, args);
        return (exitCode, stdout + stderr);
    }

    /// <summary>
    /// Runs the built Autoformat CLI with an explicit working directory, returning stdout and stderr separately so a failure contract can
    /// assert each stream on its own. The parent test process working directory is never changed.
    /// </summary>
    internal static async Task<(int ExitCode, string Stdout, string Stderr)> RunAutoformatCliDetailedAsync(string workingDirectory, string[] args)
    {
        string cli = Path.Combine(AppContext.BaseDirectory, "DotNetAiWorkbench.Autoformat.Cli.dll");
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(cli);
        foreach (string argument in args) { start.ArgumentList.Add(argument); }
        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(), stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(); await Task.WhenAll(stdout, stderr);
        return (process.ExitCode, stdout.Result, stderr.Result);
    }
}
