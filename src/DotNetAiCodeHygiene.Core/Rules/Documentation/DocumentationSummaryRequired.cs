using Microsoft.CodeAnalysis;

namespace DotNetAiCodeHygiene.Core;

internal sealed class DocumentationSummaryRequiredRuleModule : IRuleModule
{
    internal const string RuleId = "docs.summary.required";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        3,
        "finding",
        "finding",
        "Require documentation summaries on covered API symbols."
    );

    public Rule Descriptor => RuleDescriptor;

    /// <summary>
    /// Differential locality: an added declaration, a changed declared contract (signature, accessibility, type shape) or a changed
    /// or removed summary carrier of the same subject. Body-only edits and another record parameter's prose do not admit a subject.
    /// </summary>
    public RuleModuleResult Evaluate(RuleContext context)
    {
        List<Finding> findings = new();

        foreach (Document document in context.ScanDocuments)
        {
            SyntaxTree tree = context.Tree(document);
            string path = context.RelativePath(document);

            foreach (DocumentationSummarySubject subject in context.DocumentationSubjects(document).SummarySubjects)
            {
                bool missing = subject.IsPositionalRecordProperty
                    ? !subject.HasSummary && !subject.HasDirectInheritdoc
                    : !subject.HasSummary;

                if (!missing
                    || SummaryLocality.Admit(
                        context,
                        document,
                        subject,
                        includeContract: true,
                        "added declaration, changed contract or changed summary carrier"
                    ) is null)
                {
                    continue;
                }

                if (subject.IsPositionalRecordProperty)
                {
                    findings.Add(
                        HygieneScanner.Make(
                            Descriptor,
                            path,
                            tree,
                            subject.SourceOffset,
                            subject.Anchor,
                            "Public or internal positional record property has no non-empty documentation summary.",
                            $"Add a non-empty <param name=\"{subject.ParameterName}\"> summary to the record documentation.",
                            "The matching record parameter has no summary prose.",
                            "Ordinary parameters remain optional documentation subjects.",
                            subject.Anchor
                        )
                    );
                }
                else
                {
                    findings.Add(
                        HygieneScanner.Make(
                            Descriptor,
                            path,
                            tree,
                            subject.SourceOffset,
                            subject.Symbol.ToDisplayString(),
                            "Public or internal symbol has no non-empty documentation summary.",
                            "Add a concise documentation summary for this API subject.",
                            "The declaration has no summary text.",
                            "This rule requires documentation, not a particular wording or language.",
                            subject.Anchor
                        )
                    );
                }
            }
        }

        return RuleModuleResult.FindingsOnly(findings);
    }
}
