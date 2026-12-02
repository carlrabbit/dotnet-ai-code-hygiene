using System.Text.Json;

namespace DotNetAiCodeHygiene.Core;

/// <summary>One evaluated item with the metadata the profile needs: identity, full path and the file that defines it.</summary>
internal sealed record EvaluatedItem(
    string Identity,
    string FullPath,
    string DefiningProjectFullPath
);

/// <summary>
/// Effective MSBuild evaluation of one project for one configuration: the profile's properties and item lists. Values are
/// typed facts; interpreting them against profile policy stays in <see cref="ProfileManager"/>. Tests supply independently
/// specified evaluations instead of starting MSBuild.
/// </summary>
internal sealed record EffectiveEvaluation(
    IReadOnlyDictionary<string, string> Properties,
    IReadOnlyDictionary<string, IReadOnlyList<EvaluatedItem>> Items
)
{
    internal string Property(string name) => Properties.TryGetValue(name, out string? value) ? value : "";

    internal IReadOnlyList<EvaluatedItem> Item(string name) =>
        Items.TryGetValue(name, out IReadOnlyList<EvaluatedItem>? items) ? items : [];
}

/// <summary>Evaluates one project file for one configuration in a fixed root; the profile's only SDK evaluation boundary.</summary>
internal delegate EffectiveEvaluation ProjectEvaluator(string project, string configuration);

/// <summary>
/// The real evaluation adapter: builds the <c>dotnet msbuild</c> request, runs it through the explicit runner, and decodes
/// the JSON into typed facts. Failure interpretation is unchanged: a process that cannot start, a nonzero exit and invalid
/// data each map to a product error.
/// </summary>
internal static class MSBuildEvaluationAdapter
{
    private const string Properties = "-getProperty:AnalysisLevel,EnableNETAnalyzers,EnforceCodeStyleInBuild,ManagePackageVersionsCentrally";
    private const string Items = "-getItem:Analyzer,PackageReference,PackageVersion,Compile";

    internal static ProjectEvaluator For(MSBuildEvaluationRunner runner, string root) =>
        (project, configuration) => Evaluate(runner, root, project, configuration);

    private static EffectiveEvaluation Evaluate(
        MSBuildEvaluationRunner runner,
        string root,
        string project,
        string configuration
    )
    {
        ExternalCommandResult result;

        try
        {
            result = runner(root, [project, "-property:Configuration=" + configuration, Properties, Items]);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            throw new ProductException("Could not start MSBuild evaluation.");
        }

        if (result.ExitCode != 0)
        {
            throw new ProductException("MSBuild evaluation failed: " + result.StandardError);
        }

        try
        {
            return Decode(result.StandardOutput);
        }
        catch (JsonException)
        {
            throw new ProductException("MSBuild returned invalid evaluation data: " + result.StandardError);
        }
    }

    private static EffectiveEvaluation Decode(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        Dictionary<string, string> properties = new(StringComparer.Ordinal);

        foreach (JsonProperty property in root.GetProperty("Properties").EnumerateObject())
        {
            properties[property.Name] = property.Value.GetString() ?? "";
        }

        Dictionary<string, IReadOnlyList<EvaluatedItem>> items = new(StringComparer.Ordinal);

        foreach (JsonProperty list in root.GetProperty("Items").EnumerateObject())
        {
            items[list.Name] = list.Value.EnumerateArray().Select(
                item => new EvaluatedItem(
                    Text(item, "Identity"),
                    Text(item, "FullPath"),
                    Text(item, "DefiningProjectFullPath")
                )
            ).ToArray();
        }

        return new EffectiveEvaluation(properties, items);
    }

    private static string Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out JsonElement value) ? value.GetString() ?? "" : "";
}
