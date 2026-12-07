using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNetAiWorkbench.Autoformat.Core;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// The built-source CLI contract for Razor (A4 F03, corrected by A5): a disposable committed repository without a project file, a root
/// global.json, a nested child working directory and root-relative paths. Format and normalize run on identical clean bytes and both emit
/// the versioned JSON report, which is parsed from stdout alone. The metrics record is opt-in, written outside the checkout, and read through
/// its actual camel-case schema. Expected bytes are the literal oracles from <see cref="RazorFormattingTests"/>.
/// </summary>
public sealed class RazorCliContractTests
{
    // The consumer root selects the SDK; this is the same selection policy as the repository's own global.json.
    private const string GlobalJson = "{\n  \"sdk\": {\n    \"version\": \"11.0.100-rc.1.26425.128\",\n    \"allowPrerelease\": true,\n    \"rollForward\": \"latestFeature\"\n  }\n}\n";

    // Selected Razor files are root-relative; the working directory of each invocation is the nested components directory.
    private const string ComponentDirectory = "components";
    private const string Malformed = "<div>\n<DocumentEditor><span>x</span>\n</div>\n";
    private static readonly string[] Eligible = ["components/A.razor", "components/B.razor", "components/C.razor", "components/D.razor"];
    private static readonly string[] Selected = [.. Eligible, "components/Bad.razor"];

    [Test]
    public async Task BuiltCliFormatAndNormalizeEmitEquivalentJsonReportsAndOracleBytesFromNestedCwdWithOneMetricsRecord()
    {
        string root = Fixture(
            ("components/A.razor", RazorFormattingTests.OracleABefore),
            ("components/B.razor", RazorFormattingTests.OracleBBefore),
            ("components/C.razor", RazorFormattingTests.OracleCBefore),
            ("components/D.razor", RazorFormattingTests.OracleDBefore),
            ("components/Bad.razor", Malformed));
        string nested = Path.Combine(root, ComponentDirectory);
        try
        {
            // Format, metrics disabled.
            var format = await AutoformatContractTests.RunAutoformatCliDetailedAsync(nested, ["format", "--output", "json", .. Selected]);
            await Assert.That(format.ExitCode).IsEqualTo(0);
            using JsonDocument formatReport = JsonDocument.Parse(format.Stdout);
            AssertReport(formatReport.RootElement, "format");
            byte[][] formatted = Read(root, Selected);
            AssertOracleBytes(formatted);

            // Normalize from the identical clean starting bytes, metrics enabled with the record outside the checkout.
            LifecycleTestSupport.Git(root, "checkout", "--", ".");
            string metricsPath = Path.Combine(Path.GetTempPath(), "razor-cli-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var normalize = await AutoformatContractTests.RunAutoformatCliDetailedAsync(nested, ["normalize", "--output", "json", "--metrics", metricsPath, .. Selected]);
                await Assert.That(normalize.ExitCode).IsEqualTo(0);
                using JsonDocument normalizeReport = JsonDocument.Parse(normalize.Stdout);
                AssertReport(normalizeReport.RootElement, "normalize");
                await Assert.That(Canonical(normalizeReport.RootElement)).IsEqualTo(Canonical(formatReport.RootElement));

                byte[][] normalized = Read(root, Selected);
                for (int i = 0; i < Selected.Length; i++) { await Assert.That(normalized[i].AsSpan().SequenceEqual(formatted[i])).IsTrue(); }

                using JsonDocument record = JsonDocument.Parse(await File.ReadAllTextAsync(metricsPath));
                JsonElement workload = record.RootElement.GetProperty("workload").GetProperty("counters");
                // One selectedFiles total for the four eligible files; Bad.razor is skipped before it becomes eligible.
                await Assert.That(workload.GetProperty("selectedFiles").GetInt64()).IsEqualTo(4L);

                // The Razor discovery launches the SDK once; no C# restore/format or Biome process runs for a Razor-only selection.
                string[] spans = record.RootElement.GetProperty("spans").EnumerateArray().Select(span => span.GetProperty("name").GetString()!).ToArray();
                await Assert.That(spans.Count(name => name == "dotnet.info")).IsEqualTo(1);
                await Assert.That(spans.Any(name => name.StartsWith("dotnet.format", StringComparison.Ordinal) || name == "dotnet.restore" || name.StartsWith("biome.", StringComparison.Ordinal))).IsFalse();
            }
            finally { File.Delete(metricsPath); }
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    [Test]
    public async Task UnselectedRootImportTrueAndLocalFalseComponentFailsWithSeparatedStreamsAndNoChange()
    {
        string root = Fixture(
            ("_Imports.razor", "@preservewhitespace true\n"),
            ("components/Local.razor", "@preservewhitespace false\n<div>x</div>\n"));
        string nested = Path.Combine(root, ComponentDirectory);
        try
        {
            byte[] before = File.ReadAllBytes(Path.Combine(root, "components", "Local.razor"));
            var result = await AutoformatContractTests.RunAutoformatCliDetailedAsync(nested, ["normalize", "--output", "json", "components/Local.razor"]);

            await Assert.That(result.ExitCode).IsEqualTo(2);
            // Failure contract: no report on stdout; the policy violation, its offending import location and the affected file are on stderr.
            await Assert.That(result.Stdout.Trim()).IsEmpty();
            await Assert.That(result.Stderr).Contains("Razor whitespace-preservation policy violation");
            await Assert.That(result.Stderr).Contains("'@preservewhitespace true' in '_Imports.razor' at line 1, column 1");
            await Assert.That(result.Stderr).Contains("components/Local.razor");
            await Assert.That(result.Stderr).Contains("No changes were made.");
            await Assert.That(File.ReadAllBytes(Path.Combine(root, "components", "Local.razor")).AsSpan().SequenceEqual(before)).IsTrue();
            await Assert.That(File.ReadAllText(Path.Combine(root, "_Imports.razor"))).IsEqualTo("@preservewhitespace true\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
    }

    /// <summary>The fixed success report: four eligible root-relative files, one razor-layout phase, no C#/Biome rules, and the positioned malformed notice.</summary>
    private static void AssertReport(JsonElement report, string mode)
    {
        AssertEqual(report.GetProperty("status").GetString(), "complete");
        AssertEqual(report.GetProperty("mode").GetString(), mode);
        AssertEqual(report.GetProperty("targetCount").GetInt32(), 4);
        AssertEqual(report.GetProperty("changedCount").GetInt32(), 4);
        AssertEqual(Strings(report.GetProperty("selectedPaths")), Eligible);
        AssertEqual(Strings(report.GetProperty("changedPaths")), Eligible);
        AssertEqual(Strings(report.GetProperty("phases")), ["razor-layout"]);
        AssertEqual(report.GetProperty("selectedRules").GetArrayLength(), 0);

        string[] notices = Strings(report.GetProperty("notices"));
        AssertEqual(notices.Length, 1);
        if (!Regex.IsMatch(notices[0], @"^components/Bad\.razor: line \d+, column \d+: .+; the file is unchanged\.$"))
        {
            throw new InvalidOperationException("The malformed-file notice is not positioned as expected: " + notices[0]);
        }
    }

    /// <summary>The report with the mode removed, so format and normalize are compared on every other field.</summary>
    private static string Canonical(JsonElement report) =>
        string.Join("\n", report.EnumerateObject().Where(property => property.Name != "mode").OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property => property.Name + "=" + property.Value.GetRawText()));

    private static string[] Strings(JsonElement array) => array.EnumerateArray().Select(item => item.GetString()!).ToArray();

    private static void AssertEqual<T>(T actual, T expected)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected)) { throw new InvalidOperationException($"Expected {expected} but found {actual}."); }
    }

    private static void AssertEqual(string[] actual, string[] expected)
    {
        if (!actual.SequenceEqual(expected)) { throw new InvalidOperationException($"Expected [{string.Join(", ", expected)}] but found [{string.Join(", ", actual)}]."); }
    }

    /// <summary>A committed disposable repository: a root global.json and the given files, with no project file, editorconfig or Biome policy.</summary>
    private static string Fixture(params (string Path, string Content)[] files)
    {
        string root = LifecycleTestSupport.CreateRoot();
        LifecycleTestSupport.Git(root, "init", "-q");
        LifecycleTestSupport.Git(root, "config", "core.autocrlf", "false");
        LifecycleTestSupport.Git(root, "config", "user.email", "fixture@example.invalid");
        LifecycleTestSupport.Git(root, "config", "user.name", "fixture");
        File.WriteAllText(Path.Combine(root, "global.json"), GlobalJson);
        foreach ((string relative, string content) in files)
        {
            string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content, new UTF8Encoding(false));
        }

        LifecycleTestSupport.CommitAll(root, "fixture");
        return root;
    }

    private static byte[][] Read(string root, string[] relatives) =>
        relatives.Select(relative => File.ReadAllBytes(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)))).ToArray();

    private static void AssertOracleBytes(byte[][] actual)
    {
        string[] expected = [RazorFormattingTests.OracleAAfter, RazorFormattingTests.OracleBAfter, RazorFormattingTests.OracleCAfter, RazorFormattingTests.OracleDAfter, Malformed];
        for (int i = 0; i < expected.Length; i++)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(expected[i]);
            if (!actual[i].AsSpan().SequenceEqual(bytes)) { throw new InvalidOperationException($"Oracle bytes differ for file index {i}."); }
        }
    }
}
