using System.Reflection;
using System.Text.Json;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The opt-in Biome adoption contract: one embedded canonical root biome.json, structural equality for adoption, the fixed
/// extension and exclusion selection rules, and the nested-configuration conflict check. Adoption never merges configurations.
/// </summary>
public static class BiomePolicy
{
    /// <summary>The single exact Biome version the first slice supports (its fixture version); patches 10 and later are supported.</summary>
    public const string FixtureVersion = "2.6.10";
    public const string ConfigFileName = "biome.json";
    public const string JsoncConfigFileName = "biome.jsonc";
    public const string PackageName = "@biomejs/biome";
    public const string InstallInstruction = "bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10";

    /// <summary>The native per-file size bound, shared by the canonical configuration (files.maxSize) and Workbench preflight.</summary>
    public const long MaxSourceBytes = 1048576;

    private static readonly Lazy<string> canonical = new(LoadCanonical);

    /// <summary>The exact canonical root policy text written by explicit init (the embedded resource, byte for byte).</summary>
    public static string CanonicalText => canonical.Value;

    private static readonly Lazy<(IReadOnlyList<string> Rules, bool OrganizeImports)> derived = new(() => DeriveFromCanonical(CanonicalText));

    /// <summary>
    /// The rule identifiers the embedded canonical policy enables, derived from its linter rule groups in declaration order. The embedded
    /// configuration is the only authority: no second list of rule names exists in code.
    /// </summary>
    public static IReadOnlyList<string> SelectedRuleIds => derived.Value.Rules;

    /// <summary>The import-organization assist identifier, reported only when the policy enables it and a JS/TS source is selected for normalization.</summary>
    public const string OrganizeImportsRuleId = "biome.assist.organizeImports";

    /// <summary>Whether the embedded canonical policy enables import organization (its source action is on).</summary>
    public static bool OrganizeImportsEnabled => derived.Value.OrganizeImports;

    /// <summary>The supported source extensions. Matching is case-insensitive; no other extension is inferred from a language name.</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } =
        [".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".mts", ".cts", ".json", ".jsonc", ".css", ".scss", ".html", ".md", ".yaml", ".yml"];

    /// <summary>The JS/TS extensions that carry lint and import-organization scope.</summary>
    public static IReadOnlyList<string> ScriptExtensions { get; } = [".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".mts", ".cts"];

    private static readonly HashSet<string> ExcludedSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", "dist", "build", "coverage", "artifacts", "vendor", "vendors", "third_party", "third-party",
        ".guide", ".execution", ".guide-sync", ".review", ".agenttrace", ".hygiene"
    };

    private static readonly HashSet<string> ExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bun.lock", "bun.lockb", "package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "composer.lock", "biome.json", "biome.jsonc"
    };

    /// <summary>The adoption state of the repository root, from the exact structure of its single root configuration.</summary>
    public enum AdoptionState
    {
        /// <summary>Neither root configuration exists.</summary>
        Absent,

        /// <summary>Exactly one root biome.json that is structurally equal to the canonical policy.</summary>
        Adopted,

        /// <summary>A different root biome.json, a biome.jsonc, or both: not the canonical policy.</summary>
        Conflict
    }

    /// <summary>Reads the adoption state. Structural equality ignores object property order and whitespace; array order is significant.</summary>
    public static AdoptionState Classify(string root)
    {
        bool json = File.Exists(Path.Combine(root, ConfigFileName));
        bool jsonc = File.Exists(Path.Combine(root, JsoncConfigFileName));
        if (!json && !jsonc) { return AdoptionState.Absent; }
        if (json && !jsonc && StructurallyEqualToCanonical(File.ReadAllText(Path.Combine(root, ConfigFileName)))) { return AdoptionState.Adopted; }
        return AdoptionState.Conflict;
    }

    /// <summary>
    /// Explicit opt-in initialization: creates the canonical root biome.json when no root configuration exists, leaves a structurally equal
    /// one byte-preserved, and refuses anything else without mutation. Creates no .editorconfig and evaluates no project.
    /// </summary>
    public static bool Initialize(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        switch (Classify(root))
        {
            case AdoptionState.Adopted:
                return false;
            case AdoptionState.Absent:
                File.WriteAllText(Path.Combine(root, ConfigFileName), CanonicalText, new System.Text.UTF8Encoding(false));
                return true;
            default:
                throw new ProductException(ConflictInstruction(root, "init --biome"));
        }
    }

    /// <summary>Throws the actionable reconciliation message unless the root is adopted with the canonical policy.</summary>
    public static void RequireAdopted(string root)
    {
        if (Classify(root) != AdoptionState.Adopted)
        {
            throw new ProductException(ConflictInstruction(root, "a Biome target selection"));
        }
    }

    /// <summary>
    /// Adopted repositories reject a nested biome.json or biome.jsonc on the ancestor path of any selected Biome target, regardless of content,
    /// because a nested configuration would silently change what the native formatter applies.
    /// </summary>
    public static void RequireNoNestedConfiguration(string root, IEnumerable<string> relativeTargets)
    {
        var directories = relativeTargets
            .Select(target => Path.GetDirectoryName(target.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty)
            .Distinct(StringComparer.Ordinal);
        foreach (string relativeDirectory in directories)
        {
            string directory = root;
            foreach (string segment in relativeDirectory.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                directory = Path.Combine(directory, segment);
                foreach (string name in new[] { ConfigFileName, JsoncConfigFileName })
                {
                    string candidate = Path.Combine(directory, name);
                    if (File.Exists(candidate))
                    {
                        throw new ProductException($"A nested Biome configuration '{Path.GetRelativePath(root, candidate).Replace('\\', '/')}' is on the path of a selected Biome target. Remove it so the canonical root policy governs; no changes were made.");
                    }
                }
            }
        }
    }

    /// <summary>Whether a repository-relative path is a Biome source candidate by extension, ignoring exclusions.</summary>
    public static bool HasSupportedExtension(string relativePath)
    {
        string extension = Path.GetExtension(relativePath);
        return SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether a repository-relative path is a JS/TS source (lint and import-organization scope).</summary>
    public static bool IsScript(string relativePath) => ScriptExtensions.Contains(Path.GetExtension(relativePath), StringComparer.OrdinalIgnoreCase);

    /// <summary>The fixed selection exclusions over repository-relative, forward-slash paths. The caller has already applied tracked-entry rules.</summary>
    public static bool IsExcluded(string relativePath)
    {
        string[] segments = relativePath.Split('/');
        if (segments.Take(segments.Length - 1).Any(ExcludedSegments.Contains)) { return true; }
        string name = segments[^1];
        if (ExcludedFileNames.Contains(name)) { return true; }
        if (name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".min.css", StringComparison.OrdinalIgnoreCase)) { return true; }
        if (name.Contains(".generated.", StringComparison.OrdinalIgnoreCase) || name.Contains(".g.", StringComparison.OrdinalIgnoreCase)) { return true; }
        return relativePath.StartsWith("docs/milestones/seeds/", StringComparison.OrdinalIgnoreCase);
    }

    private static string ConflictInstruction(string root, string purpose)
    {
        AdoptionState state = Classify(root);
        string reason = state switch
        {
            AdoptionState.Absent => "the repository has no root biome.json",
            _ => "the root Biome configuration is not the canonical Autoformat policy (a different biome.json, a biome.jsonc, or both)"
        };
        return $"Biome is not adopted for {purpose}: {reason}. Reconcile it manually: remove or replace the conflicting root configuration file(s) so that only the canonical root biome.json remains, run `dotnet autoformat init --biome`, and commit the result. No changes were made.";
    }

    private static bool StructurallyEqualToCanonical(string candidate)
    {
        try
        {
            using JsonDocument expected = JsonDocument.Parse(CanonicalText);
            using JsonDocument actual = JsonDocument.Parse(candidate);
            return JsonEquals(expected.RootElement, actual.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool JsonEquals(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind) { return false; }
        switch (left.ValueKind)
        {
            case JsonValueKind.Object:
                var leftProperties = left.EnumerateObject().ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
                var rightProperties = right.EnumerateObject().ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal);
                return leftProperties.Count == rightProperties.Count
                    && leftProperties.All(entry => rightProperties.TryGetValue(entry.Key, out JsonElement value) && JsonEquals(entry.Value, value));
            case JsonValueKind.Array:
                JsonElement[] leftItems = left.EnumerateArray().ToArray(), rightItems = right.EnumerateArray().ToArray();
                return leftItems.Length == rightItems.Length && leftItems.Zip(rightItems).All(pair => JsonEquals(pair.First, pair.Second));
            case JsonValueKind.String:
                return left.GetString() == right.GetString();
            case JsonValueKind.Number:
                return left.GetRawText() == right.GetRawText();
            default:
                return true;
        }
    }

    /// <summary>Reads the enabled rule identifiers (declaration order) and the organize-imports action from the canonical configuration.</summary>
    private static (IReadOnlyList<string> Rules, bool OrganizeImports) DeriveFromCanonical(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        JsonElement root = document.RootElement;
        var rules = new List<string>();
        foreach (JsonProperty group in root.GetProperty("linter").GetProperty("rules").EnumerateObject())
        {
            // Scalar members (the preset) are not rule groups.
            if (group.Value.ValueKind != JsonValueKind.Object) { continue; }
            foreach (JsonProperty rule in group.Value.EnumerateObject())
            {
                if (LevelEnabled(rule.Value)) { rules.Add($"biome.{group.Name}.{rule.Name}"); }
            }
        }

        bool organize = root.GetProperty("assist").GetProperty("actions").GetProperty("source").TryGetProperty("organizeImports", out JsonElement action)
            && LevelEnabled(action);
        return (rules, organize);
    }

    /// <summary>A rule or action is enabled when its level (object form or scalar) is present and not "off".</summary>
    private static bool LevelEnabled(JsonElement configuration)
    {
        JsonElement level = configuration.ValueKind == JsonValueKind.Object && configuration.TryGetProperty("level", out JsonElement value) ? value : configuration;
        return level.ValueKind == JsonValueKind.String && level.GetString() is { } text && text != "off";
    }

    private static string LoadCanonical()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("biome.json")
            ?? throw new InvalidOperationException("The canonical Biome policy resource is missing from the Autoformat core assembly.");
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
