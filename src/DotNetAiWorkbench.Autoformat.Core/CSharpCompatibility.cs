using Microsoft.CodeAnalysis.Diagnostics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The finite inventory of explicit C# effective preferences that the Workbench-owned normalize transforms can contradict. Each entry names the
/// native key, the rule or reason it protects, and the accepted values; the first accepted value is the value written by a new seed. The inventory is
/// the only list of these keys: the seed and the validator both read it. It validates explicit effective preferences only. It does not validate the
/// shape of any configuration file, and it does not claim to detect every external style conflict.
/// </summary>
internal static class CSharpCompatibility
{
    /// <summary>One protected preference: its key, the custom rule or reason it protects, and its accepted values (the first is seeded).</summary>
    internal sealed record Entry(string Key, string Protects, params string[] Accepted);

    /// <summary>The binding compatibility inventory. Boolean entries accept exactly the listed value; the severity suffix is ignored.</summary>
    internal static readonly IReadOnlyList<Entry> Inventory =
    [
        new("csharp_style_var_for_built_in_types", "modernization.var-style", "false"),
        new("csharp_style_var_when_type_is_apparent", "modernization.var-style", "false"),
        new("csharp_style_var_elsewhere", "modernization.var-style", "false"),
        new("csharp_style_expression_bodied_methods", "modernization.expression-body", "true"),
        new("csharp_style_expression_bodied_properties", "modernization.expression-body", "true"),
        new("dotnet_style_prefer_collection_expression", "modernization.collection-expression", "when_types_exactly_match", "when_types_loosely_match"),
        new("csharp_style_prefer_primary_constructors", "modernization.primary-constructor", "true"),
        new("csharp_style_prefer_switch_expression", "modernization.switch-expression", "true"),
        new("dotnet_style_prefer_conditional_expression_over_return", "modernization.conditional", "true"),
        new("dotnet_style_prefer_conditional_expression_over_assignment", "modernization.conditional", "true"),
        new("dotnet_style_object_initializer", "modernization.object-initializer", "true"),
        new("dotnet_style_readonly_field", "modernization.readonly-field", "true"),
        new("csharp_style_inlined_variable_declaration", "modernization.inline-declaration", "true"),
        new("indent_style", "readability layout emits spaces", "space"),
        new("indent_size", "CSharpLayoutEngine.Step = 4", "4"),
        new("csharp_preserve_single_line_blocks", "final layout expands owned blocks", "false"),
        new("csharp_preserve_single_line_statements", "final layout expands owned statement boundaries", "false"),
        new("csharp_new_line_before_members_in_anonymous_types", "final layout expands owned anonymous members", "true")
    ];

    /// <summary>The compatible explicit values written by a new seed: the first accepted value of every entry.</summary>
    internal static IReadOnlyList<(string Key, string Value)> SeedValues { get; } = Inventory.Select(entry => (entry.Key, entry.Accepted[0])).ToArray();

    /// <summary>One incompatible effective preference on one source.</summary>
    internal sealed record Conflict(string Path, string Key, string Actual, string Expected, string Protects);

    /// <summary>
    /// Checks the effective native preferences of each selected source against the inventory. An absent or unset preference is not a conflict.
    /// Findings are returned in deterministic order (path, then key, both ordinal).
    /// </summary>
    internal static IReadOnlyList<Conflict> Find(IEnumerable<(string Path, AnalyzerConfigOptions Options)> sources)
    {
        var conflicts = new List<Conflict>();
        foreach ((string path, AnalyzerConfigOptions options) in sources.OrderBy(source => source.Path, StringComparer.Ordinal))
        {
            foreach (Entry entry in Inventory)
            {
                if (!options.TryGetValue(entry.Key, out string? raw) || IsUnset(raw)) { continue; }
                string value = Normalize(raw);
                if (entry.Key == "indent_size" && value.Equals("tab", StringComparison.OrdinalIgnoreCase))
                {
                    // The tab keyword means the effective tab width; it is compatible only when that width is the layout step with space indentation.
                    if (!TabWidthMatches(options)) { conflicts.Add(new(path, entry.Key, raw.Trim(), entry.Accepted[0], entry.Protects)); }
                    continue;
                }

                if (!entry.Accepted.Any(accepted => accepted.Equals(value, StringComparison.OrdinalIgnoreCase)))
                {
                    conflicts.Add(new(path, entry.Key, raw.Trim(), entry.Accepted[0], entry.Protects));
                }
            }
        }

        return conflicts;
    }

    /// <summary>
    /// Compact, deterministic diagnostic: identical key, value and rule conflicts are grouped with the affected count and the representative (first)
    /// path. Returns null when no conflict exists.
    /// </summary>
    internal static string? Message(IReadOnlyList<Conflict> conflicts)
    {
        if (conflicts.Count == 0) { return null; }
        var groups = conflicts
            .GroupBy(conflict => (conflict.Key, conflict.Actual, conflict.Expected, conflict.Protects))
            .OrderBy(group => group.Key.Key, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Actual, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Protects, StringComparer.Ordinal)
            .Select(group =>
            {
                string representative = group.Select(conflict => conflict.Path).Order(StringComparer.Ordinal).First();
                int count = group.Count();
                string files = count == 1 ? "1 file" : $"{count} files";
                return $"{group.Key.Key}={group.Key.Actual} (expected {group.Key.Expected}; {group.Key.Protects}), {files}, e.g. {representative}";
            });
        return "C# normalization incompatible: " + string.Join("; ", groups)
            + ". Set the compatible value in the applicable native configuration or use format (whitespace only). No changes were made.";
    }

    /// <summary>Whether a raw value is the native unset marker (absent for every purpose).</summary>
    private static bool IsUnset(string raw) => raw.Trim().Equals("unset", StringComparison.OrdinalIgnoreCase);

    /// <summary>The value without its optional native `:severity` suffix, trimmed.</summary>
    private static string Normalize(string raw)
    {
        int colon = raw.IndexOf(':');
        return (colon < 0 ? raw : raw[..colon]).Trim();
    }

    /// <summary>Tab-width resolution for indent_size=tab: the effective tab_width must be explicit and equal to the layout step.</summary>
    private static bool TabWidthMatches(AnalyzerConfigOptions options)
    {
        if (!options.TryGetValue("tab_width", out string? width) || IsUnset(width)) { return false; }
        return int.TryParse(Normalize(width), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int tab) && tab == 4;
    }
}
