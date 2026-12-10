using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// Optional manually edited repository configuration, <c>.hygiene/config.json</c>:
/// <c>{ "schemaVersion": 1, "disabledRules": ["rule.id"], "enabledRules": ["docs.summary.language.german.review"] }</c>.
/// Every retained rule is enabled unless disabled; the optional German policy is enabled only by <c>enabledRules</c> or explicit
/// selection. Unknown properties are ignored and rule identifiers that are not retained produce a note. The file is read, never written.
/// </summary>
internal sealed record HygieneConfig(
    IReadOnlySet<string> Disabled,
    IReadOnlySet<string> Enabled,
    IReadOnlyList<string> Notes
)
{
    internal static HygieneConfig Default
    {
        get;
    } = new(
        new HashSet<string>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal),
        []
    );

    internal static HygieneConfig Read(string root)
    {
        string path = Path.Combine(root, ".hygiene", "config.json");

        if (!File.Exists(path))
        {
            return Default;
        }

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            throw new ProductException("Invalid .hygiene/config.json: " + e.Message);
        }

        using (document)
        {
            JsonElement rootElement = document.RootElement;

            if (rootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ProductException("Invalid .hygiene/config.json: the top-level value must be an object.");
            }

            if (!rootElement.TryGetProperty("schemaVersion", out JsonElement version)
                || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out int schema)
                || schema != 1)
            {
                throw new ProductException("Unsupported .hygiene/config.json: schemaVersion must be 1.");
            }

            HashSet<string> disabled = Strings(rootElement, "disabledRules"), enabled = Strings(
                rootElement,
                "enabledRules"
            );

            string[] known = RuleCatalog.All.Select(rule => rule.Id).ToArray();

            string[] unknown = disabled.Concat(enabled).Where(id => !known.Contains(id, StringComparer.Ordinal)).Distinct(
                StringComparer.Ordinal
            ).Order(
                StringComparer.Ordinal
            ).ToArray();

            return new HygieneConfig(
                disabled,
                enabled,
                unknown.Length == 0
                    ? []
                    : [
                        "Ignored configured rule identifiers that are not retained rules: " + string.Join(", ", unknown) + "."
                    ]
            );
        }
    }

    private static HashSet<string> Strings(JsonElement root, string name)
    {
        HashSet<string> values = new(StringComparer.Ordinal);

        if (!root.TryGetProperty(name, out JsonElement element))
        {
            return values;
        }

        if (element.ValueKind != JsonValueKind.Array
            || element.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
        {
            throw new ProductException($"Invalid .hygiene/config.json: '{name}' must be an array of rule identifiers.");
        }

        foreach (JsonElement item in element.EnumerateArray())
        {
            values.Add(item.GetString()!);
        }

        return values;
    }

    internal bool IsEnabled(Rule rule) =>
        !Disabled.Contains(rule.Id)
            && (rule.DefaultEnabled || Enabled.Contains(rule.Id));
}

/// <summary>
/// The read-only scanner: validates options and configuration, optionally acquires one change model for an exact base commit,
/// runs the selected rules against one command-scoped session, and materializes deterministic findings and review candidates.
/// It writes nothing, keeps no state between commands and never calls a model.
/// </summary>
public sealed class HygieneScanner
{
    private readonly string root;
    private readonly HygieneDependencies dependencies;
    private readonly IReadOnlyList<IRuleModule> modules;

    public HygieneScanner(string? cwd = null) : this(cwd, null, HygieneDependencies.Production) { }

    internal HygieneScanner(
        string? cwd,
        IReadOnlyList<IRuleModule>? modules,
        HygieneDependencies dependencies
    )
    {
        this.dependencies = dependencies;
        this.modules = modules ?? RuleCatalog.Modules;
        root = RepositorySession.FindRoot(cwd);
    }

    public string Root => root;

    public static IReadOnlyList<Rule> Rules => RuleCatalog.All;

    /// <summary>The retained rules with whether the repository configuration enables them by default (explicit selection can still opt in).</summary>
    public IReadOnlyList<(Rule Rule, bool Enabled)> ListRules()
    {
        HygieneConfig config = HygieneConfig.Read(root);

        return Rules.Select(rule => (rule, config.IsEnabled(rule))).ToArray();
    }

    /// <summary>
    /// Scans all eligible source (<paramref name="baseRef"/> null) or the net change from the exact resolved commit to the current
    /// working source. Options and configuration are validated before any Git or project work, including for a clean delta.
    /// </summary>
    public ScanResult Check(string? baseRef = null, IReadOnlyList<string>? ruleIds = null)
    {
        if (baseRef is not null && string.IsNullOrWhiteSpace(baseRef))
        {
            throw new ArgumentException("--base requires a local commit, branch, tag or other Git ref.");
        }

        HygieneConfig config = HygieneConfig.Read(root);
        IReadOnlyList<IRuleModule> selected = SelectRules(config, ruleIds);
        List<string> notes = new(config.Notes);
        string mode = baseRef is null ? "full" : "differential";

        ChangeSet? changes = baseRef is null ? null : GitChangeReader.Read(dependencies.GitRunner(), root, baseRef);
        Rule[] executed = selected.Select(module => module.Descriptor).ToArray();

        if (selected.Count == 0)
        {
            notes.Add("No rules are enabled, so nothing was analyzed.");
        }

        if (changes is not null)
        {
            if (changes.IsEmpty)
            {
                return new ScanResult(mode, changes.BaseCommit, true, [], notes, executed, [], []);
            }

            if (changes.Files.Any(
                file => file.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    || file.Path.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                    || file.Path.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)
                    || file.Path.EndsWith(".editorconfig", StringComparison.OrdinalIgnoreCase)
            ))
            {
                notes.Add(
                    "Project or configuration files changed; no retained rule treats them as scan subjects, so they do not by themselves select C# source."
                );
            }
        }

        if (changes is not null
            && !changes.Files.Any(
                file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            ))
        {
            // No C# file was added, modified or deleted, so no project needs loading and nothing can be in scope. A deleted C# file is
            // potentially relevant (it can end a relationship of a surviving subject) and therefore still loads the projects.
            notes.Add("No added, modified or deleted C# source file in the delta; no project was loaded.");
            return new ScanResult(mode, changes.BaseCommit, true, [], notes, executed, [], []);
        }

        using RepositorySession session = new(root, dependencies);
        RuleContext context = new(session, changes);
        var executions = selected.Select(module => new RuleModuleExecution(module.Descriptor, module.Evaluate(context))).ToArray();

        return Materialize(context, mode, changes?.BaseCommit, executed, notes, executions, modules);
    }

    private IReadOnlyList<IRuleModule> SelectRules(HygieneConfig config, IReadOnlyList<string>? ruleIds)
    {
        if (ruleIds is null || ruleIds.Count == 0)
        {
            return modules.Where(module => config.IsEnabled(module.Descriptor)).ToArray();
        }

        string[] requested = ruleIds.Select(id => id.Trim()).Distinct(StringComparer.Ordinal).ToArray();

        string[] unknown = requested.Where(id => !modules.Any(module => module.Descriptor.Id == id)).Order(
            StringComparer.Ordinal
        ).ToArray();

        if (unknown.Length > 0)
        {
            throw new ArgumentException(
                "Unknown rule ID(s): " + string.Join(", ", unknown) + ". Use 'dotnet hygiene rules' to list the retained rules."
            );
        }

        string[] disabled = requested.Where(config.Disabled.Contains).Order(StringComparer.Ordinal).ToArray();

        if (disabled.Length > 0)
        {
            throw new ProductException(
                "Rule(s) disabled by .hygiene/config.json cannot be selected: " + string.Join(", ", disabled) + ". Remove them from disabledRules to select them."
            );
        }

        return modules.Where(module => requested.Contains(module.Descriptor.Id, StringComparer.Ordinal)).ToArray();
    }

    internal static ScanResult Materialize(
        RuleContext context,
        string mode,
        string? baseCommit,
        IReadOnlyList<Rule> executed,
        IReadOnlyList<string> notes,
        IReadOnlyList<RuleModuleExecution> executions,
        IReadOnlyList<IRuleModule> modules
    )
    {
        var orderOf = modules.Select((module, index) => (module.Descriptor.Id, index)).ToDictionary(
            pair => pair.Id,
            pair => pair.index,
            StringComparer.Ordinal
        );

        int Order(string ruleId) => orderOf.GetValueOrDefault(ruleId);

        Finding[] findings = executions.SelectMany(execution => execution.Result.Findings).Distinct()
            .OrderBy(
                finding => Order(finding.RuleId)
            ).ThenBy(
                finding => finding.Path,
                StringComparer.Ordinal
            ).ThenBy(
                finding => finding.Line
            ).ThenBy(
                finding => finding.Column
            )
            .ThenBy(
                finding => finding.Anchor,
                StringComparer.Ordinal
            ).ThenBy(
                finding => finding.Message,
                StringComparer.Ordinal
            ).ToArray();

        List<ReviewCandidate> candidates = new();

        foreach (RuleModuleExecution execution in executions)
        {
            if (modules.FirstOrDefault(module => module.Descriptor.Id == execution.Descriptor.Id) is not ISemanticReviewRuleModule module)
            {
                continue;
            }

            string question = module.Questions.Count == 1 ? module.Questions[0].Text : "";

            foreach (ReviewSubject subject in execution.Result.ReviewSubjects.GroupBy(
                subject => subject.Identity,
                StringComparer.Ordinal
            ).Select(
                group => group.First()
            )
                         .OrderBy(
                             subject => subject.Item.Path,
                             StringComparer.Ordinal
                         ).ThenBy(
                             subject => subject.Item.Line
                         ).ThenBy(
                             subject => subject.Item.Column
                         ).ThenBy(
                             subject => subject.Identity,
                             StringComparer.Ordinal
                         ))
            {
                ReviewSubject enriched = subject.Enrich?.Invoke(context, subject) ?? subject;

                ReviewAnchor primary = enriched.PrimaryAnchor ?? new ReviewAnchor(
                    subject.Identity.Split('\0')[0],
                    subject.Item.Path,
                    subject.Item.Line,
                    subject.Item.Column,
                    subject.Item.Symbol,
                    "primary"
                );

                ReviewItem item = ReviewEvidenceBuilder.Build(
                    context,
                    enriched.Item with
                    {
                        LocalityReason = subject.LocalityReason
                    },
                    primary,
                    enriched.RelatedAnchors,
                    question,
                    enriched.LegitimateCase,
                    enriched.ObservedSignal,
                    enriched.EvidenceLimitation
                );

                candidates.Add(
                    new ReviewCandidate(
                        execution.Descriptor.Id,
                        execution.Descriptor.Version,
                        module.Questions,
                        module.EscalationCondition,
                        item
                    )
                );
            }
        }

        string[] reasons = context.IncompleteReasons.ToArray();

        return new ScanResult(
            mode,
            baseCommit,
            reasons.Length == 0,
            reasons,
            notes.Concat(context.Notes).ToArray(),
            executed,
            findings,
            candidates
        );
    }

    /// <summary>Creates a finding at a source offset. Findings carry no persisted identity.</summary>
    internal static Finding Make(
        Rule rule,
        string path,
        SyntaxTree tree,
        int offset,
        string? symbol,
        string message,
        string suggestion,
        string observation,
        string constraint,
        string anchor
    )
    {
        var position = tree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(offset, 0)).StartLinePosition;

        return new Finding(
            rule.Id,
            rule.Version,
            path,
            position.Line + 1,
            position.Character + 1,
            symbol,
            message,
            suggestion,
            observation,
            constraint,
            anchor
        );
    }
}
