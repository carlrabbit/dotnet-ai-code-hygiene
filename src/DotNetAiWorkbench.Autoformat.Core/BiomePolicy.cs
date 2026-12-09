using System.Reflection;
using System.Text;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The Biome opt-in contract. The repository root is opted in by the presence of one root configuration file, biome.json or biome.jsonc. The
/// embedded canonical biome.json is an opinionated initial template that explicit init writes only when no root configuration exists; an existing
/// configuration is the project's own and is never read, validated, repaired or rewritten. Eligibility, ignore handling, nested configuration and
/// size limits belong to the native executable.
/// </summary>
public static class BiomePolicy
{
    /// <summary>The single exact Biome version the first slice supports (its fixture version); patches 10 and later are supported.</summary>
    public const string FixtureVersion = "2.6.10";
    public const string ConfigFileName = "biome.json";
    public const string JsoncConfigFileName = "biome.jsonc";
    public const string PackageName = "@biomejs/biome";
    public const string InstallInstruction = "bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10";

    private static readonly Lazy<string> canonical = new(LoadCanonical);

    /// <summary>
    /// The embedded template text that explicit init writes when no root configuration exists: the embedded resource with every line break
    /// converted to the platform-native newline (CRLF on Windows, LF elsewhere). The template's own formatter lineEnding is auto.
    /// </summary>
    public static string CanonicalText => canonical.Value;

    /// <summary>The supported source extensions. Matching is case-insensitive; no other extension is inferred from a language name.</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } =
        [".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".mts", ".cts", ".json", ".jsonc", ".css", ".scss", ".html", ".md", ".yaml", ".yml"];

    private static readonly HashSet<string> ExcludedSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", "dist", "build", "coverage", "artifacts", "vendor", "vendors", "third_party", "third-party",
        ".guide", ".execution", ".guide-sync", ".review", ".agenttrace", ".hygiene"
    };

    private static readonly HashSet<string> ExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bun.lock", "bun.lockb", "package-lock.json", "npm-shrinkwrap.json", "yarn.lock", "pnpm-lock.yaml", "composer.lock", "biome.json", "biome.jsonc"
    };

    /// <summary>The root opt-in state, from the presence of the root configuration files.</summary>
    public enum AdoptionState
    {
        /// <summary>Neither root configuration exists.</summary>
        Absent,

        /// <summary>Exactly one root configuration (biome.json or biome.jsonc) exists; whatever its content, the project owns it.</summary>
        Adopted,

        /// <summary>Both root configurations exist: the ambiguous root is refused and never chosen or overwritten.</summary>
        Conflict
    }

    /// <summary>What an explicit initialization did to the root configuration.</summary>
    public enum BiomeInitState
    {
        /// <summary>The embedded template was created (no prior root configuration).</summary>
        Created,

        /// <summary>A root configuration already exists and is byte-preserved.</summary>
        Ready
    }

    /// <summary>The result of an explicit initialization.</summary>
    public sealed record BiomeInitOutcome(BiomeInitState State)
    {
        /// <summary>Whether the root biome.json was written.</summary>
        public bool Changed => State is BiomeInitState.Created;

        /// <summary>The user-facing status word used by the command.</summary>
        public string Status => State switch
        {
            BiomeInitState.Created => "initialized",
            _ => "ready",
        };
    }

    /// <summary>Reads the root opt-in state from presence alone. No file content is read.</summary>
    public static AdoptionState Classify(string root)
    {
        bool hasJson = File.Exists(Path.Combine(root, ConfigFileName)), hasJsonc = File.Exists(Path.Combine(root, JsoncConfigFileName));
        return (hasJson, hasJsonc) switch
        {
            (true, true) => AdoptionState.Conflict,
            (false, false) => AdoptionState.Absent,
            _ => AdoptionState.Adopted,
        };
    }

    /// <summary>
    /// Explicit opt-in initialization: creates the embedded template when no root configuration exists, returns Ready for one existing root
    /// configuration without reading or changing it, and refuses both root files without mutation. It never invokes Biome, installs anything or
    /// evaluates a project.
    /// </summary>
    public static bool Initialize(string root) => InitializeWithOutcome(root).Changed;

    /// <summary>
    /// The explicit initialization with its outcome. It never invokes Biome. The template is published without replacement: a uniquely named
    /// same-directory temporary file is written, both root names are rechecked immediately before a non-overwriting move, and the temporary is
    /// removed on every path. A directory or reparse point at a root name is refused, never followed or overwritten.
    /// </summary>
    public static BiomeInitOutcome InitializeWithOutcome(string root, Action? beforePublish = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string json = Path.Combine(root, ConfigFileName);
        string jsonc = Path.Combine(root, JsoncConfigFileName);
        foreach (string target in new[] { json, jsonc })
        {
            if (Directory.Exists(target)) { throw Refusal($"{Path.GetFileName(target)} is a directory; no changes were made"); }
            if (AutoformatGit.ReachesReparsePoint(root, target)) { throw Refusal($"{Path.GetFileName(target)} is a symbolic link or junction and is not followed; no changes were made"); }
        }

        switch (Classify(root))
        {
            case AdoptionState.Conflict:
                throw Refusal("both a root biome.json and a biome.jsonc exist; keep only one root configuration");
            case AdoptionState.Adopted:
                return new BiomeInitOutcome(BiomeInitState.Ready);
        }

        string temporary = json + ".autoformat-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(new UTF8Encoding(false).GetBytes(CanonicalText));
                stream.Flush(true);
            }

            beforePublish?.Invoke();
            if (File.Exists(json) || File.Exists(jsonc))
            {
                throw Refusal("a root Biome configuration was created concurrently; no changes were written");
            }

            // File.Move without overwrite fails when the target appears after the recheck, so a concurrent file is never replaced.
            try { File.Move(temporary, json); }
            catch (IOException) when (File.Exists(json) || File.Exists(jsonc))
            {
                throw Refusal("a root Biome configuration was created concurrently; no changes were written");
            }
        }
        finally
        {
            if (File.Exists(temporary)) { File.Delete(temporary); }
        }

        return new BiomeInitOutcome(BiomeInitState.Created);
    }

    /// <summary>Throws the actionable opt-in message unless the root has exactly one root configuration.</summary>
    public static void RequireAdopted(string root)
    {
        AdoptionState state = Classify(root);
        if (state == AdoptionState.Adopted) { return; }
        string reason = state == AdoptionState.Conflict
            ? "both a root biome.json and a biome.jsonc exist; keep only one root configuration"
            : "the repository has no root biome.json or biome.jsonc";
        throw new ProductException($"Biome is not adopted for a Biome target selection: {reason}. Run `dotnet autoformat init --biome` to create the initial template, or keep the one root configuration you already have, then commit the result. No changes were made.");
    }

    /// <summary>Whether a repository-relative path is a Biome source candidate by extension, ignoring exclusions.</summary>
    public static bool HasSupportedExtension(string relativePath)
    {
        string extension = Path.GetExtension(relativePath);
        return SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The fixed Workbench exclusions over repository-relative, forward-slash paths: pruned directories, lockfiles, configuration files, minified and
    /// generated bundles, and the planning seeds. These bound authorized mutation; project patterns may narrow the native selection but never widen it.
    /// The caller has already applied tracked-entry rules.
    /// </summary>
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

    private static ProductException Refusal(string reason) =>
        new($"Biome cannot be opted in by init --biome: {reason}. Keep one root configuration, then rerun init --biome. No changes were made.");

    private static string LoadCanonical()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("biome.json")
            ?? throw new InvalidOperationException("The canonical Biome policy resource is missing from the Autoformat core assembly.");
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        // The resource is normalized to LF in source; ordinary generated text uses the platform-native newline.
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", Environment.NewLine, StringComparison.Ordinal);
    }
}
