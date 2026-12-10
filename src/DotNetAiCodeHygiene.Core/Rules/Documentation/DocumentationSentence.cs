using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

internal sealed class DocumentationSentenceRuleModule : IRuleModule
{
    internal const string RuleId = "docs.text.sentence";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        1,
        "finding",
        "finding",
        "Require sentence punctuation in selected documentation prose."
    );

    internal const string Suggestion = "Finish the prose with sentence punctuation.";
    internal const string Constraint = "Sentence punctuation is mechanical and does not judge prose quality.";

    internal static string Message(string tag) => $"Explicit <{tag}> prose must end with '.', '?' or '!'.";

    public Rule Descriptor => RuleDescriptor;

    /// <summary>Differential locality: an added or modified explicit prose element; unrelated declaration and body changes do not admit prose.</summary>
    public RuleModuleResult Evaluate(RuleContext context)
    {
        List<Finding> findings = new();

        foreach (Document document in context.ScanDocuments)
        {
            DocumentationSubjectFact subjects = context.DocumentationSubjects(document);
            SemanticModel model = context.SemanticModel(document);

            foreach (MemberDeclarationSyntax declaration in subjects.CoveredDeclarations)
            {
                ISymbol symbol = model.GetDeclaredSymbol(declaration)!;
                MemberDeclarationSyntax member = declaration;

                findings.AddRange(
                    DocumentationRuleEvaluation.EvaluateSentences(
                        declaration,
                        symbol,
                        context.RelativePath(document),
                        context.Tree(document),
                        Descriptor,
                        element => IsNewOrModified(context, document, member, element)
                    )
                );
            }
        }

        return RuleModuleResult.FindingsOnly(findings);
    }

    private static bool IsNewOrModified(
        RuleContext context,
        Document document,
        MemberDeclarationSyntax member,
        XmlElementSyntax element
    )
    {
        if (context.Facts is null)
        {
            return true;
        }

        SourceChange? change = context.Facts.ChangeFor(document);

        if (change is not { HasTextualChange: true }
            || !context.Facts.HasEdit(change, context.Text(document), element.Span))
        {
            return false;
        }

        SyntaxNode? old = context.Facts.OldCounterpart(document, member);

        if (old is not MemberDeclarationSyntax oldMember)
        {
            return true;
        }

        string signature = Signature(element);

        return !(DocumentationSubjects.Documentation(oldMember)?.DescendantNodes().OfType<XmlElementSyntax>().Any(
            candidate => Signature(candidate) == signature
        ) ?? false);
    }

    private static string Signature(XmlElementSyntax element) => element.StartTag.Name.LocalName.ValueText + "|" +
        element.StartTag.Attributes.OfType<XmlNameAttributeSyntax>().FirstOrDefault()?.Identifier.Identifier.ValueText + "|" + DocumentationRuleEvaluation.XmlProse(
            element.ToFullString()
        );
}
