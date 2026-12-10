namespace DotNetAiCodeHygiene.Core;

internal sealed class DocumentationSummaryQualityReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "docs.summary.quality.review";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        8,
        "review-candidate",
        "review-candidate",
        "Review explicit API summary carriers for technical accuracy, information value and clarity."
    );

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions { get; } = [
        new("Q1", "Is the summary technically faithful, informative and clear for this contract?")
    ];

    public string EscalationCondition => "Escalate if the documented contract cannot be established or material uncertainty remains; do not score grammar, length, or style mechanically.";

    /// <summary>Differential locality: explicit summary prose added or changed, or the documented API contract it describes changed.</summary>
    public RuleModuleResult Evaluate(RuleContext context)
    {
        RuleModuleResult raw = SummaryReviewPopulation.CreatePopulation(
            context,
            includeContract: true,
            "added or changed summary prose, or changed documented API contract"
        );

        return RuleModuleResult.Subjects(
            raw.ReviewSubjects.Select(
                subject => subject with
                {
                    ObservedSignal = "Compiler-resolved API subject has explicit, non-empty summary-carrier prose.",
                    LegitimateCase = "Concise or technical wording can be correct and useful; grammar, length, and style are not semantic verdicts.",
                    PrimaryAnchor = new ReviewAnchor(
                        subject.Identity.Split('\0')[0],
                        subject.Item.Path,
                        subject.Item.Line,
                        subject.Item.Column,
                        subject.Item.Symbol,
                        "explicit-summary-carrier"
                    )
                }
            )
        );
    }
}
