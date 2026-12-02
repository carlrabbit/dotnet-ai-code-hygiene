using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DotNetAiCodeHygiene.Core;

public sealed record ProfileFinding(
    string RuleId,
    string Path,
    string Message,
    string Suggestion
);

public sealed record ProfileResult(
    string Command,
    int FindingCount,
    IReadOnlyList<ProfileFinding> Findings,
    IReadOnlyList<string> ChangedPaths
);

/// <summary>Owns the fixed dotnet-11 profile and its explicitly delimited repository artifacts.</summary>
public sealed class ProfileManager
{
    private const string Import = "<!-- hygiene profile import:begin -->";
    private const string ImportEnd = "<!-- hygiene profile import:end -->";
    private readonly string root;
    private readonly Action<int>? afterReplace;

    // Command-scoped evaluation memo: owned by this manager instance, never shared across invocations.
    private readonly ConcurrentDictionary<string, (string Fingerprint, EffectiveEvaluation Output)> evaluations = new(
        StringComparer.OrdinalIgnoreCase
    );

    private readonly ProjectEvaluator evaluator;

    private readonly JsonSerializerOptions json = new() {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly string Marker = "{\n  \"schemaVersion\": 1,\n  \"profile\": \"dotnet-11\",\n  \"version\": 3\n}\n";
    private static readonly string Props = "<Project>\n  <PropertyGroup>\n    <AnalysisLevel>11</AnalysisLevel>\n    <EnableNETAnalyzers>true</EnableNETAnalyzers>\n    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>\n  </PropertyGroup>\n</Project>\n";
    private static readonly string ImportBlock = $"{Import}\n  <Import Project=\"$(MSBuildThisFileDirectory).hygiene/profile/Hygiene.props\" Condition=\"Exists('$(MSBuildThisFileDirectory).hygiene/profile/Hygiene.props')\" />\n  {ImportEnd}";

    public ProfileManager(string root) : this(root, null) { }

    internal ProfileManager(string root, Action<int>? afterReplace) : this(
        root,
        afterReplace,
        MSBuildEvaluationAdapter.For(ExternalCommandAdapters.MSBuild, Path.GetFullPath(root))
    ) { }

    internal ProfileManager(
        string root,
        Action<int>? afterReplace,
        ProjectEvaluator evaluator
    )
    {
        this.root = Path.GetFullPath(root);
        this.afterReplace = afterReplace;
        this.evaluator = evaluator;
    }

    private string P(string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    public ProfileResult Bootstrap(string output = "text") => Guard(() => Apply("bootstrap"));

    public ProfileResult Update(string output = "text") => Guard(() => Apply("update"));

    /// <summary>Validates the current profile marker and configuration without changing repository files.</summary>
    public void ValidateForUpdate()
=>
    Guard(
        () =>
        {
                    RequireCurrent();
                    _ = ReadDisabledRules();
                    return 0;
                }
    );

    /// <summary>Maps Autoformat policy rejections to this product's rejection type so callers handle one contract.</summary>
    private static T Guard<T>(Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (DotNetAiWorkbench.Autoformat.Core.ProductException error)
        {
            throw new ProductException(error.Message);
        }
    }

    internal void ReconcileRuleToggle(
        string configContent,
        IReadOnlyCollection<string> disabledRuleIds,
        string? expectedConfig,
        Action? beforeCommit
    )
    {
        string configPath = P(".hygiene/config.json");

        Dictionary<string, string> changes = new(StringComparer.OrdinalIgnoreCase)
        {
            [configPath] = configContent
        };

        Commit(
            changes,
            new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [configPath] = expectedConfig },
            beforeCommit
        );
    }

    public void RequireCurrent()
    {
        string path = P(".hygiene/profile.json");

        if (!File.Exists(path))
        {
            throw new ProductException("Supported hygiene profile is missing; run dotnet hygiene bootstrap.");
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement e = doc.RootElement;

            string[] names = e.ValueKind == JsonValueKind.Object
                ? e.EnumerateObject().Select(p => p.Name).ToArray()
                : [];

            if (names.Length != 3
                || !names.ToHashSet(StringComparer.Ordinal).SetEquals(["schemaVersion", "profile", "version"])
                || e.GetProperty("schemaVersion").GetInt32() != 1
                || e.GetProperty("profile").GetString() != "dotnet-11"
                || e.GetProperty("version").GetInt32() != 3)
            {
                throw new ProductException(UnsupportedProfileMessage);
            }
        }
        catch (ProductException)
        {
            throw;
        }
        catch (Exception e) when (
            e is JsonException
                or IOException
                or KeyNotFoundException
                or InvalidOperationException
        )
        {
            throw new ProductException(
                "Invalid .hygiene/profile.json; run dotnet hygiene bootstrap after resolving the malformed profile state."
            );
        }
    }

    private const string UnsupportedProfileMessage = "Unsupported hygiene profile: this product supports only profile dotnet-11 version 3 and provides no historical profile migration. " +
        "Explicitly archive or resolve the incompatible .hygiene state, then run dotnet hygiene bootstrap. No repository files were changed.";

    public IReadOnlyList<ProfileFinding> Analyze() => Guard(AnalyzeCore);

    private IReadOnlyList<ProfileFinding> AnalyzeCore()
    {
        string[] disabled = ReadDisabledRules();

        IEnumerable<ProfileFinding> findings = AnalyzeRequiredProfile().Concat(AnalyzeStyleCop())
            .Concat(
                DotNetAiWorkbench.Autoformat.Core.AutoformatPolicy.AnalyzeEffectiveMechanicalSettings(root)
                    .Select(
                        finding => new ProfileFinding(
                            ProfileAnalysisRuleModule.RuleId,
                            finding.Path,
                            ProfileAnalysisRuleModule.EditorSettingMismatch(
                                finding.Key,
                                DotNetAiWorkbench.Autoformat.Core.AutoformatPolicy.MechanicalOptions.First(
                                    option => option.Key == finding.Key
                                ).Value,
                                finding.Actual
                            ),
                            ProfileAnalysisRuleModule.EditorSettingSuggestion(
                                finding.Key,
                                DotNetAiWorkbench.Autoformat.Core.AutoformatPolicy.MechanicalOptions.First(
                                    option => option.Key == finding.Key
                                ).Value
                            )
                        )
                    )
            );

        return findings.GroupBy(f => (f.RuleId, f.Path, f.Message)).Select(g => g.First())
            .OrderBy(
                f => f.RuleId,
                StringComparer.Ordinal
            ).ThenBy(
                f => f.Path,
                StringComparer.Ordinal
            ).ToArray();
    }

    internal IReadOnlyList<ProfileFinding> AnalyzeRequiredProfile()
    {
        List<ProfileFinding> findings = new();
        HashSet<string> evaluatedSources = new(PathComparer);

        if (!File.Exists(P(".hygiene/profile/Hygiene.props"))
            || File.ReadAllText(P(".hygiene/profile/Hygiene.props")) != Props)
        {
            findings.Add(
                new(
                    ProfileAnalysisRuleModule.RuleId,
                    ".hygiene/profile/Hygiene.props",
                    ProfileAnalysisRuleModule.ArtifactMissing,
                    ProfileAnalysisRuleModule.ArtifactSuggestion
                )
            );
        }

        if (!File.Exists(P("Directory.Build.props"))
            || !File.ReadAllText(P("Directory.Build.props")).Contains(Import, StringComparison.Ordinal)
            || !File.ReadAllText(P("Directory.Build.props")).Contains(ImportEnd, StringComparison.Ordinal))
        {
            findings.Add(
                new(
                    ProfileAnalysisRuleModule.RuleId,
                    "Directory.Build.props",
                    ProfileAnalysisRuleModule.ImportMissing,
                    ProfileAnalysisRuleModule.ImportSuggestion
                )
            );
        }

        if (!File.Exists(P(".editorconfig"))
            || !File.ReadAllText(P(".editorconfig")).Contains(
                DotNetAiWorkbench.Autoformat.Core.AutoformatPolicy.StartMarker,
                StringComparison.Ordinal
            )
            || !File.ReadAllText(P(".editorconfig")).Contains(
                DotNetAiWorkbench.Autoformat.Core.AutoformatPolicy.EndMarker,
                StringComparison.Ordinal
            )
            || !File.ReadAllText(P(".editorconfig")).Split('\n').Any(
                line => line.Trim().Equals("root = true", StringComparison.OrdinalIgnoreCase)
            ))
        {
            findings.Add(
                new(
                    ProfileAnalysisRuleModule.RuleId,
                    ".editorconfig",
                    ProfileAnalysisRuleModule.EditorBlockMissing,
                    ProfileAnalysisRuleModule.EditorBlockSuggestion
                )
            );
        }

        string[] projects = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories).Where(
            p => !Ignored(p)
        ).ToArray();

        string[] msbuildFiles = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(
                p => !Ignored(p)
                    && (Path.GetExtension(p).ToLowerInvariant() is ".csproj"
                        or ".props"
                        or ".targets"
                        or ".vbproj"
                        or ".fsproj")
            )
            .ToArray();

        foreach (string config in msbuildFiles)
        {
            try
            {
                XDocument doc = XDocument.Load(config);

                foreach (XElement value in doc.Descendants().Where(
                    e => e.Name.LocalName is "TreatWarningsAsErrors" or "WarningsAsErrors"
                ))
                {
                    string property = value.Name.LocalName;

                    if (property == "TreatWarningsAsErrors"
                        ? value.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)
                        : !string.IsNullOrWhiteSpace(value.Value))
                    {
                        findings.Add(
                            new(
                                ProfileAnalysisRuleModule.RuleId,
                                Rel(config),
                                ProfileAnalysisRuleModule.WarningPromotion(property),
                                ProfileAnalysisRuleModule.WarningPromotionSuggestion
                            )
                        );
                    }
                }
            }
            catch (System.Xml.XmlException)
            {
                findings.Add(
                    new(
                        ProfileAnalysisRuleModule.RuleId,
                        Rel(config),
                        ProfileAnalysisRuleModule.BuildParseFailure,
                        ProfileAnalysisRuleModule.BuildParseSuggestion
                    )
                );
            }
        }

        foreach (string project in projects)
        {
            try
            {
                if (!SdkProjectDetection.IsSdkStyle(project))
                {
                    continue;
                }

                string[] configurations = ["Debug", "Release"];
                HashSet<string> projectSources = new(PathComparer);

                foreach (string configuration in configurations)
                {
                    EffectiveEvaluation evaluation = Evaluate(project, configuration);

                    foreach ((string property, string expected) in new[] {
                        ("AnalysisLevel", "11"),
                        ("EnableNETAnalyzers", "true"),
                        ("EnforceCodeStyleInBuild", "true")
                    })
                    {
                        string actual = evaluation.Property(property);

                        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                        {
                            findings.Add(
                                new(
                                    ProfileAnalysisRuleModule.RuleId,
                                    Rel(project),
                                    ProfileAnalysisRuleModule.PropertyMismatch(
                                        property,
                                        expected,
                                        configuration,
                                        actual
                                    ),
                                    ProfileAnalysisRuleModule.PropertySuggestion
                                )
                            );
                        }
                    }

                    foreach (EvaluatedItem item in evaluation.Item("Compile"))
                    {
                        string fullPath = item.FullPath;

                        if (fullPath.Length == 0 && item.Identity.Length > 0)
                        {
                            fullPath = Path.GetFullPath(item.Identity, Path.GetDirectoryName(project)!);
                        }

                        if (fullPath.Length > 0
                            && Path.GetExtension(fullPath).Equals(".cs", StringComparison.OrdinalIgnoreCase)
                            && File.Exists(fullPath)
                            && IsWithinRoot(fullPath))
                        {
                            projectSources.Add(Path.GetFullPath(fullPath));
                        }
                    }
                }

                evaluatedSources.UnionWith(projectSources);
            }
            catch (Exception e) when (
                e is IOException
                    or InvalidOperationException
                    or JsonException
                    or ProductException
            )
            {
                findings.Add(
                    new(
                        ProfileAnalysisRuleModule.RuleId,
                        Rel(project),
                        ProfileAnalysisRuleModule.EvaluationFailure,
                        ProfileAnalysisRuleModule.EvaluationSuggestion
                    )
                );
            }
        }

        return findings.GroupBy(f => (f.RuleId, f.Path, f.Message)).Select(g => g.First()).OrderBy(
            f => f.Path,
            StringComparer.Ordinal
        ).ToArray();
    }

    internal IReadOnlyList<ProfileFinding> AnalyzeStyleCop()
    {
        HashSet<string> sources = new(PathComparer);

        string[] projectFiles = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories).Where(
            p => !Ignored(p)
        ).ToArray();

        string[] buildFiles = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(
                p => !Ignored(p)
                    && (Path.GetExtension(p).ToLowerInvariant() is ".csproj"
                        or ".props"
                        or ".targets"
                        or ".vbproj"
                        or ".fsproj")
            ).ToArray();

        foreach (string config in buildFiles)
        {
            try
            {
                XDocument document = XDocument.Load(config);

                if (document.Descendants().Any(
                    element => (element.Name.LocalName is "PackageReference" or "Analyzer")
                        && IsStyleCop(
                            ((string?)element.Attribute("Include") ?? (string?)element.Attribute("Update") ?? "")
                        )
                ))
                {
                    sources.Add(config);
                }
            }
            catch (System.Xml.XmlException)
            {
            }
        }

        foreach (string project in projectFiles)
        {
            if (!SdkProjectDetection.IsSdkStyle(project))
            {
                continue;
            }

            bool configuredSource = false;

            try
            {
                foreach (string configuration in new[] { "Debug", "Release" })
                {
                    EffectiveEvaluation evaluation = Evaluate(project, configuration);

                    foreach (EvaluatedItem item in evaluation.Item("Analyzer").Where(item => IsStyleCop(item.Identity)))
                    {
                        sources.Add(
                            File.Exists(item.DefiningProjectFullPath) && IsWithinRoot(item.DefiningProjectFullPath)
                                ? item.DefiningProjectFullPath
                                : project
                        );

                        configuredSource = true;
                    }

                    foreach (EvaluatedItem item in evaluation.Item("PackageReference").Where(
                        item => IsStyleCop(item.Identity)
                    ))
                    {
                        string source = item.DefiningProjectFullPath;

                        if (File.Exists(source) && IsWithinRoot(source))
                        {
                            sources.Add(source);
                        }

                        configuredSource = true;
                    }

                    bool central = evaluation.Property("ManagePackageVersionsCentrally").Equals(
                        "true",
                        StringComparison.OrdinalIgnoreCase
                    );

                    if (central && evaluation.Item("PackageReference").Any(item => IsStyleCop(item.Identity)))
                    {
                        foreach (EvaluatedItem item in evaluation.Item("PackageVersion").Where(
                            item => IsStyleCop(item.Identity)
                        ))
                        {
                            string source = item.DefiningProjectFullPath;

                            if (File.Exists(source) && IsWithinRoot(source))
                            {
                                sources.Add(source);
                            }

                            configuredSource = true;
                        }
                    }
                }

                if (HasResolvedStyleCopAnalyzer(project) && !configuredSource)
                {
                    sources.Add(project);
                }
            }
            catch (Exception e) when (
                e is IOException
                    or InvalidOperationException
                    or JsonException
                    or ProductException
            )
            {
            }
        }

        return sources.Order(StringComparer.OrdinalIgnoreCase).Select(
            source =>
                new ProfileFinding(
                    ProfileStyleCopRuleModule.RuleId,
                    Rel(source),
                    ProfileStyleCopRuleModule.FindingMessage,
                    ProfileStyleCopRuleModule.FindingSuggestion
                )
        ).ToArray();
    }

    private static bool IsStyleCop(string value) => value.Contains("stylecop", StringComparison.OrdinalIgnoreCase);

    private bool IsWithinRoot(string path)
    {
        string relative = Path.GetRelativePath(root, path);

        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private EffectiveEvaluation Evaluate(string project, string configuration)
    {
        string fingerprint = ConfigFingerprint();
        string cacheKey = project + "|" + configuration;

        if (evaluations.TryGetValue(cacheKey, out var cached) && cached.Fingerprint == fingerprint)
        {
            return cached.Output;
        }

        EffectiveEvaluation evaluation = evaluator(project, configuration);

        evaluations[cacheKey] = (fingerprint, evaluation);
        return evaluation;
    }

    private string ConfigFingerprint()
    {
        var inputs = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(
                path => !Ignored(path)
                    && (Path.GetExtension(path) is ".csproj"
                        or ".props"
                        or ".targets"
                        or ".vbproj"
                        or ".fsproj")
            )
            .Order(
                StringComparer.OrdinalIgnoreCase
            );

        var signature = inputs.Select(
            path => Rel(path) + "|" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
        ).ToList();

        foreach (string project in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories).Where(
            path => !Ignored(path)
        ))
        {
            string assets = Path.Combine(Path.GetDirectoryName(project)!, "obj", "project.assets.json");

            if (File.Exists(assets))
            {
                signature.Add(Rel(assets) + "|" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assets))));
            }
        }

        return string.Join("\n", signature);
    }

    private static bool HasResolvedStyleCopAnalyzer(string project)
    {
        string assets = Path.Combine(Path.GetDirectoryName(project)!, "obj", "project.assets.json");

        if (!File.Exists(assets))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(assets));

            if (!document.RootElement.TryGetProperty("targets", out JsonElement targets))
            {
                return false;
            }

            foreach (JsonProperty target in targets.EnumerateObject())
            {
                foreach (JsonProperty library in target.Value.EnumerateObject())
                {
                    if (library.Value.TryGetProperty("analyzers", out JsonElement analyzers)
                        && (
                            IsStyleCop(library.Name)
                            || (
                                analyzers.ValueKind == JsonValueKind.Object
                                && analyzers.EnumerateObject().Any(analyzer => IsStyleCop(analyzer.Name))
                            )
                            || (
                                analyzers.ValueKind == JsonValueKind.Array
                                && analyzers.EnumerateArray().Any(
                                    analyzer => IsStyleCop(
                                        analyzer.TryGetProperty("path", out JsonElement path)
                                            ? path.GetString() ?? ""
                                            : ""
                                    )
                                )
                            )
                        ))
                    {
                        return true;
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }

    private IReadOnlyDictionary<string, string> EffectiveEditorConfig(string source)
    {
        string directory = Path.GetDirectoryName(source)!;
        List<string> chain = new();

        for (string? current = directory; current is not null; current = Directory.GetParent(current)?.FullName)
        {
            string config = Path.Combine(current, ".editorconfig");

            if (File.Exists(config))
            {
                chain.Add(config);

                if (File.ReadLines(config).Any(
                    line => line.Trim().Equals("root=true", StringComparison.OrdinalIgnoreCase)
                        || line.Trim().Equals("root = true", StringComparison.OrdinalIgnoreCase)
                ))
                {
                    break;
                }
            }
        }

        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);

        foreach (string config in chain.AsEnumerable().Reverse())
        {
            string[] lines = File.ReadAllLines(config);
            string section = "*";
            string relative = Path.GetRelativePath(Path.GetDirectoryName(config)!, source).Replace('\\', '/');

            foreach (string line in lines)
            {
                string trimmed = line.Trim();

                if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                {
                    section = trimmed[1..^1].Trim();
                    continue;
                }

                if (trimmed.Length == 0
                    || trimmed.StartsWith('#')
                    || trimmed.StartsWith(';'))
                {
                    continue;
                }

                int equals = trimmed.IndexOf('=');

                if (equals < 0)
                {
                    continue;
                }

                string key = trimmed[..equals].Trim();
                string value = trimmed[(equals + 1)..].Trim();

                if (section == "*" || EditorPatternMatches(section, relative))
                {
                    values[key] = value;
                }
            }
        }

        return values;
    }

    private static bool EditorPatternMatches(string pattern, string relativePath)
    {
        string candidate = pattern.Contains('/') ? relativePath : Path.GetFileName(relativePath);

        string glob = Regex.Escape(pattern.Replace('\\', '/')).Replace("\\*\\*/", "(?:.*/)?").Replace("\\*", "[^/]*").Replace(
            "\\?",
            "[^/]"
        );

        return Regex.IsMatch(candidate, "^" + glob + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool OptionEquals(
        string key,
        string actual,
        string expected
    )
    {
        string value = actual.Split(':', 2)[0].Trim();

        return value.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    private ProfileResult Apply(string command)
    {
        // Every input is validated before the first write: unsupported or historical state fails without mutation.
        _ = ReadDisabledRules();

        string profilePath = P(".hygiene/profile.json");

        if (command == "update" || File.Exists(profilePath))
        {
            RequireCurrent();
        }

        string editorPath = P(".editorconfig"), directoryPropsPath = P("Directory.Build.props");
        string configPath = P(".hygiene/config.json");
        string? priorProfile = File.Exists(profilePath) ? File.ReadAllText(profilePath) : null;
        string editor = File.Exists(editorPath) ? File.ReadAllText(editorPath) : "root = true\n";
        bool hadDirectoryProps = File.Exists(directoryPropsPath);

        string props = File.Exists(directoryPropsPath)
            ? File.ReadAllText(directoryPropsPath)
            : "<Project>\n</Project>\n";

        string nextProps = ReconcileImport(props);
        string? priorConfig = File.Exists(configPath) ? File.ReadAllText(configPath) : null;
        bool hadEditor = File.Exists(editorPath);
        byte[] editorBeforeAutoformat = hadEditor ? File.ReadAllBytes(editorPath) : [];
        bool autoformatInitialized = DotNetAiWorkbench.Autoformat.Core.AutoformatPolicy.EnsureInitialized(root);
        byte[] editorAfterAutoformat = File.ReadAllBytes(editorPath);

        editor = File.Exists(editorPath) ? File.ReadAllText(editorPath) : "root = true\n";

        Dictionary<string, string> changes = new(StringComparer.OrdinalIgnoreCase)
        {
            [profilePath] = Marker,
            [P(".hygiene/profile/Hygiene.props")] = Props,
            [directoryPropsPath] = nextProps
        };

        string[] changed;

        try
        {
            Dictionary<string, string?> expected = new(StringComparer.OrdinalIgnoreCase)
            {
                [editorPath] = editor,
                [directoryPropsPath] = hadDirectoryProps ? props : null,
                [profilePath] = priorProfile
            };

            if (priorConfig is not null)
            {
                expected[configPath] = priorConfig;
            }

            changed = Commit(changes, expected);

            if (autoformatInitialized)
            {
                changed = changed.Append(".editorconfig").ToArray();
            }
        }
        catch
        {
            if (autoformatInitialized
                && File.Exists(editorPath)
                && editorAfterAutoformat.AsSpan().SequenceEqual(File.ReadAllBytes(editorPath)))
            {
                if (hadEditor)
                {
                    File.WriteAllBytes(editorPath, editorBeforeAutoformat);
                }
                else
                {
                    File.Delete(editorPath);
                }
            }

            throw;
        }

        var findings = Analyze();

        return new(command, findings.Count, findings, changed.Select(Rel).Order(StringComparer.Ordinal).ToArray());
    }

    private string[] ReadDisabledRules()
    {
        string path = P(".hygiene/config.json");

        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = doc.RootElement;

            if (root.GetProperty("schemaVersion").GetInt32() != 1
                || root.GetProperty("disabledRules").ValueKind != JsonValueKind.Array)
            {
                throw new ProductException(
                    "Invalid or unsupported .hygiene/config.json; no repository files were changed."
                );
            }

            string[] disabled = root.GetProperty("disabledRules").EnumerateArray().Select(x => x.GetString() ?? "").ToArray();

            if (disabled.Distinct(StringComparer.Ordinal).Count() != disabled.Length)
            {
                throw new ProductException(
                    "Invalid or unsupported .hygiene/config.json: duplicate disabled rule identifiers; no repository files were changed."
                );
            }

            string[] unsupported = disabled.Where(
                id => !RuleCatalog.All.Any(rule => rule.Id == id && rule.Configurable)
            ).Order(
                StringComparer.Ordinal
            ).ToArray();

            if (unsupported.Length > 0)
            {
                throw new ProductException(
                    "Unsupported .hygiene/config.json: these rule identifiers are not configurable in this product (" + string.Join(
                        ", ",
                        unsupported
                    ) +
                        "). Historical configuration is not migrated; explicitly archive or resolve it, then rerun. No repository files were changed."
                );
            }

            return disabled;
        }
        catch (ProductException)
        {
            throw;
        }
        catch (Exception e) when (
            e is JsonException
                or IOException
                or KeyNotFoundException
                or InvalidOperationException
        )
        {
            throw new ProductException("Invalid or unsupported .hygiene/config.json; no repository files were changed.");
        }
    }

    private static string ReconcileImport(string text)
    {
        string clean = RemoveManaged(text, Import, ImportEnd);
        int close = clean.LastIndexOf("</Project>", StringComparison.OrdinalIgnoreCase);

        if (close < 0)
        {
            throw new ProductException(
                "Root Directory.Build.props must have a Project root to install the hygiene profile."
            );
        }

        return clean.Insert(close, "  " + ImportBlock + "\n");
    }

    private static string RemoveManaged(
        string text,
        string start,
        string end
    )
    {
        string effectiveStart = start;
        string effectiveEnd = end;

        int a = text.IndexOf(effectiveStart, StringComparison.Ordinal), b = text.IndexOf(
            effectiveEnd,
            StringComparison.Ordinal
        );

        if ((a < 0) != (b < 0)
            || (a >= 0 && b < a))
        {
            throw new ProductException(
                "Conflicting or incomplete hygiene-managed section; repair its boundary markers before retrying."
            );
        }

        if (a < 0)
        {
            return text;
        }

        int lineStart = text.LastIndexOf('\n', a);

        lineStart = lineStart < 0 ? 0 : lineStart + 1;

        if (text[lineStart..a].All(char.IsWhiteSpace))
        {
            a = lineStart;
        }

        int lineEnd = text.IndexOf('\n', b + end.Length);
        int removeEnd = lineEnd < 0 ? text.Length : lineEnd + 1;

        return text.Remove(a, removeEnd - a);
    }

    private string[] Commit(
        Dictionary<string, string> changes,
        IReadOnlyDictionary<string, string?>? expected = null,
        Action? beforeCommit = null
    )
    {
        var plan = changes.ToDictionary(
            kv => kv.Key,
            kv => (Old: expected is not null && expected.TryGetValue(kv.Key, out string? content)
                ? content is null
                    ? null
                    : new UTF8Encoding(false).GetBytes(content)
                : File.Exists(kv.Key)
                    ? File.ReadAllBytes(kv.Key)
                    : null, New: new UTF8Encoding(false).GetBytes(kv.Value)),
            StringComparer.OrdinalIgnoreCase
        );

        List<string> committed = new();

        string[] changed = plan.Where(kv => kv.Value.Old is null || !kv.Value.Old.SequenceEqual(kv.Value.New)).Select(
            kv => kv.Key
        ).ToArray();

        try
        {
            foreach (var (path, pair) in plan)
            {
                if (pair.Old is not null && pair.Old.SequenceEqual(pair.New))
                {
                    continue;
                }

                if (File.Exists(path) != (pair.Old is not null)
                    || (pair.Old is not null && !File.ReadAllBytes(path).SequenceEqual(pair.Old)))
                {
                    throw new ProductException("Profile state changed concurrently; retry the command.");
                }
            }

            beforeCommit?.Invoke();

            foreach (var (path, pair) in plan)
            {
                if (pair.Old is not null && pair.Old.SequenceEqual(pair.New))
                {
                    continue;
                }

                if (File.Exists(path) != (pair.Old is not null)
                    || (pair.Old is not null && !File.ReadAllBytes(path).SequenceEqual(pair.Old)))
                {
                    throw new ProductException("Profile state changed concurrently; retry the command.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);

                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

                File.WriteAllBytes(temp, pair.New);

                if (pair.Old is not null)
                {
                    File.Replace(temp, path, null);
                }
                else
                {
                    File.Move(temp, path);
                }

                committed.Add(path);
                afterReplace?.Invoke(committed.Count);
            }

            return changed;
        }
        catch
        {
            foreach (string path in committed.AsEnumerable().Reverse())
            {
                var old = plan[path].Old;

                if (old is null)
                {
                    File.Delete(path);
                }
                else
                {
                    File.WriteAllBytes(path, old);
                }
            }

            throw;
        }
    }

    private string Rel(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private bool Ignored(string path) =>
        Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar).Any(
            x => x is ".git"
                or ".hygiene"
                or "bin"
                or "obj"
        );
}
