using System.Reflection;
using System.Text.Json;
using DotNetAiCodeHygiene.Cli;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;
using TUnit.Core;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// In-process command handling with controlled external boundaries and hermetic temporary repositories. Parser, help,
/// version and error contracts run the real System.CommandLine composition; lightweight workflows run the real engine on
/// controlled Git and SDK outcomes. Any unscripted Git command or SDK evaluation fails the test, so none can start a process.
/// </summary>
[Category("Unit")]
public sealed class CliCommandUnitTests
{
    [Test]
    public async Task RootHelpListsAllReservedCommands()
    {
        string repo = NewRepository();
        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "--help");

            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.StandardOutput).Contains("format");
            await Assert.That(result.StandardOutput).Contains("normalize");
            await Assert.That(result.StandardOutput).Contains("check");
            await Assert.That(result.StandardOutput).Contains("explain");
            await Assert.That(result.StandardOutput).Contains("ignore");
            await Assert.That(result.StandardOutput).Contains("unignore");
            await Assert.That(result.StandardOutput).Contains("ignores");
            await Assert.That(result.StandardOutput).Contains("rules");
            await Assert.That(result.StandardOutput).Contains("review");
            await Assert.That(result.StandardOutput).Contains("help");
            await Assert.That(result.StandardError).IsEmpty();
        }
        finally { Delete(repo); }
    }

    [Test]
    [Arguments("format")]
    [Arguments("normalize")]
    [Arguments("check")]
    [Arguments("explain")]
    [Arguments("ignore")]
    [Arguments("unignore")]
    [Arguments("ignores")]
    [Arguments("rules")]
    [Arguments("review")]
    [Arguments("help")]
    public async Task ReservedCommandHelpSucceeds(string command)
    {
        string repo = NewRepository();
        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), command, "--help");

            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.StandardOutput).Contains(command);
            if (command is "format" or "normalize")
            {
                await Assert.That(result.StandardOutput).DoesNotContain("future");
                await Assert.That(result.StandardOutput).DoesNotContain("not implemented");
            }
            if (command == "help")
            {
                await Assert.That(result.StandardOutput).Contains("--agent");
            }

            await Assert.That(result.StandardError).IsEmpty();
        }
        finally { Delete(repo); }
    }

    [Test]
    public async Task VersionUsesProductVersionOnStandardOutput()
    {
        string repo = NewRepository();
        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "--version");

            string expected = typeof(HygieneCommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
            await Assert.That(expected).Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$");
            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.StandardOutput.Trim()).IsEqualTo(expected);
            await Assert.That(result.StandardError).IsEmpty();
        }
        finally { Delete(repo); }
    }

    [Test]
    public async Task BuildInfoIsJsonOnlyAndReportsOrdinaryBuildWithoutInventedIdentity()
    {
        string repo = NewRepository();
        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "--build-info");

            string scalar = typeof(HygieneCommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.StandardError).IsEmpty();
            using JsonDocument document = JsonDocument.Parse(result.StandardOutput);
            await Assert.That(document.RootElement.GetProperty("tool").GetString()).IsEqualTo("hygiene");
            await Assert.That(document.RootElement.GetProperty("version").GetString()).IsEqualTo(scalar);
            await Assert.That(document.RootElement.GetProperty("deploymentId").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(document.RootElement.GetProperty("sourceRevision").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(document.RootElement.GetProperty("sourceState").GetString()).IsEqualTo("unknown");
        }
        finally { Delete(repo); }
    }

    [Test]
    public async Task UnknownCommandUsesInvalidInvocationContract()
    {
        string repo = NewRepository();
        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "not-a-command");

            await Assert.That(result.ExitCode).IsEqualTo(2);
            await Assert.That(result.StandardError).Contains("not-a-command");
            await Assert.That(result.StandardOutput).IsEmpty();
        }
        finally { Delete(repo); }
    }

    [Test]
    public async Task MalformedOptionUsesInvalidInvocationContract()
    {
        string repo = NewRepository();
        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "--not-a-real-option");

            await Assert.That(result.ExitCode).IsEqualTo(2);
            await Assert.That(result.StandardError).Contains("--not-a-real-option");
            await Assert.That(result.StandardOutput).IsEmpty();
        }
        finally { Delete(repo); }
    }

    [Test]
    public async Task RulesJsonDeclaresFindingAndBatchOutputKinds()
    {
        string repo = NewRepository();
        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "rules", "--output", "json");

            await Assert.That(result.ExitCode).IsEqualTo(0);
            using JsonDocument json = JsonDocument.Parse(result.StandardOutput);
            JsonElement rules = json.RootElement.GetProperty("rules");
            await Assert.That(rules.GetArrayLength()).IsEqualTo(32);
            await Assert.That(rules.EnumerateArray().Select(x => x.GetProperty("id").GetString()!).TakeLast(17).ToArray())
                .IsEquivalentTo(new[] { "architecture.abstraction.necessity", "architecture.indirection.value", "architecture.responsibility.cohesion", "architecture.boundary.ownership", "architecture.authority.uniqueness", "architecture.lifecycle.binding", "architecture.mechanism.explicitness", "behavior.error.contract", "behavior.validation.boundary", "behavior.state.consistency", "behavior.resource.ownership", "tests.assertion.effectiveness", "tests.change-contract.coverage", "tests.isolation.coupling", "docs.summary.quality.review", "docs.summary.language.german.review", "comments.intent.review" });
            await Assert.That(rules.EnumerateArray().Select(x => x.GetProperty("id").GetString()!).Count(id => id.StartsWith("modernization.", StringComparison.Ordinal))).IsEqualTo(10);
            await Assert.That(rules.EnumerateArray().Any(x => x.GetProperty("id").GetString() is "format.csharp.roslyn" or "style.braces.required" or "readability.long-line.review" or "readability.control-flow.visual-block")).IsFalse();
            JsonElement rule = json.RootElement.GetProperty("rules").EnumerateArray().Single(x => x.GetProperty("id").GetString() == "docs.summary.quality.review");
            await Assert.That(rule.GetProperty("outputKind").GetString()).IsEqualTo("review-batch");
            await Assert.That(rule.GetProperty("classification").GetString()).IsEqualTo("review-batch");
        }
        finally { Delete(repo); }
    }

    [Test]
    public async Task EmptyReviewBatchIsPresentInJsonAndText()
    {
        string repo = NewRepository();
        try
        {
            // A bootstrapped profile and one undocumented type: the review population for the summary-quality rule is empty.
            _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Fixture.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Fixture.cs"), "public class NoSummary { }");

            CommandOutcome jsonResult = await InvokeAsync(repo, ControlledDependencies.Bootstrapped(), "check", "--output", "json");
            await Assert.That(jsonResult.ExitCode).IsEqualTo(0);
            using JsonDocument json = JsonDocument.Parse(jsonResult.StandardOutput);
            JsonElement batch = json.RootElement.GetProperty("reviewBatches")[0];
            await Assert.That(batch.GetProperty("populationCount").GetInt32()).IsEqualTo(0);
            await Assert.That(batch.GetProperty("sampleCount").GetInt32()).IsEqualTo(0);
            await Assert.That(batch.GetProperty("items").GetArrayLength()).IsEqualTo(0);

            CommandOutcome text = await InvokeAsync(repo, ControlledDependencies.Bootstrapped(), "check", "--output", "text");
            await Assert.That(text.StandardOutput).Contains("docs.summary.quality.review — sample 0/0 — reviewer: implementer");
        }
        finally { Delete(repo); }
    }

    [Test]
    public async Task UnexpectedHandlerExceptionUsesInternalFailureExitCode()
    {
        string repo = NewRepository();
        try
        {
            var invocation = new CliInvocation(TextWriter.Null, TextWriter.Null, repo, ControlledDependencies.UnbornCleanRepository());
            int exitCode = new HygieneCommandLine(invocation).Run(() => throw new InvalidOperationException("synthetic internal failure"));

            await Assert.That(exitCode).IsEqualTo(1);
        }
        finally { Delete(repo); }
    }

    /// <summary>Runs the real command composition in-process with captured writers, the given directory and dependencies.</summary>
    private static async Task<CommandOutcome> InvokeAsync(string workingDirectory, HygieneDependencies dependencies, params string[] arguments)
    {
        using var standardOutput = new StringWriter();
        using var standardError = new StringWriter();
        CliInvocation invocation = CliInvocation.Host() with
        {
            Out = standardOutput,
            Error = standardError,
            WorkingDirectory = workingDirectory,
            Dependencies = dependencies,
        };
        int exitCode = await HygieneCommandLine.InvokeAsync(arguments, invocation);
        return new CommandOutcome(exitCode, standardOutput.ToString(), standardError.ToString());
    }

    // Single reservation (MET-03): the root wrapper reserves the destination once; the skill subcommand adds no second reservation.
    [Test]
    public async Task SkillShowWithMetricsWritesOneRecordThroughTheRootWrapper()
    {
        string repo = NewRepository();
        string destination = Path.Combine(Path.GetTempPath(), "hygiene-metrics-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "skill", "show", "--metrics", destination);

            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(File.Exists(destination)).IsTrue();
            using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(destination));
            await Assert.That(document.RootElement.GetProperty("operation").GetString()).IsEqualTo("skill.show");
        }
        finally
        {
            if (File.Exists(destination)) { File.Delete(destination); }
            Delete(repo);
        }
    }

    // Destination protection (MET-03): from a nested directory, the actual repository root is protected, not only the invocation directory.
    [Test]
    public async Task MetricsDestinationInsideTheRepositoryIsRejectedFromANestedDirectory()
    {
        string repo = NewRepository();
        string destination = Path.Combine(repo, "tests", "metrics.json");
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            Directory.CreateDirectory(Path.Combine(repo, "tests"));

            CommandOutcome result = await InvokeAsync(Path.Combine(repo, "src"), ControlledDependencies.UnbornCleanRepository(), "rules", "--output", "json", "--metrics", destination);

            await Assert.That(result.ExitCode).IsEqualTo(2);
            await Assert.That(File.Exists(destination)).IsFalse();
        }
        finally { Delete(repo); }
    }

    [Test]
    public async Task ValidMetricsDestinationOutsideTheRepositoryIsWrittenFromANestedDirectory()
    {
        string repo = NewRepository();
        string destination = Path.Combine(Path.GetTempPath(), "hygiene-nested-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "src"));

            CommandOutcome result = await InvokeAsync(Path.Combine(repo, "src"), ControlledDependencies.UnbornCleanRepository(), "rules", "--output", "json", "--metrics", destination);

            await Assert.That(result.ExitCode).IsEqualTo(0);
            using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(destination));
            await Assert.That(document.RootElement.GetProperty("outcome").GetString()).IsEqualTo("complete");
        }
        finally
        {
            if (File.Exists(destination)) { File.Delete(destination); }
            Delete(repo);
        }
    }

    // Explicit audit output (MET-03): a destination inside the audit report directory is refused before the audit runs.
    [Test]
    public async Task MetricsDestinationInsideAnExplicitAuditReportDirectoryIsRejected()
    {
        string repo = NewRepository();
        string report = Path.Combine(repo, "audit-report");
        string destination = Path.Combine(report, "metrics.json");
        try
        {
            Directory.CreateDirectory(report);

            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "--yolo-all", "--deny-explicit-task", "--report-dir", report, "--metrics", destination);

            await Assert.That(result.ExitCode).IsEqualTo(2);
            await Assert.That(File.Exists(destination)).IsFalse();
        }
        finally { Delete(repo); }
    }

    // Truthful failure (MET-01): a command that exits nonzero is recorded as failed with that exit code, and its stdout is unchanged.
    [Test]
    public async Task FailedCommandIsRecordedAsFailedWithItsActualExitCode()
    {
        string repo = NewRepository();
        string destination = Path.Combine(Path.GetTempPath(), "hygiene-failed-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            CommandOutcome plain = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "audit", "next", "--run", Path.Combine(repo, "missing-run"));
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "audit", "next", "--run", Path.Combine(repo, "missing-run"), "--metrics", destination);

            await Assert.That(result.ExitCode).IsEqualTo(plain.ExitCode);
            await Assert.That(result.StandardOutput).IsEqualTo(plain.StandardOutput);
            using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(destination));
            await Assert.That(document.RootElement.GetProperty("outcome").GetString()).IsEqualTo("failed");
            await Assert.That(document.RootElement.GetProperty("exitCode").GetInt32()).IsEqualTo(result.ExitCode);
        }
        finally
        {
            if (File.Exists(destination)) { File.Delete(destination); }
            Delete(repo);
        }
    }

    private static string NewRepository() => ControlledDependencies.CreateRepository("cli-unit");

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }
    }

    private sealed record CommandOutcome(int ExitCode, string StandardOutput, string StandardError);
}
