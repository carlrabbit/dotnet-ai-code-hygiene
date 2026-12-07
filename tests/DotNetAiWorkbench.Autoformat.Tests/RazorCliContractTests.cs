using System.Text;
using System.Text.Json;
using DotNetAiWorkbench.Autoformat.Core;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// The built-source CLI contract for Razor (A4 F03): a disposable committed repository without a project file, a root global.json, a nested
/// child working directory and root-relative paths. Format and normalize run on identical clean bytes; the metrics record is opt-in and written
/// outside the checkout. Expected bytes are the literal oracles from <see cref="RazorFormattingTests"/>.
/// </summary>
public sealed class RazorCliContractTests
{
    // The consumer root selects the SDK; this is the same selection policy as the repository's own global.json.
    private const string GlobalJson = "{\n  \"sdk\": {\n    \"version\": \"11.0.100-rc.1.26425.128\",\n    \"allowPrerelease\": true,\n    \"rollForward\": \"latestFeature\"\n  }\n}\n";

    // Selected Razor files are root-relative; the working directory of each invocation is the nested components directory.
    private const string ComponentDirectory = "components";
    private const string Malformed = "<div>\n<DocumentEditor><span>x</span>\n</div>\n";

    [Test]
    public async Task BuiltCliFormatAndNormalizeProduceIdenticalOracleBytesFromNestedCwdWithOneMetricsRecord()
    {
        string root = Fixture(
            ("components/A.razor", RazorFormattingTests.OracleABefore),
            ("components/B.razor", RazorFormattingTests.OracleBBefore),
            ("components/C.razor", RazorFormattingTests.OracleCBefore),
            ("components/D.razor", RazorFormattingTests.OracleDBefore),
            ("components/Bad.razor", Malformed));
        string nested = Path.Combine(root, ComponentDirectory);
        string[] selected = ["components/A.razor", "components/B.razor", "components/C.razor", "components/D.razor", "components/Bad.razor"];
        try
        {
            // Format, metrics disabled.
            var format = await AutoformatContractTests.RunAutoformatCliDetailedAsync(nested, ["format", .. selected]);
            await Assert.That(format.ExitCode).IsEqualTo(0);
            byte[][] formatted = Read(root, selected);
            AssertOracleBytes(formatted);

            // Normalize from the identical clean starting bytes, metrics enabled with the record outside the checkout.
            LifecycleTestSupport.Git(root, "checkout", "--", ".");
            string metricsPath = Path.Combine(Path.GetTempPath(), "razor-cli-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var normalize = await AutoformatContractTests.RunAutoformatCliDetailedAsync(nested, ["normalize", "--metrics", metricsPath, .. selected]);
                await Assert.That(normalize.ExitCode).IsEqualTo(0);
                byte[][] normalized = Read(root, selected);
                for (int i = 0; i < selected.Length; i++) { await Assert.That(normalized[i]).IsEquivalentTo(formatted[i]); }

                // Bad.razor is skipped with a notice before it becomes eligible, so the single selectedFiles workload total is the four eligible files.
                await Assert.That(normalize.Stdout + normalize.Stderr).Contains("Bad.razor");
                using JsonDocument record = JsonDocument.Parse(await File.ReadAllTextAsync(metricsPath));
                await Assert.That(FindCounter(record.RootElement, "selectedFiles")).IsEqualTo(4L);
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
            var result = await AutoformatContractTests.RunAutoformatCliDetailedAsync(nested, ["normalize", "components/Local.razor"]);

            await Assert.That(result.ExitCode).IsEqualTo(2);
            await Assert.That(result.Stdout.TrimStart().StartsWith('{')).IsFalse();
            await Assert.That(result.Stderr).Contains("_Imports.razor");
            await Assert.That(result.Stderr).Contains("Local.razor");
            await Assert.That(File.ReadAllBytes(Path.Combine(root, "components", "Local.razor"))).IsEquivalentTo(before);
            await Assert.That(File.ReadAllText(Path.Combine(root, "_Imports.razor"))).IsEqualTo("@preservewhitespace true\n");
        }
        finally { LifecycleTestSupport.DeleteTree(root); }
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

    /// <summary>The first numeric property with the given name anywhere in the record, so the test does not depend on one nesting shape.</summary>
    private static long? FindCounter(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.NameEquals(name) && property.Value.ValueKind == JsonValueKind.Number) { return property.Value.GetInt64(); }
                long? nested = FindCounter(property.Value, name);
                if (nested is not null) { return nested; }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                long? nested = FindCounter(item, name);
                if (nested is not null) { return nested; }
            }
        }

        return null;
    }
}
