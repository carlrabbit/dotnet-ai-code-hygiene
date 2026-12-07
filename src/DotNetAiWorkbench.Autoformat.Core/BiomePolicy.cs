using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The opt-in Biome adoption contract: one embedded canonical root biome.json owned by Workbench, the consumer-owned root `files.includes`
/// negative exclusions (preserved across explicit adoption and repair), structural equality for adoption, the fixed extension and exclusion
/// selection rules, and the nested-configuration conflict check. Adoption never merges configurations and never widens selection.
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

        /// <summary>
        /// Exactly one root biome.json whose Workbench-owned settings equal the canonical policy and whose root file exclusions (if any) are valid
        /// negative patterns after the canonical positive scope.
        /// </summary>
        Adopted,

        /// <summary>A different root biome.json, a biome.jsonc, both, or an unsupported selection: not the canonical policy.</summary>
        Conflict
    }

    /// <summary>What an explicit initialization did to the root configuration.</summary>
    public enum BiomeInitState
    {
        /// <summary>The canonical policy was created (no prior root configuration).</summary>
        Created,

        /// <summary>The root configuration was already adopted and is byte-preserved.</summary>
        Ready,

        /// <summary>Workbench-owned settings were replaced with the canonical policy; the consumer's root exclusions were preserved.</summary>
        Repaired,

        /// <summary>A legacy Biome 1.x configuration was migrated by the installed Biome; its root exclusions were preserved.</summary>
        Migrated
    }

    /// <summary>The result of an explicit initialization: the state reached and the number of consumer exclusions preserved in the root.</summary>
    public sealed record BiomeInitOutcome(BiomeInitState State, int PreservedExclusions)
    {
        /// <summary>Whether the root biome.json was written.</summary>
        public bool Changed => State is not BiomeInitState.Ready;

        /// <summary>The user-facing status word used by the command.</summary>
        public string Status => State switch
        {
            BiomeInitState.Created => "initialized",
            BiomeInitState.Ready => "ready",
            BiomeInitState.Repaired => "repaired",
            _ => "migrated",
        };
    }

    /// <summary>Reads the adoption state. Structural equality ignores object property order and whitespace; array order is significant.</summary>
    public static AdoptionState Classify(string root) => BiomeRootPolicy.Load(root).State;

    /// <summary>
    /// Explicit opt-in initialization: creates the canonical root biome.json when no root configuration exists, leaves an adopted one byte-preserved,
    /// repairs Workbench-owned settings while preserving the consumer's root exclusions, migrates a legacy configuration through the installed
    /// Biome, and refuses anything unsupported without mutation. Creates no .editorconfig and evaluates no project.
    /// </summary>
    public static bool Initialize(string root) => InitializeWithOutcome(root, null).Changed;

    /// <summary>The explicit initialization with its outcome; the legacy migration records its native invocation in <paramref name="scope"/>.</summary>
    public static BiomeInitOutcome InitializeWithOutcome(string root, ExecutionScope? scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string json = Path.Combine(root, ConfigFileName);
        string jsonc = Path.Combine(root, JsoncConfigFileName);
        if (!File.Exists(json) && !File.Exists(jsonc))
        {
            WriteUtf8(json, CanonicalText);
            return new BiomeInitOutcome(BiomeInitState.Created, 0);
        }

        if (File.Exists(jsonc))
        {
            throw Refusal(File.Exists(json)
                ? "both a root biome.json and a biome.jsonc exist; keep only one root configuration"
                : "a root biome.jsonc exists; remove it so that the root biome.json is the only configuration");
        }

        string text = File.ReadAllText(json);
        if (BiomeRootPolicy.IsLegacy(text))
        {
            return MigrateLegacy(root, text, scope ?? ExecutionInvocation.Disabled.Root);
        }

        RootReading reading = RootReading.Read(text);
        if (reading.Refusal is not null) { throw Refusal(reading.Refusal); }
        if (reading.Invalid is not null) { throw Refusal(reading.Invalid); }
        if (reading.CanonicalPositives && reading.OwnedEqual)
        {
            return new BiomeInitOutcome(BiomeInitState.Ready, reading.Negatives.Count);
        }

        WriteRepaired(json, reading.Negatives);
        return new BiomeInitOutcome(BiomeInitState.Repaired, reading.Negatives.Count);
    }

    /// <summary>Throws the actionable reconciliation message unless the root is adopted with the canonical policy.</summary>
    public static void RequireAdopted(string root) => BiomeRootPolicy.Load(root).RequireAdopted("a Biome target selection");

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

    /// <summary>
    /// The canonical root text with the consumer's negative patterns appended to the positive scope, in their original order and spelling. With no
    /// patterns this is exactly the embedded canonical policy.
    /// </summary>
    internal static string Render(IReadOnlyList<string> negatives)
    {
        if (negatives.Count == 0) { return CanonicalText; }
        const string Marker = "\n        ],\n        \"ignoreUnknown\"";
        string text = CanonicalText;
        int index = text.IndexOf(Marker, StringComparison.Ordinal);
        if (index < 0 || text.IndexOf(Marker, index + 1, StringComparison.Ordinal) >= 0)
        {
            throw new InvalidOperationException("The canonical Biome policy no longer has the single files.includes boundary that exclusion rendering requires.");
        }

        var builder = new StringBuilder(text.Length + negatives.Sum(negative => negative.Length + 24));
        builder.Append(text, 0, index);
        foreach (string negative in negatives)
        {
            builder.Append(",\n            ").Append(JsonSerializer.Serialize(negative, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }

        builder.Append(text, index, text.Length - index);
        return builder.ToString();
    }

    /// <summary>The Workbench-owned exclusion of the canonical positive scope: the positive `files.includes` sequence of the canonical policy.</summary>
    internal static IReadOnlyList<string> CanonicalPositives { get; } = ReadCanonicalPositives();

    private static IReadOnlyList<string> ReadCanonicalPositives()
    {
        using JsonDocument document = JsonDocument.Parse(canonical.Value);
        return document.RootElement.GetProperty("files").GetProperty("includes").EnumerateArray().Select(item => item.GetString()!).ToArray();
    }

    private static ProductException Refusal(string reason) =>
        new($"Biome cannot be adopted by init --biome: {reason}. Reconcile it manually, keeping the root file exclusions as explicit negative patterns after the canonical positive scope, then rerun init --biome. No changes were made.");

    private static ProductException Migration(string reason) => new($"Legacy Biome migration refused: {reason}. Reconcile the root exclusions manually, then rerun init --biome. No changes were made.");

    private static BiomeInitOutcome MigrateLegacy(string root, string legacyText, ExecutionScope scope)
    {
        string reason = BiomeRootPolicy.LegacyShapeRefusal(legacyText);
        if (reason is not null) { throw Migration(reason); }
        BiomeTool tool = BiomeToolchain.Resolve(root);
        string migrated = BiomeLegacyMigration.Migrate(tool, legacyText, scope);
        RootReading reading = RootReading.Read(migrated);
        if (reading.Refusal is not null) { throw Migration($"the native migration produced an unsupported selection ({reading.Refusal})"); }
        if (reading.Invalid is not null) { throw Migration($"the native migration produced an unsupported exclusion ({reading.Invalid})"); }
        WriteRepaired(Path.Combine(root, ConfigFileName), reading.Negatives);
        return new BiomeInitOutcome(BiomeInitState.Migrated, reading.Negatives.Count);
    }

    /// <summary>Writes the canonical text with the preserved exclusions, after proving the complete result is adopted with exactly those exclusions.</summary>
    private static void WriteRepaired(string path, IReadOnlyList<string> negatives)
    {
        string rendered = Render(negatives);
        RootReading proof = RootReading.Read(rendered);
        if (proof.Refusal is not null || proof.Invalid is not null || !proof.CanonicalPositives || !proof.OwnedEqual || !proof.Negatives.SequenceEqual(negatives))
        {
            throw new InvalidOperationException("Internal error: the rendered Biome policy does not preserve the consumer exclusions. No changes were made.");
        }

        WriteUtf8(path, rendered);
    }

    private static void WriteUtf8(string path, string text) => File.WriteAllText(path, text, new UTF8Encoding(false));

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

    /// <summary>The adoption decision of one invocation: the state, the consumer exclusions (adopted only) and the refusal reason (otherwise).</summary>
    internal sealed record BiomeRootPolicy(AdoptionState State, BiomeExclusions Exclusions, string Reason)
    {
        /// <summary>Reads the root configuration once and classifies it. An adopted policy with an invalid exclusion fails here with the exclusion's message.</summary>
        internal static BiomeRootPolicy Load(string root)
        {
            string json = Path.Combine(root, ConfigFileName);
            string jsonc = Path.Combine(root, JsoncConfigFileName);
            bool hasJson = File.Exists(json), hasJsonc = File.Exists(jsonc);
            if (!hasJson && !hasJsonc) { return NotAdopted("the repository has no root biome.json", AdoptionState.Absent); }
            if (hasJsonc)
            {
                return NotAdopted(hasJson
                    ? "both a root biome.json and a biome.jsonc exist"
                    : "a root biome.jsonc exists", AdoptionState.Conflict);
            }

            string text = File.ReadAllText(json);
            if (IsLegacy(text))
            {
                return NotAdopted("the root biome.json is a legacy Biome 1.x configuration; `init --biome` migrates it with the installed Biome and preserves its root exclusions", AdoptionState.Conflict);
            }

            RootReading reading = RootReading.Read(text);
            if (reading.Refusal is not null) { return NotAdopted(reading.Refusal, AdoptionState.Conflict); }
            if (reading.Invalid is not null && reading.CanonicalPositives && reading.OwnedEqual)
            {
                // The policy is otherwise adopted: an unsupported exclusion must be reported, never treated as absence or as a silent skip.
                throw new ProductException($"The adopted root Biome policy has an unsupported exclusion: {reading.Invalid}");
            }

            if (reading.Invalid is not null) { return NotAdopted(reading.Invalid, AdoptionState.Conflict); }
            if (!reading.CanonicalPositives)
            {
                return NotAdopted("the root biome.json positive file scope is not the canonical Autoformat scope", AdoptionState.Conflict);
            }

            if (!reading.OwnedEqual)
            {
                return NotAdopted("the root biome.json Workbench-owned settings differ from the canonical Autoformat policy", AdoptionState.Conflict);
            }

            return new BiomeRootPolicy(AdoptionState.Adopted, BiomeExclusions.Compile(reading.Negatives), string.Empty);
        }

        /// <summary>Whether a root biome.json uses Biome 1.x `files.include` or `files.ignore` (a legacy configuration).</summary>
        internal static bool IsLegacy(string text)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(text);
                return document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("files", out JsonElement files)
                    && files.ValueKind == JsonValueKind.Object
                    && (files.TryGetProperty("include", out _) || files.TryGetProperty("ignore", out _));
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <summary>The refusal for a legacy configuration whose inputs cannot be migrated safely, or null when the native migration may run.</summary>
        internal static string? LegacyShapeRefusal(string text)
        {
            using JsonDocument document = JsonDocument.Parse(text);
            JsonElement files = document.RootElement.GetProperty("files");
            if (files.TryGetProperty("include", out JsonElement include))
            {
                bool broad = include.ValueKind == JsonValueKind.Array && include.GetArrayLength() == 1 && include[0].ValueKind == JsonValueKind.String && include[0].GetString() == "**";
                if (!broad) { return "the legacy 'files.include' is restricted; only the broad \"**\" scope migrates safely"; }
            }

            if (files.TryGetProperty("ignore", out JsonElement ignore))
            {
                if (ignore.ValueKind != JsonValueKind.Array || ignore.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
                {
                    return "the legacy 'files.ignore' is not an array of strings";
                }
            }

            return null;
        }

        /// <summary>The actionable refusal for a non-adopted policy, naming the purpose and the reason.</summary>
        internal void RequireAdopted(string purpose)
        {
            if (State == AdoptionState.Adopted) { return; }
            throw new ProductException($"Biome is not adopted for {purpose}: {Reason}. Reconcile it manually if needed, run `dotnet autoformat init --biome` (it preserves the root file exclusions), and commit the result. No changes were made.");
        }

        private static BiomeRootPolicy NotAdopted(string reason, AdoptionState state) => new(state, BiomeExclusions.None, reason);
    }

    /// <summary>
    /// One root biome.json read into its selection facts. A Refusal is an unsupported configuration (malformed or duplicate JSON, an unsupported
    /// selection mechanism or positive scope); an Invalid message is one unsupported negative pattern; the flags describe the Workbench-owned part.
    /// </summary>
    private sealed record RootReading(string? Refusal, IReadOnlyList<string> Negatives, string? Invalid, bool CanonicalPositives, bool OwnedEqual)
    {
        /// <summary>The broad positive scopes that an adoption repair may replace with the canonical scope (native "everything" forms).</summary>
        private static readonly string[][] BroadScopes = [["**"], ["**/*"]];

        /// <summary>Reads and analyzes the complete text. Unsupported syntax is reported as data; no exception escapes for malformed input.</summary>
        internal static RootReading Read(string text)
        {
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(text);
            }
            catch (JsonException)
            {
                return Refused("the file is not valid JSON");
            }

            using (document)
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) { return Refused("the root value is not a JSON object"); }
                string? problem = SelectionProblem(root, "$");
                if (problem is not null) { return Refused(problem); }
                bool hasFiles = root.TryGetProperty("files", out JsonElement files);
                if (hasFiles && files.ValueKind != JsonValueKind.Object) { return Refused("'files' is not an object"); }

                var negatives = new List<string>();
                bool canonicalPositives = false;
                string? invalid = null;
                if (hasFiles && files.TryGetProperty("includes", out JsonElement includes))
                {
                    if (includes.ValueKind != JsonValueKind.Array) { return Refused("'files.includes' is not an array"); }
                    var entries = new List<string>();
                    foreach (JsonElement entry in includes.EnumerateArray())
                    {
                        if (entry.ValueKind != JsonValueKind.String) { return Refused("'files.includes' contains a non-string entry"); }
                        entries.Add(entry.GetString()!);
                    }

                    int first = entries.FindIndex(entry => entry.StartsWith('!'));
                    int positiveCount = first < 0 ? entries.Count : first;
                    var positives = entries.Take(positiveCount).ToArray();
                    if (entries.Skip(positiveCount).Any(entry => !entry.StartsWith('!')))
                    {
                        return Refused("a positive 'files.includes' pattern follows a negative pattern (re-inclusion is not supported)");
                    }

                    if (positives.SequenceEqual(BiomePolicy.CanonicalPositives)) { canonicalPositives = true; }
                    else if (!BroadScopes.Any(scope => positives.SequenceEqual(scope)))
                    {
                        return Refused("the positive 'files.includes' scope is restricted or differs from the canonical Autoformat scope (only the canonical scope, or '**' or '**/*' followed by negative patterns, is supported)");
                    }

                    foreach (string negative in entries.Skip(positiveCount))
                    {
                        negatives.Add(negative);
                        if (invalid is null)
                        {
                            try { BiomeGlob.Compile(negative); }
                            catch (ProductException error) { invalid = error.Message; }
                        }
                    }
                }

                return new RootReading(null, negatives, invalid, canonicalPositives, OwnedSettingsEqual(text));
            }
        }

        private static RootReading Refused(string reason) => new(reason, [], null, false, false);

        /// <summary>
        /// The Workbench-owned settings equal the canonical policy: every member except files.includes, compared structurally (property order and
        /// whitespace are irrelevant; array order is significant).
        /// </summary>
        private static bool OwnedSettingsEqual(string text)
        {
            JsonNode actual = JsonNode.Parse(text)!;
            JsonNode expected = JsonNode.Parse(CanonicalText)!;
            RemoveIncludes(actual);
            RemoveIncludes(expected);
            using JsonDocument left = JsonDocument.Parse(expected.ToJsonString());
            using JsonDocument right = JsonDocument.Parse(actual.ToJsonString());
            return JsonEquals(left.RootElement, right.RootElement);
        }

        private static void RemoveIncludes(JsonNode root)
        {
            if (root is JsonObject { } rootObject && rootObject["files"] is JsonObject files) { files.Remove("includes"); }
        }

        /// <summary>
        /// The first selection mechanism Workbench does not support, or a duplicate property, anywhere in the document. Canonical per-feature
        /// includes (the linter and assist scopes) are accepted only when they equal the canonical arrays.
        /// </summary>
        private static string? SelectionProblem(JsonElement element, string path)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    var names = new HashSet<string>(StringComparer.Ordinal);
                    foreach (JsonProperty property in element.EnumerateObject())
                    {
                        if (!names.Add(property.Name)) { return $"the JSON property '{property.Name}' is duplicated at '{path}'"; }
                        string child = path == "$" ? property.Name : path + "." + property.Name;
                        string? problem = PropertyProblem(property, child);
                        if (problem is not null) { return problem; }
                        problem = SelectionProblem(property.Value, child);
                        if (problem is not null) { return problem; }
                    }

                    return null;
                case JsonValueKind.Array:
                    int index = 0;
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        string? problem = SelectionProblem(item, path + "[" + index++ + "]");
                        if (problem is not null) { return problem; }
                    }

                    return null;
                default:
                    return null;
            }
        }

        private static string? PropertyProblem(JsonProperty property, string path)
        {
            switch (property.Name)
            {
                case "extends":
                case "overrides":
                    return $"'{path}' is a Biome selection mechanism that is not supported; remove it so the canonical root policy governs";
                case "ignore":
                case "include":
                case "experimentalScannerIgnores":
                    return $"'{path}' is an unsupported file selection mechanism; express root exclusions as negative 'files.includes' patterns";
                case "includes" when path is "files.includes":
                    return null;
                case "includes" when path is "linter.includes" or "assist.includes":
                    return JsonStrings(property.Value).SequenceEqual(CanonicalStrings(path))
                        ? null
                        : $"'{path}' differs from the canonical Autoformat scope and is a per-feature selection mechanism that is not supported";
                case "includes":
                    return $"'{path}' is a per-feature file selection mechanism that is not supported";
                case "vcs" when property.Value.ValueKind == JsonValueKind.Object:
                    if (property.Value.TryGetProperty("enabled", out JsonElement enabled) && enabled.ValueKind == JsonValueKind.True)
                    {
                        return "'vcs.enabled' is true; VCS ignore rules are a selection mechanism that is not supported";
                    }

                    if (property.Value.TryGetProperty("useIgnoreFile", out JsonElement useIgnoreFile) && useIgnoreFile.ValueKind == JsonValueKind.True)
                    {
                        return "'vcs.useIgnoreFile' is true; VCS ignore rules are a selection mechanism that is not supported";
                    }

                    return null;
                default:
                    return null;
            }
        }

        private static string[] JsonStrings(JsonElement array) =>
            array.ValueKind == JsonValueKind.Array ? array.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? item.GetString()! : "\u0000").ToArray() : [];

        private static string[] CanonicalStrings(string path)
        {
            using JsonDocument document = JsonDocument.Parse(CanonicalText);
            JsonElement value = document.RootElement;
            foreach (string segment in path.Split('.')) { value = value.GetProperty(segment); }
            return JsonStrings(value);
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
    }
}
