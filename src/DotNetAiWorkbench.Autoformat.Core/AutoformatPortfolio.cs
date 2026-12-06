namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>The phases an execution plan can contain. Declaration order is the order the engine runs them.</summary>
internal enum PhaseKind
{
    /// <summary>Source-only syntax modernization, one parse shared by retain capture and modernization.</summary>
    CsharpCanonicalization,

    /// <summary>normalize's single combined SDK root invocation: whitespace plus the allowlisted style diagnostics.</summary>
    SdkCombined,

    /// <summary>format's SDK whitespace-only invocation.</summary>
    SdkWhitespace,

    /// <summary>The source-only readability layout, computed on fresh post-SDK bytes by the final pass.</summary>
    FinalCsharpLayout
}

/// <summary>What a rule needs before it can run. SDK rules need evaluated project context; custom rules need only source syntax.</summary>
internal enum AnalysisRequirement
{
    SyntaxOnly,
    EvaluatedProject
}

/// <summary>How a rule is executed. The kind alone determines the phase a rule belongs to, given the command's mode.</summary>
internal enum RuleKind
{
    CustomCanonicalization,
    CustomLayout,
    SdkWhitespace,
    SdkDiagnostic
}

/// <summary>The command modes a plan can be derived for.</summary>
internal enum ExecutionMode
{
    Normalize,
    Format
}

/// <summary>The modes a rule participates in.</summary>
[Flags]
internal enum ModeSet
{
    None = 0,
    Normalize = 1,
    Format = 2,
    Both = Normalize | Format
}

/// <summary>
/// One fixed portfolio entry. <see cref="ReportedId"/> is the identifier reported to callers; <see cref="SdkDiagnostic"/> is the SDK
/// diagnostic the combined invocation may apply, when the rule is an SDK style diagnostic.
/// </summary>
internal sealed record PortfolioRule(string ReportedId, RuleKind Kind, AnalysisRequirement Requirement, ModeSet Modes, string? SdkDiagnostic = null);

/// <summary>One phase of a plan: its kind, the SDK diagnostic allowlist it passes (empty when none), and the rules it applies.</summary>
internal sealed record PlannedPhase(PhaseKind Kind, IReadOnlyList<string> Diagnostics, IReadOnlyList<string> RuleIds)
{
    /// <summary>The user-facing phase identifier (text, JSON and metric spans derive from it).</summary>
    public string Name => Kind switch
    {
        PhaseKind.CsharpCanonicalization => "csharp-canonicalization",
        PhaseKind.SdkCombined => "sdk-combined",
        PhaseKind.SdkWhitespace => "sdk-whitespace",
        PhaseKind.FinalCsharpLayout => "final-csharp-layout",
        _ => throw new InvalidOperationException("Unknown phase kind.")
    };
}

/// <summary>
/// The concrete execution plan for one mode, derived from <see cref="AutoformatPortfolio"/>. Phases, the SDK allowlist, reported
/// rule identifiers and the analysis requirement all come from the same plan; the engine executes it and the reports read it.
/// </summary>
internal sealed record ExecutionPlan(ExecutionMode Mode, IReadOnlyList<PlannedPhase> Phases, IReadOnlyList<string> ReportedRuleIds, AnalysisRequirement Requirement)
{
    /// <summary>Whether the plan runs any SDK process, which needs project acquisition, restore and batch planning.</summary>
    public bool RequiresEvaluatedProjects => Requirement == AnalysisRequirement.EvaluatedProject;

    public bool Has(PhaseKind kind) => Phases.Any(phase => phase.Kind == kind);

    public IReadOnlyList<string> PhaseNames => Phases.Select(phase => phase.Name).ToArray();

    /// <summary>The SDK diagnostic allowlist of the plan's combined phase (empty for format).</summary>
    public IReadOnlyList<string> SdkDiagnostics => Phases.SelectMany(phase => phase.Diagnostics).ToArray();

    /// <summary>Derives the plan for a command name. Unknown commands are rejected.</summary>
    public static ExecutionPlan For(string command) => command switch
    {
        "normalize" => AutoformatPortfolio.Plan(ExecutionMode.Normalize),
        "format" => AutoformatPortfolio.Plan(ExecutionMode.Format),
        _ => throw new ArgumentException("Unknown rewrite command.", nameof(command))
    };
}

/// <summary>
/// The single fixed Autoformat portfolio, listed in execution order. Selection, phases, SDK allowlist, reported identifiers and
/// retain-annotation vocabulary are all derived from this table; no other list participates.
/// </summary>
internal static class AutoformatPortfolio
{
    /// <summary>SDK whitespace formatting, reported for both commands (normalize's combined invocation runs it internally).</summary>
    internal const string SdkWhitespaceRule = "format.csharp.sdk.whitespace";

    internal static readonly PortfolioRule[] Rules =
    [
        new("modernization.var-style", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("modernization.expression-body", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("modernization.collection-expression", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("modernization.primary-constructor", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("modernization.switch-expression", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("modernization.conditional", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("modernization.object-initializer", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("modernization.readonly-field", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("modernization.inline-declaration", RuleKind.CustomCanonicalization, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new(SdkWhitespaceRule, RuleKind.SdkWhitespace, AnalysisRequirement.EvaluatedProject, ModeSet.Both),
        new("sdk.IDE0011", RuleKind.SdkDiagnostic, AnalysisRequirement.EvaluatedProject, ModeSet.Normalize, "IDE0011"),
        new("sdk.IDE0036", RuleKind.SdkDiagnostic, AnalysisRequirement.EvaluatedProject, ModeSet.Normalize, "IDE0036"),
        new("sdk.IDE0040", RuleKind.SdkDiagnostic, AnalysisRequirement.EvaluatedProject, ModeSet.Normalize, "IDE0040"),
        new("sdk.IDE0090", RuleKind.SdkDiagnostic, AnalysisRequirement.EvaluatedProject, ModeSet.Normalize, "IDE0090"),
        new("sdk.IDE0034", RuleKind.SdkDiagnostic, AnalysisRequirement.EvaluatedProject, ModeSet.Normalize, "IDE0034"),
        new("sdk.IDE0037", RuleKind.SdkDiagnostic, AnalysisRequirement.EvaluatedProject, ModeSet.Normalize, "IDE0037"),
        new("readability.visual-block", RuleKind.CustomLayout, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("readability.parameters", RuleKind.CustomLayout, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("readability.long-line", RuleKind.CustomLayout, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize),
        new("readability.comments", RuleKind.CustomLayout, AnalysisRequirement.SyntaxOnly, ModeSet.Normalize)
    ];

    /// <summary>The SDK diagnostics the combined invocation may apply. Derived from the portfolio; IDE0004 and IDE0005 are retired.</summary>
    internal static IReadOnlyList<string> SdkDiagnosticIds { get; } = Rules
        .Where(rule => rule.SdkDiagnostic is not null).Select(rule => rule.SdkDiagnostic!).ToArray();

    /// <summary>Rule identifiers a source may name in an autoformat:retain annotation (the custom rules only).</summary>
    internal static IReadOnlyList<string> RetainableRuleIds { get; } = Rules
        .Where(rule => rule.Kind is RuleKind.CustomCanonicalization or RuleKind.CustomLayout).Select(rule => rule.ReportedId).ToArray();

    /// <summary>
    /// Derives the plan for one mode: the rules applicable to it, grouped into consecutive phases in portfolio order. Within normalize,
    /// SDK rules share one combined phase; within format, the whitespace rule is the only phase.
    /// </summary>
    internal static ExecutionPlan Plan(ExecutionMode mode)
    {
        ModeSet flag = mode == ExecutionMode.Normalize ? ModeSet.Normalize : ModeSet.Format;
        PortfolioRule[] applicable = Rules.Where(rule => (rule.Modes & flag) != ModeSet.None).ToArray();

        var phases = new List<(PhaseKind Kind, List<string> Diagnostics, List<string> RuleIds)>();
        foreach (PortfolioRule rule in applicable)
        {
            PhaseKind kind = PhaseOf(rule, mode);
            if (phases.Count == 0 || phases[^1].Kind != kind)
            {
                phases.Add((kind, [], []));
            }

            phases[^1].RuleIds.Add(rule.ReportedId);
            if (rule.SdkDiagnostic is not null)
            {
                phases[^1].Diagnostics.Add(rule.SdkDiagnostic);
            }
        }

        AnalysisRequirement requirement = applicable.Any(rule => rule.Requirement == AnalysisRequirement.EvaluatedProject)
            ? AnalysisRequirement.EvaluatedProject
            : AnalysisRequirement.SyntaxOnly;
        return new ExecutionPlan(
            mode,
            phases.Select(phase => new PlannedPhase(phase.Kind, phase.Diagnostics, phase.RuleIds)).ToArray(),
            applicable.Select(rule => rule.ReportedId).ToArray(),
            requirement);
    }

    private static PhaseKind PhaseOf(PortfolioRule rule, ExecutionMode mode) => rule.Kind switch
    {
        RuleKind.CustomCanonicalization => PhaseKind.CsharpCanonicalization,
        RuleKind.CustomLayout => PhaseKind.FinalCsharpLayout,
        // The SDK rules form one invocation: the combined phase in normalize, the whitespace-only phase in format.
        _ => mode == ExecutionMode.Normalize ? PhaseKind.SdkCombined : PhaseKind.SdkWhitespace
    };
}
