using System.Reflection;
using System.Text.Json;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;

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
        finally
        {
            Delete(repo);
        }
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
            CommandOutcome result = await InvokeAsync(
                repo,
                ControlledDependencies.UnbornCleanRepository(),
                command,
                "--help"
            );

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
        finally
        {
            Delete(repo);
        }
    }

    [Test]
    public async Task VersionUsesProductVersionOnStandardOutput()
    {
        string repo = NewRepository();

        try
        {
            CommandOutcome result = await InvokeAsync(repo, ControlledDependencies.UnbornCleanRepository(), "--version");

            string expected = typeof(ReleaseVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split(
                '+'
            )[0];

            await Assert.That(ReleaseVersion.TryParse(expected, out _)).IsTrue();
            await Assert.That(result.ExitCode).IsEqualTo(0);
            await Assert.That(result.StandardOutput.Trim()).IsEqualTo(expected);
            await Assert.That(result.StandardError).IsEmpty();
        }
        finally
        {
            Delete(repo);
        }
    }

    [Test]
    public async Task UnknownCommandUsesInvalidInvocationContract()
    {
        string repo = NewRepository();

        try
        {
            CommandOutcome result = await InvokeAsync(
                repo,
                ControlledDependencies.UnbornCleanRepository(),
                "not-a-command"
            );

            await Assert.That(result.ExitCode).IsEqualTo(2);
            await Assert.That(result.StandardError).Contains("not-a-command");
            await Assert.That(result.StandardOutput).IsEmpty();
        }
        finally
        {
            Delete(repo);
        }
    }

    [Test]
    public async Task MalformedOptionUsesInvalidInvocationContract()
    {
        string repo = NewRepository();

        try
        {
            CommandOutcome result = await InvokeAsync(
                repo,
                ControlledDependencies.UnbornCleanRepository(),
                "--not-a-real-option"
            );

            await Assert.That(result.ExitCode).IsEqualTo(2);
            await Assert.That(result.StandardError).Contains("--not-a-real-option");
            await Assert.That(result.StandardOutput).IsEmpty();
        }
        finally
        {
            Delete(repo);
        }
    }

    [Test]
    public async Task RulesJsonDeclaresFindingAndBatchOutputKinds()
    {
        string repo = NewRepository();

        try
        {
            CommandOutcome result = await InvokeAsync(
                repo,
                ControlledDependencies.UnbornCleanRepository(),
                "rules",
                "--output",
                "json"
            );

            await Assert.That(result.ExitCode).IsEqualTo(0);

            using JsonDocument json = JsonDocument.Parse(result.StandardOutput);
            JsonElement rules = json.RootElement.GetProperty("rules");

            await Assert.That(rules.GetArrayLength()).IsEqualTo(32);

            await Assert.That(
                rules.EnumerateArray().Select(x => x.GetProperty("id").GetString()!).TakeLast(17).ToArray()
            )
                .IsEquivalentTo(
                    new[] {
                        "architecture.abstraction.necessity",
                        "architecture.indirection.value",
                        "architecture.responsibility.cohesion",
                        "architecture.boundary.ownership",
                        "architecture.authority.uniqueness",
                        "architecture.lifecycle.binding",
                        "architecture.mechanism.explicitness",
                        "behavior.error.contract",
                        "behavior.validation.boundary",
                        "behavior.state.consistency",
                        "behavior.resource.ownership",
                        "tests.assertion.effectiveness",
                        "tests.change-contract.coverage",
                        "tests.isolation.coupling",
                        "docs.summary.quality.review",
                        "docs.summary.language.german.review",
                        "comments.intent.review"
                    }
                );

            await Assert.That(
                rules.EnumerateArray().Select(x => x.GetProperty("id").GetString()!).Count(
                    id => id.StartsWith("modernization.", StringComparison.Ordinal)
                )
            ).IsEqualTo(
                10
            );

            await Assert.That(
                rules.EnumerateArray().Any(
                    x => x.GetProperty("id").GetString() is "format.csharp.roslyn"
                        or "style.braces.required"
                        or "readability.long-line.review"
                        or "readability.control-flow.visual-block"
                )
            ).IsFalse();

            JsonElement rule = json.RootElement.GetProperty("rules").EnumerateArray().Single(
                x => x.GetProperty("id").GetString() == "docs.summary.quality.review"
            );

            await Assert.That(rule.GetProperty("outputKind").GetString()).IsEqualTo("review-batch");
            await Assert.That(rule.GetProperty("classification").GetString()).IsEqualTo("review-batch");
        }
        finally
        {
            Delete(repo);
        }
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

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Fixture.cs"), "public class NoSummary { }");

            CommandOutcome jsonResult = await InvokeAsync(
                repo,
                ControlledDependencies.Bootstrapped(),
                "check",
                "--output",
                "json"
            );

            await Assert.That(jsonResult.ExitCode).IsEqualTo(0);

            using JsonDocument json = JsonDocument.Parse(jsonResult.StandardOutput);
            JsonElement batch = json.RootElement.GetProperty("reviewBatches")[0];

            await Assert.That(batch.GetProperty("populationCount").GetInt32()).IsEqualTo(0);
            await Assert.That(batch.GetProperty("sampleCount").GetInt32()).IsEqualTo(0);
            await Assert.That(batch.GetProperty("items").GetArrayLength()).IsEqualTo(0);

            CommandOutcome text = await InvokeAsync(
                repo,
                ControlledDependencies.Bootstrapped(),
                "check",
                "--output",
                "text"
            );

            await Assert.That(text.StandardOutput).Contains(
                "docs.summary.quality.review — sample 0/0 — reviewer: implementer"
            );
        }
        finally
        {
            Delete(repo);
        }
    }

    [Test]
    public async Task UnexpectedHandlerExceptionUsesInternalFailureExitCode()
    {
        string repo = NewRepository();

        try
        {
            CliInvocation invocation = new(
                TextWriter.Null,
                TextWriter.Null,
                repo,
                ControlledDependencies.UnbornCleanRepository(),
                new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            );

            int exitCode = new HygieneCommandLine(invocation).Run(
                () => throw new InvalidOperationException("synthetic internal failure")
            );

            await Assert.That(exitCode).IsEqualTo(1);
        }
        finally
        {
            Delete(repo);
        }
    }

    /// <summary>Runs the real command composition in-process with captured writers, the given directory and dependencies.</summary>
    private static async Task<CommandOutcome> InvokeAsync(
        string workingDirectory,
        HygieneDependencies dependencies,
        params string[] arguments
    )
    {
        using StringWriter standardOutput = new();
        using StringWriter standardError = new();
        CliInvocation host = CliInvocation.Host();

        Dictionary<string, string?> variables = new(host.Variables, StringComparer.OrdinalIgnoreCase)
        {
            ["DOTNET_HYGIENE_SKIP_UPDATE"] = "1",
        };

        CliInvocation invocation = host with
        {
            Out = standardOutput,
            Error = standardError,
            WorkingDirectory = workingDirectory,
            Dependencies = dependencies,
            Variables = variables,
        };

        int exitCode = await HygieneCommandLine.InvokeAsync(arguments, invocation);

        return new CommandOutcome(exitCode, standardOutput.ToString(), standardError.ToString());
    }

    private static string NewRepository() => ControlledDependencies.CreateRepository("cli-unit");

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, true);
        }
    }

    private sealed record CommandOutcome(
        int ExitCode,
        string StandardOutput,
        string StandardError
    );
}
