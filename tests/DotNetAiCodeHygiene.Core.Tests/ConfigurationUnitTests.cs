using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>Read-only repository configuration and rule selection: validated first, never written, old state ignored.</summary>
[Category("Unit")]
public sealed class ConfigurationUnitTests
{
    private const string German = "docs.summary.language.german.review";

    private static void Config(Scenario scenario, string json) => scenario.Write(".hygiene/config.json", json);

    [Test]
    public async Task GermanRuleIsOffByDefaultAndOnlyConfigOrExplicitSelectionEnablesIt()
    {
        using Scenario scenario = Scenario.Create(
            "/// <summary>Das ist eine Zusammenfassung der Klasse.</summary>\npublic class A { }\n"
        );

        await Assert.That(scenario.Full().ExecutedRules.Any(rule => rule.Id == German)).IsFalse();
        await Assert.That(scenario.Full(German).ExecutedRules.Single().Id).IsEqualTo(German);
        Config(scenario, """{"schemaVersion":1,"enabledRules":["docs.summary.language.german.review"]}""");
        await Assert.That(scenario.Full().ExecutedRules.Any(rule => rule.Id == German)).IsTrue();
    }

    [Test]
    public async Task DisabledRulesAreSkippedAndExplicitSelectionOfADisabledRuleIsAnError()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");

        Config(scenario, """{"schemaVersion":1,"disabledRules":["docs.summary.required"],"futureProperty":true}""");

        await Assert.That(scenario.Full().ExecutedRules.Any(rule => rule.Id == "docs.summary.required")).IsFalse();

        ProductException? error = null;

        try
        {
            _ = scenario.Full("docs.summary.required");
        }
        catch (ProductException e)
        {
            error = e;
        }

        await Assert.That(error!.Message).Contains("docs.summary.required");
    }

    [Test]
    public async Task UnknownRuleOptionIsInvalidInvocationAndUnknownConfiguredRuleIsOnlyANote()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");
        ArgumentException? invocation = null;

        try
        {
            _ = scenario.Full("no.such.rule");
        }
        catch (ArgumentException e)
        {
            invocation = e;
        }

        await Assert.That(invocation!.Message).Contains("no.such.rule");

        Config(scenario, """{"schemaVersion":1,"disabledRules":["no.such.rule"]}""");

        ScanResult result = scenario.Full();

        await Assert.That(result.Complete).IsTrue();
        await Assert.That(result.Notes.Single()).Contains("no.such.rule");
    }

    [Test]
    public async Task MalformedOrUnsupportedConfigurationFailsBeforeAnyAnalysis()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");

        foreach (string json in new[] { "{ not json", """{"schemaVersion":2}""", "[]" })
        {
            Config(scenario, json);

            ProductException? error = null;

            try
            {
                _ = scenario.Full();
            }
            catch (ProductException e)
            {
                error = e;
            }

            await Assert.That(error).IsNotNull();
        }
    }

    [Test]
    public async Task OldProfileBaselineAndStateFilesAreIgnoredAndNeverModified()
    {
        using Scenario scenario = Scenario.Create("public class A { }\n");

        scenario.Write(".hygiene/profile.json", "{\"profile\":\"dotnet-11\",\"version\":3}");
        scenario.Write(".hygiene/.state/baseline.json", "{}");

        string before = string.Join(
            "|",
            Directory.EnumerateFiles(Path.Combine(scenario.Root, ".hygiene"), "*", SearchOption.AllDirectories).Order().Select(
                file => File.ReadAllText(file)
            )
        );

        ScanResult result = scenario.Full("docs.summary.required");

        await Assert.That(result.Complete).IsTrue();

        await Assert.That(
            string.Join(
                "|",
                Directory.EnumerateFiles(Path.Combine(scenario.Root, ".hygiene"), "*", SearchOption.AllDirectories).Order().Select(
                    file => File.ReadAllText(file)
                )
            )
        ).IsEqualTo(
            before
        );
    }
}
