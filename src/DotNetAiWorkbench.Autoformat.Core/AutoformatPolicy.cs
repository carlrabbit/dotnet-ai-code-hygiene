namespace DotNetAiWorkbench.Autoformat.Core;

using DotNetAiWorkbench.ExecutionMetrics;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

/// <summary>The owner of Autoformat's fixed mechanical EditorConfig policy.</summary>
public static class AutoformatPolicy
{
    public const string StartMarker = "# autoformat profile:begin";
    public const string EndMarker = "# autoformat profile:end";

    /// <summary>The SDK style diagnostics applied by normalize. IDE0004 and IDE0005 are retired and never selected.</summary>
    public static IReadOnlyList<string> ApprovedDiagnostics => AutoformatPortfolio.SdkDiagnosticIds;

    /// <summary>
    /// The original revision of the managed block, including the two severities retired by M0040 (IDE0005 and IDE0004).
    /// It is recognized only so that existing blocks can be migrated; it is never written again.
    /// </summary>
    private static readonly (string Key, string Value)[] OriginalRevisionOptions =
    [
        ("indent_style", "space"), ("indent_size", "4"), ("dotnet_sort_system_directives_first", "true"),
        ("dotnet_separate_import_directive_groups", "false"), ("csharp_prefer_braces", "true"),
        ("csharp_preferred_modifier_order", "public,private,protected,internal,file,static,extern,new,virtual,abstract,sealed,override,readonly,unsafe,required,volatile,async"),
        ("dotnet_style_require_accessibility_modifiers", "always"), ("csharp_style_implicit_object_creation_when_type_is_apparent", "true"),
        ("csharp_prefer_simple_default_expression", "true"), ("dotnet_style_coalesce_expression", "true"),
        ("dotnet_style_prefer_inferred_tuple_names", "true"), ("dotnet_style_prefer_inferred_anonymous_type_member_names", "true"),
        ("dotnet_diagnostic.IDE0005.severity", "warning"), ("dotnet_diagnostic.IDE0004.severity", "warning"),
        ("dotnet_diagnostic.IDE0011.severity", "error"), ("dotnet_diagnostic.IDE0034.severity", "warning"),
        ("dotnet_diagnostic.IDE0036.severity", "warning"), ("dotnet_diagnostic.IDE0040.severity", "error"),
        ("dotnet_diagnostic.IDE0037.severity", "warning"), ("dotnet_diagnostic.IDE0090.severity", "warning")
    ];

    /// <summary>The layout keys added by the M0034 revision.</summary>
    private static readonly (string Key, string Value)[] LayoutOptions =
    [
        ("csharp_preserve_single_line_statements", "false"), ("csharp_preserve_single_line_blocks", "false"),
        ("csharp_new_line_before_members_in_anonymous_types", "true")
    ];

    /// <summary>The M0034 expanded revision: the original revision plus the layout keys. Also recognized for migration only.</summary>
    private static readonly (string Key, string Value)[] ExpandedRevisionOptions = OriginalRevisionOptions.Concat(LayoutOptions).ToArray();

    /// <summary>The owned severities retired by M0040. They are removed from a historical block during migration only.</summary>
    private static readonly string[] RetiredKeys = ["dotnet_diagnostic.IDE0005.severity", "dotnet_diagnostic.IDE0004.severity"];

    /// <summary>The complete current fixed policy: the original revision without the retired severities, plus the layout keys.</summary>
    public static IReadOnlyList<(string Key, string Value)> MechanicalOptions { get; } = OriginalRevisionOptions
        .Where(option => !RetiredKeys.Contains(option.Key, StringComparer.Ordinal))
        .Concat(LayoutOptions)
        .ToArray();

    /// <summary>The outcome of establishing the managed policy block.</summary>
    public enum PolicyInitialization
    {
        /// <summary>The current exact block already exists; nothing was written.</summary>
        Ready,
        /// <summary>No managed block existed; the current block was appended.</summary>
        Created,
        /// <summary>A recognized historical managed block was migrated to the current fixed settings.</summary>
        Upgraded
    }

    /// <summary>Number of project-aware target discovery/effective-policy evaluations performed in this process (test-visible seam).</summary>
    internal static int ProjectAwareEvaluationCount;

    public static string BuildEditorConfigBlock(string start, string end) => BuildEditorConfigBlock(start, end, MechanicalOptions);

    private static string BuildEditorConfigBlock(string start, string end, IEnumerable<(string Key, string Value)> options) => string.Join("\n",
        new[] { start, "[*.cs]" }.Concat(options.Select(option => option.Key + " = " + option.Value)).Append(end));

    /// <summary>Ensures the single mechanical policy block exists without rewriting unrelated user content.</summary>
    public static bool EnsureInitialized(string root) => EnsureInitialized(root, null);

    public static bool EnsureInitialized(string root, Action? beforeReplace) => Initialize(root, beforeReplace) != PolicyInitialization.Ready;

    /// <summary>Creates, migrates or validates the managed block with one project-aware effective-policy evaluation of the prospective content.</summary>
    public static PolicyInitialization Initialize(string root, Action? beforeReplace = null)
    {
        root = Path.GetFullPath(root);
        string path = Path.Combine(root, ".editorconfig");
        bool existed = File.Exists(path);
        byte[] original = existed ? File.ReadAllBytes(path) : [];
        string text = new System.Text.UTF8Encoding(false, true).GetString(original);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string currentBlock = BuildEditorConfigBlock(StartMarker, EndMarker);
        PolicyInitialization outcome;
        string next;
        if (text.Contains(StartMarker, StringComparison.Ordinal) || text.Contains(EndMarker, StringComparison.Ordinal))
        {
            int start = text.IndexOf(StartMarker, StringComparison.Ordinal), end = text.IndexOf(EndMarker, StringComparison.Ordinal);
            if (start < 0 || end < start || start != text.LastIndexOf(StartMarker, StringComparison.Ordinal) || end != text.LastIndexOf(EndMarker, StringComparison.Ordinal))
            {
                throw new ProductException("Malformed or duplicate Autoformat policy markers; repair .editorconfig before initialization.");
            }

            int blockEnd = end + EndMarker.Length;
            string block = text[start..blockEnd].Replace("\r\n", "\n", StringComparison.Ordinal);
            switch (ClassifyManagedBlock(block))
            {
                case ManagedBlockState.Current:
                    ValidateEffectiveMechanicalSettings(root, null, null);
                    return PolicyInitialization.Ready;
                case ManagedBlockState.Historical:
                    break;
                default:
                    throw new ProductException("Unsupported managed Autoformat policy block: it is neither the exact current nor a recognized previous fixed block, so its owned keys are ambiguous. Repair .editorconfig manually or remove the block before initialization.");
            }

            // Migration keeps the block's existing lines and order. It removes only the two owned severities retired by M0040
            // and appends only the current owned keys that the historical revision lacks.
            List<string> lines = block.Split('\n').Where(line => !IsRetiredLine(line)).ToList();
            int closing = lines.Count - 1;
            foreach ((string key, string value) in MechanicalOptions.Where(option => !lines.Any(line => LineKey(line) == option.Key)))
            {
                lines.Insert(closing++, key + " = " + value);
            }

            next = text[..start] + string.Join(newline, lines) + text[blockEnd..];
            outcome = PolicyInitialization.Upgraded;
        }
        else
        {
            string separator = text.Length == 0 || text.EndsWith("\n", StringComparison.Ordinal) ? "" : newline;
            // A newly created root EditorConfig carries the parent-inheritance cutoff in its preamble; existing user content keeps its own root setting.
            string block = ((text.Length == 0 ? "root = true\n" : "") + currentBlock).Replace("\n", newline, StringComparison.Ordinal);
            next = text + separator + (separator.Length == 0 && text.Length > 0 ? newline : "") + block + newline;
            outcome = PolicyInitialization.Created;
        }

        // The prospective content is validated against applicable effective settings before any byte is published.
        ValidateEffectiveMechanicalSettings(root, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [path] = next });
        if (File.Exists(path) != existed || (existed && !original.AsSpan().SequenceEqual(File.ReadAllBytes(path))))
        {
            throw new ProductException(".editorconfig changed concurrently during Autoformat initialization; no changes were written.");
        }

        byte[] encoded = new System.Text.UTF8Encoding(false).GetBytes(next);
        string temporary = path + ".autoformat-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(encoded); stream.Flush(true); }
            beforeReplace?.Invoke();
            if (File.Exists(path) != existed || (existed && !original.AsSpan().SequenceEqual(File.ReadAllBytes(path))))
            {
                throw new ProductException(".editorconfig changed concurrently during Autoformat initialization; no changes were written.");
            }

            if (File.Exists(path))
            {
                File.Replace(temporary, path, null);
            }
            else
            {
                File.Move(temporary, path);
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

        return outcome;
    }

    /// <summary>
    /// Standalone format and normalize require the exact current managed block and never migrate it implicitly. A recognized
    /// historical block, a missing block and an unsupported block each produce an actionable message.
    /// </summary>
    public static void RequireCurrentManagedBlock(string root)
    {
        string path = Path.Combine(Path.GetFullPath(root), ".editorconfig");
        string text = File.Exists(path) ? File.ReadAllText(path) : "";
        int start = text.IndexOf(StartMarker, StringComparison.Ordinal), end = text.IndexOf(EndMarker, StringComparison.Ordinal);
        if (start < 0 || end < start)
        {
            throw new ProductException("No supported SDK formatting policy is initialized. Run 'dotnet autoformat init' first.");
        }

        string block = text[start..(end + EndMarker.Length)].Replace("\r\n", "\n", StringComparison.Ordinal);
        bool duplicated = start != text.LastIndexOf(StartMarker, StringComparison.Ordinal) || end != text.LastIndexOf(EndMarker, StringComparison.Ordinal);
        switch (duplicated ? ManagedBlockState.Unsupported : ClassifyManagedBlock(block))
        {
            case ManagedBlockState.Current:
                return;
            case ManagedBlockState.Historical:
                throw new ProductException("The managed Autoformat policy is a previous revision. Run 'dotnet autoformat init' to migrate it, commit the .editorconfig change, then rerun this command.");
            default:
                throw new ProductException("The managed Autoformat policy block is unsupported or has drifted. Repair .editorconfig or run 'dotnet autoformat init' before formatting.");
        }
    }

    private enum ManagedBlockState
    {
        /// <summary>Exactly the current fixed settings.</summary>
        Current,
        /// <summary>Exactly the original or the M0034 expanded revision; migratable by explicit initialization.</summary>
        Historical,
        Unsupported
    }

    /// <summary>Classifies a managed block by its owned keys and values, independent of line order. Duplicate keys,
    /// unknown owned keys, comments, missing keys or a conflicting value make the block unsupported.</summary>
    private static ManagedBlockState ClassifyManagedBlock(string block)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        int sections = 0;
        foreach (string raw in block.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line == StartMarker || line == EndMarker)
            {
                continue;
            }

            if (line == "[*.cs]")
            {
                sections++;
                continue;
            }

            int equals = line.IndexOf('=');
            if (equals <= 0 || !values.TryAdd(line[..equals].Trim(), line[(equals + 1)..].Trim()))
            {
                return ManagedBlockState.Unsupported;
            }
        }

        if (sections != 1)
        {
            return ManagedBlockState.Unsupported;
        }

        if (MatchesExactly(values, MechanicalOptions))
        {
            return ManagedBlockState.Current;
        }

        return MatchesExactly(values, OriginalRevisionOptions) || MatchesExactly(values, ExpandedRevisionOptions)
            ? ManagedBlockState.Historical
            : ManagedBlockState.Unsupported;
    }

    private static bool MatchesExactly(Dictionary<string, string> values, IReadOnlyList<(string Key, string Value)> expected) =>
        values.Count == expected.Count && expected.All(option => values.TryGetValue(option.Key, out string? actual) && actual == option.Value);

    private static string LineKey(string line)
    {
        int equals = line.IndexOf('=');
        return equals <= 0 ? "" : line[..equals].Trim();
    }

    private static bool IsRetiredLine(string line) => RetiredKeys.Contains(LineKey(line), StringComparer.Ordinal);

    public static void ValidateEffectiveMechanicalSettings(string root) => ValidateEffectiveMechanicalSettings(root, null, null);

    /// <summary>Command-scoped policy validation: its project acquisition is recorded under the given span.</summary>
    public static void ValidateEffectiveMechanicalSettings(string root, ExecutionScope scope) => ValidateEffectiveMechanicalSettings(root, null, scope);

    private static void ValidateEffectiveMechanicalSettings(string root, IReadOnlyDictionary<string, string>? prospective, ExecutionScope? scope = null)
    {
        ThrowOnFindings(AnalyzeEffectiveMechanicalSettings(root, prospective, scope));
    }

    /// <summary>
    /// Effective validation of the selected eligible sources only (standalone mutation). Each source's applicable configuration
    /// chain is read from the filesystem, so unrelated unselected sources are not evaluated.
    /// </summary>
    internal static void ValidateSelectedMechanicalSettings(RepositorySession session, IEnumerable<string> sources)
    {
        var findings = new List<(string Path, string Key, string? Actual)>();
        foreach (string source in sources)
        {
            IReadOnlyDictionary<string, string> values = EffectiveOptions(source, null);
            foreach (var option in MechanicalOptions)
            {
                values.TryGetValue(option.Key, out string? actual);
                if (actual is null || !actual.Split(':', 2)[0].Trim().Equals(option.Value, StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add((session.Relative(source), option.Key, actual));
                }
            }
        }

        ThrowOnFindings(findings);
    }

    private static void ThrowOnFindings(IReadOnlyList<(string Path, string Key, string? Actual)> findings)
    {
        foreach (var finding in findings)
        {
            // A missing mandatory setting is as fatal as a conflicting one: an applicable root = true boundary can stop inheritance.
            if (finding.Actual is null)
            {
                throw new ProductException($"Missing effective mechanical setting '{finding.Key}' for '{finding.Path}'. The applicable configuration does not inherit the managed policy; add the setting or remove the blocking override before Autoformat.");
            }

            throw new ProductException($"Effective mechanical setting conflict for '{finding.Key}' on '{finding.Path}': '{finding.Actual}'. Resolve this applicable override before Autoformat.");
        }
    }

    public static IReadOnlyList<(string Path, string Key, string? Actual)> AnalyzeEffectiveMechanicalSettings(string root) => AnalyzeEffectiveMechanicalSettings(root, null);

    private static IReadOnlyList<(string Path, string Key, string? Actual)> AnalyzeEffectiveMechanicalSettings(string root, IReadOnlyDictionary<string, string>? prospective, ExecutionScope? scope = null)
    {
        string fullRoot = Path.GetFullPath(root);
        using var session = new RepositorySession(fullRoot, scope);
        return AnalyzeEffectiveMechanicalSettings(session, prospective);
    }

    /// <summary>Whole-repository effective validation over an existing session: explicit initialization only.</summary>
    private static IReadOnlyList<(string Path, string Key, string? Actual)> AnalyzeEffectiveMechanicalSettings(RepositorySession session, IReadOnlyDictionary<string, string>? prospective)
    {
        ProjectAwareEvaluationCount++;
        var findings = new List<(string Path, string Key, string? Actual)>();
        string[] targets = session.ResolveTargets([]);
        Dictionary<string, (Project Project, Document Document)> eligible = session.AssignTargets(targets, []);
        foreach (var (source, assignment) in eligible)
        {
            IReadOnlyDictionary<string, string> values = EffectiveOptions(source, prospective);
            foreach (var option in MechanicalOptions)
            {
                values.TryGetValue(option.Key, out string? actual);
                if (actual is null || !actual.Split(':', 2)[0].Trim().Equals(option.Value, StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add((session.Relative(source), option.Key, actual));
                }
            }
        }
        return findings;
    }

    private static IReadOnlyDictionary<string, string> EffectiveOptions(string source, IReadOnlyDictionary<string, string>? prospective)
    {
        string directory = Path.GetDirectoryName(source)!;
        var chain = new List<string>();
        for (string? current = directory; current is not null; current = Directory.GetParent(current)?.FullName)
        {
            string config = Path.Combine(current, ".editorconfig");
            if (ConfigExists(config, prospective))
            {
                chain.Add(config);
                if (ConfigLines(config, prospective).Any(line => line.Trim().Equals("root=true", StringComparison.OrdinalIgnoreCase) || line.Trim().Equals("root = true", StringComparison.OrdinalIgnoreCase)))
                {
                    break;
                }
            }
        }
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string config in chain.AsEnumerable().Reverse())
        {
            string section = "*";
            string relative = Path.GetRelativePath(Path.GetDirectoryName(config)!, source).Replace('\\', '/');
            foreach (string raw in ConfigLines(config, prospective))
            {
                string line = raw.Trim();
                if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].Trim(); continue; }
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                {
                    continue;
                }

                int equals = line.IndexOf('=');
                if (equals <= 0 || (section != "*" && !MatchesEditorConfig(section, relative)))
                {
                    continue;
                }

                string key = line[..equals].Trim();
                if (MechanicalOptions.Any(option => option.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
                {
                    values[key] = line[(equals + 1)..].Trim();
                }
            }
        }
        return values;
    }

    private static bool ConfigExists(string config, IReadOnlyDictionary<string, string>? prospective) =>
        prospective is not null && prospective.ContainsKey(Path.GetFullPath(config)) || File.Exists(config);

    private static IEnumerable<string> ConfigLines(string config, IReadOnlyDictionary<string, string>? prospective)
    {
        if (prospective is not null && prospective.TryGetValue(Path.GetFullPath(config), out string? text))
        {
            return text.Split('\n').Select(line => line.TrimEnd('\r'));
        }

        return File.ReadLines(config);
    }

    private static bool MatchesEditorConfig(string pattern, string relativePath)
    {
        string candidate = pattern.Contains('/') ? relativePath : Path.GetFileName(relativePath);
        string glob = Regex.Escape(pattern.Replace('\\', '/'))
            .Replace("\\*\\*/", "(?:.*/)?", StringComparison.Ordinal)
            .Replace("\\*", "[^/]*", StringComparison.Ordinal)
            .Replace("\\?", "[^/]", StringComparison.Ordinal);
        glob = Regex.Replace(glob, @"\\\{([^}]+)\\\}", match => "(?:" + string.Join('|', match.Groups[1].Value.Split(',')) + ")");
        return Regex.IsMatch(candidate, "^" + glob + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
