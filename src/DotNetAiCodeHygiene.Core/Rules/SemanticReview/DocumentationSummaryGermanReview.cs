namespace DotNetAiCodeHygiene.Core;

internal sealed class DocumentationSummaryGermanReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "docs.summary.language.german.review";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        6,
        "review-candidate",
        "review-candidate",
        "Optional policy: review explicit API summary carriers for natural, understandable German.",
        DefaultEnabled: false
    );

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions { get; } = [
        new(
            "Q1",
            "Is this summary written in natural, understandable German rather than superficial translation, while preserving the documented contract?"
        )
    ];

    public string EscalationCondition => "Escalate when language quality or faithful meaning cannot be established with confidence.";

    /// <summary>Differential locality: only explicit summary prose that was added or changed; a contract change alone does not admit a subject.</summary>
    public RuleModuleResult Evaluate(RuleContext context)
    {
        RuleModuleResult raw = SummaryReviewPopulation.CreatePopulation(
            context,
            includeContract: false,
            "added or changed summary prose"
        );

        return RuleModuleResult.Subjects(
            raw.ReviewSubjects.Select(
                subject => subject with
                {
                    ObservedSignal = "Compiler-resolved API subject has explicit, non-empty summary-carrier prose and the German review policy was selected or enabled.",
                    LegitimateCase = "German summaries are an optional policy; there is no universal requirement for German summaries.",
                    PrimaryAnchor = new ReviewAnchor(
                        subject.Identity.Split('\0')[0],
                        subject.Item.Path,
                        subject.Item.Line,
                        subject.Item.Column,
                        subject.Item.Symbol,
                        "german-summary-carrier"
                    )
                }
            )
        );
    }
}
