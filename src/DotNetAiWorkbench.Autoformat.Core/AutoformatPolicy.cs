namespace DotNetAiWorkbench.Autoformat.Core;

using DotNetAiWorkbench.ExecutionMetrics;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

/// <summary>The owner of Autoformat's fixed mechanical EditorConfig policy.</summary>
public static class AutoformatPolicy
{
    public const string StartMarker = "# autoformat profile:begin";
    public const string EndMarker = "# autoformat profile:end";
    public static IReadOnlyList<string> ApprovedDiagnostics { get; } = new[] { "IDE0005", "IDE0011", "IDE0036", "IDE0040", "IDE0090", "IDE0034", "IDE0004", "IDE0037" };

    /// <summary>The fixed options written by the first policy revision. Its exact block is upgraded in place.</summary>
    private static readonly (string Key, string Value)[] RevisionOneOptions =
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

    /// <summary>The complete current fixed policy. Layout settings make SDK expansion of compact statements, blocks and anonymous members deterministic.</summary>
    public static IReadOnlyList<(string Key, string Value)> MechanicalOptions { get; } = RevisionOneOptions.Concat(
    [
        ("csharp_preserve_single_line_statements", "false"), ("csharp_preserve_single_line_blocks", "false"),
        ("csharp_new_line_before_members_in_anonymous_types", "true")
    ]).ToArray();

    /// <summary>The outcome of establishing the managed policy block.</summary>
    public enum PolicyInitialization
    {
        /// <summary>The current exact block already exists; nothing was written.</summary>
        Ready,
        /// <summary>No managed block existed; the current block was appended.</summary>
        Created,
        /// <summary>The exact previous managed block was extended with the missing fixed keys.</summary>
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

    /// <summary>Creates, upgrades or validates the managed block with one project-aware effective-policy evaluation of the prospective content.</summary>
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
                    ValidateEffectiveMechanicalSettings(root, null);
                    return PolicyInitialization.Ready;
                case ManagedBlockState.Previous:
                    break;
                default:
                    throw new ProductException("Unsupported managed Autoformat policy block: it is neither the exact current nor the exact previous fixed block, so its owned keys are ambiguous. Repair .editorconfig manually or remove the block before initialization.");
            }

            // Keep the block's existing lines and order; append only the owned keys that the previous revision lacked.
            List<string> lines = block.Split('\n').ToList();
            int closing = lines.Count - 1;
            foreach ((string key, string value) in MechanicalOptions.Skip(RevisionOneOptions.Length))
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

    private enum ManagedBlockState
    {
        Current,
        Previous,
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

        if (values.Count == MechanicalOptions.Count && MechanicalOptions.All(option => values.TryGetValue(option.Key, out string? actual) && actual == option.Value))
        {
            return ManagedBlockState.Current;
        }

        return values.Count == RevisionOneOptions.Length && RevisionOneOptions.All(option => values.TryGetValue(option.Key, out string? actual) && actual == option.Value)
            ? ManagedBlockState.Previous
            : ManagedBlockState.Unsupported;
    }

    public static void ValidateEffectiveMechanicalSettings(string root) => ValidateEffectiveMechanicalSettings(root, null, null);

    /// <summary>Command-scoped policy validation: its project acquisition is recorded under the given span.</summary>
    public static void ValidateEffectiveMechanicalSettings(string root, ExecutionScope scope) => ValidateEffectiveMechanicalSettings(root, null, scope);

    private static void ValidateEffectiveMechanicalSettings(string root, IReadOnlyDictionary<string, string>? prospective, ExecutionScope? scope = null)
    {
        foreach (var finding in AnalyzeEffectiveMechanicalSettings(root, prospective, scope))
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

    /// <summary>Whole-repository effective validation over an existing command-scoped session (shared with the rewrite).</summary>
    internal static void ValidateEffectiveMechanicalSettings(RepositorySession session)
    {
        foreach (var finding in AnalyzeEffectiveMechanicalSettings(session, null))
        {
            if (finding.Actual is null)
            {
                throw new ProductException($"Missing effective mechanical setting '{finding.Key}' for '{finding.Path}'. The applicable configuration does not inherit the managed policy; add the setting or remove the blocking override before Autoformat.");
            }

            throw new ProductException($"Effective mechanical setting conflict for '{finding.Key}' on '{finding.Path}': '{finding.Actual}'. Resolve this applicable override before Autoformat.");
        }
    }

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
