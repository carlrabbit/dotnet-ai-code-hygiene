
using System.Text.Json;
using DotNetAiCodeHygiene.Cli;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>The command surface, option validation order, rendering and exit mapping of the read-only CLI, with controlled dependencies.</summary>
[Category("Unit")]
public sealed class CliUnitTests
{
    private sealed record Outcome(
        int ExitCode,
        string Output,
        string Error
    );

    private static async Task<Outcome> Run(
        string workingDirectory,
        HygieneDependencies dependencies,
        params string[] args
    )
    {
        StringWriter output = new();
        StringWriter error = new();

        int exit = await HygieneCommandLine.InvokeAsync(
            args,
            new CliInvocation(output, error, workingDirectory, dependencies)
        );

        return new Outcome(exit, output.ToString(), error.ToString());
    }

    private static GitCommandRunner Scripted(
        string raw,
        string patch,
        string untracked = ""
    ) => (_, arguments) =>
    {
        if (arguments[0] == "rev-parse")
        {
            return new(0, "0123456789abcdef0123456789abcdef01234567\n", "");
        }

        if (arguments.Contains("--raw"))
        {
            return new(0, raw, "");
        }

        if (arguments.Contains("--unified=0"))
        {
            return new(0, patch, "");
        }

        return new(0, untracked, "");
    };

    [Test]
    public async Task OnlyCheckRulesHelpAndSkillRemainAndRemovedCommandsAreInvalid()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");

        foreach (string removed in new[] {
            "baseline",
            "bootstrap",
            "update",
            "format",
            "normalize",
            "review",
            "audit",
            "explain",
            "ignore",
            "ignores"
        })
        {
            Outcome outcome = await Run(scenario.Root, scenario.Dependencies(), removed);

            await Assert.That(outcome.ExitCode).IsEqualTo(2);
        }

        Outcome help = await Run(scenario.Root, scenario.Dependencies(), "help", "--agent");

        await Assert.That(help.ExitCode).IsEqualTo(0);
        await Assert.That(help.Output).Contains("check [--base <commit>]");
        await Assert.That(help.Output).Contains("Exit 0");
    }

    [Test]
    public async Task OptionsAreValidatedBeforeAnyGitOrProjectWork()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");

        // The scenario's Git runner fails the test on any command, so exit 2 proves nothing was acquired.
        foreach (string[] args in new[] {
            new[] { "check", "--output", "xml" },
            ["check", "--rule", "no.such.rule"],
            ["check", "--base", " "],
            ["rules", "--output", "yaml"]
        })
        {
            Outcome outcome = await Run(scenario.Root, scenario.Dependencies(), args);

            await Assert.That(outcome.ExitCode).IsEqualTo(2);
        }
    }

    [Test]
    public async Task RulesListsTwentyRulesWithTheGermanRuleOffByDefault()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");
        Outcome json = await Run(scenario.Root, scenario.Dependencies(), "rules", "--output", "json");
        using JsonDocument document = JsonDocument.Parse(json.Output);
        JsonElement[] rules = document.RootElement.GetProperty("rules").EnumerateArray().ToArray();

        await Assert.That(json.ExitCode).IsEqualTo(0);
        await Assert.That(rules.Length).IsEqualTo(20);

        await Assert.That(
            rules.Where(rule => !rule.GetProperty("enabled").GetBoolean()).Select(
                rule => rule.GetProperty("id").GetString()
            ).ToArray()
        ).IsEquivalentTo(
            new[] { "docs.summary.language.german.review" }
        );

        Outcome text = await Run(scenario.Root, scenario.Dependencies(), "rules");

        await Assert.That(text.Output).Contains("off docs.summary.language.german.review");
    }

    [Test]
    public async Task FullCheckRendersFindingsInTextAndJsonAndFindingsDoNotChangeTheExitCode()
    {
        using Scenario scenario = Scenario.Create("public class Undocumented { }\n");
        Outcome text = await Run(scenario.Root, scenario.Dependencies(), "check", "--rule", "docs.summary.required");

        Outcome json = await Run(
            scenario.Root,
            scenario.Dependencies(),
            "check",
            "--rule",
            "docs.summary.required",
            "--output",
            "json"
        );

        using JsonDocument document = JsonDocument.Parse(json.Output);

        await Assert.That(text.ExitCode).IsEqualTo(0);
        await Assert.That(text.Output).Contains("src/Code.cs(1,");
        await Assert.That(text.Output).Contains("full scan");
        await Assert.That(json.ExitCode).IsEqualTo(0);
        await Assert.That(document.RootElement.GetProperty("mode").GetString()).IsEqualTo("full");
        await Assert.That(document.RootElement.GetProperty("complete").GetBoolean()).IsTrue();
        await Assert.That(document.RootElement.GetProperty("findings").GetArrayLength()).IsEqualTo(1);
    }

    [Test]
    public async Task CleanDeltaReturnsNothingAndAnIncompleteAnalysisIsExitFiveNotClean()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");

        Outcome clean = await Run(
            scenario.Root,
            scenario.Dependencies() with
            {
                Git = Scripted("", "")
            },
            "check",
            "--base",
            "HEAD"
        );

        await Assert.That(clean.ExitCode).IsEqualTo(0);
        await Assert.That(clean.Output).Contains("0 finding(s), 0 review candidate(s); analysis complete.");

        string patch = "diff --git a/src/Missing.cs b/src/Missing.cs\n--- a/src/Missing.cs\n+++ b/src/Missing.cs\n@@ -1 +1 @@\n-old\n+new\n";

        Outcome incomplete = await Run(
            scenario.Root,
            scenario.Dependencies() with
            {
                Git = Scripted(":100644 100644 aaaaaaa bbbbbbb M\0src/Missing.cs\0", patch)
            },
            "check",
            "--base",
            "HEAD",
            "--output",
            "json"
        );

        using JsonDocument document = JsonDocument.Parse(incomplete.Output);

        await Assert.That(incomplete.ExitCode).IsEqualTo(5);
        await Assert.That(document.RootElement.GetProperty("complete").GetBoolean()).IsFalse();
        await Assert.That(document.RootElement.GetProperty("incompleteReasons").GetArrayLength()).IsEqualTo(1);
    }

    [Test]
    public async Task GitAndRefFailuresMapToTheirDocumentedExitCodes()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");

        Outcome missingGit = await Run(
            scenario.Root,
            scenario.Dependencies() with
            {
                Git = (_, _) => throw new System.ComponentModel.Win32Exception("git not found")
            },
            "check",
            "--base",
            "HEAD"
        );

        Outcome badRef = await Run(
            scenario.Root,
            scenario.Dependencies() with
            {
                Git = (_, _) => new(128, "", "fatal: bad revision")
            },
            "check",
            "--base",
            "nope"
        );

        await Assert.That(missingGit.ExitCode).IsEqualTo(4);
        await Assert.That(badRef.ExitCode).IsEqualTo(3);
        await Assert.That(badRef.Error).Contains("nope");
    }

    [Test]
    public async Task VersionAndBuildInfoAreReadOnlyActions()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");
        Outcome version = await Run(scenario.Root, scenario.Dependencies(), "--version");
        Outcome info = await Run(scenario.Root, scenario.Dependencies(), "--build-info");

        await Assert.That(version.ExitCode).IsEqualTo(0);
        await Assert.That(version.Output.Trim().Length).IsGreaterThan(0);
        await Assert.That(info.ExitCode).IsEqualTo(0);

        using JsonDocument document = JsonDocument.Parse(info.Output);

        await Assert.That(document.RootElement.GetProperty("tool").GetString()).IsEqualTo("hygiene");
    }
}
