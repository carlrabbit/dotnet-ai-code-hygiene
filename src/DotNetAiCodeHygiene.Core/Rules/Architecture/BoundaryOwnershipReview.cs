using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Finds changed public boundaries and calls crossing project assembly boundaries.</summary>
internal sealed class BoundaryOwnershipReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "architecture.boundary.ownership";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        2,
        "review-candidate",
        "review-candidate",
        "Review changed consumer-to-provider and public-contract ownership."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [
        new("Q1", "Does the operation use the component/public contract that owns the behavior and authority?")
    ];

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => "Escalate only when a material ownership, interface, or design decision cannot be resolved from current authority.";

    public RuleModuleResult Evaluate(RuleContext context)
    {
        List<ReviewSubject> subjects = new();

        foreach (Document document in context.ScanDocuments)
        {
            if (!RuleContext.IsEligibleSourceDocument(document))
            {
                continue;
            }

            string path = context.RelativePath(document);
            var root = context.Root(document);
            var model = context.SemanticModel(document);
            var tree = context.Tree(document);

            foreach (SyntaxNode node in root.DescendantNodes().Where(
                n => n is BaseTypeDeclarationSyntax
                    or MethodDeclarationSyntax
                    or PropertyDeclarationSyntax
                    or InvocationExpressionSyntax
            ))
            {
                ISymbol? symbol = node switch
                {
                    BaseTypeDeclarationSyntax t => model.GetDeclaredSymbol(t),
                    MethodDeclarationSyntax m => model.GetDeclaredSymbol(m),
                    PropertyDeclarationSyntax p => model.GetDeclaredSymbol(p),
                    InvocationExpressionSyntax i => model.GetSymbolInfo(i).Symbol,
                    _ => null
                };

                bool publicBoundary = node is not InvocationExpressionSyntax
                    && symbol is not null
                    && symbol.DeclaredAccessibility is Accessibility.Public
                        or Accessibility.Protected
                        or Accessibility.ProtectedOrInternal;

                ISymbol? target = node is InvocationExpressionSyntax ? symbol : null;

                Document? targetDocument = target?.Locations.Where(
                    location => location.IsInSource && location.SourceTree is not null
                )
                    .Select(
                        location => context.DocumentOf(location.SourceTree!)
                    ).FirstOrDefault(
                        candidate => candidate is not null
                    );

                bool crossProject = targetDocument is not null
                    && target is not null
                    && !string.Equals(
                        context.ProjectIdentity(targetDocument),
                        context.ProjectIdentity(document),
                        StringComparison.Ordinal
                    )
                    && !SymbolEqualityComparer.Default.Equals(
                        target.ContainingAssembly,
                        model.Compilation.Assembly
                    );

                if (!publicBoundary && !crossProject)
                {
                    continue;
                }

                // A public declaration is in scope through its header; a cross-project call through its own edit or a changed provider contract.
                string? reason = publicBoundary
                    ? context.Admit(document, node, "public boundary changed", Projections.Header)
                    : context.AdmitEdit(document, node.Span, "cross-project call changed") ?? (context.ContractChanged(
                        target
                    )
                        ? "provider contract changed"
                        : null);

                if (reason is null)
                {
                    continue;
                }

                symbol ??= target;

                if (symbol is null)
                {
                    continue;
                }

                var pos = tree.GetLineSpan(node.Span).StartLinePosition;

                string targetInfo = crossProject
                    ? "Cross-assembly target: " + target!.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) + " [" + target!.ContainingAssembly.Identity.Name + "]."
                    : "Changed externally visible declaration boundary.";

                string id = context.ProjectIdentity(document) + "\0" + path + "\0" + node.RawKind + "\0" + symbol.ToDisplayString(
                    SymbolDisplayFormat.CSharpErrorMessageFormat
                ) + "\0" + pos.Line;

                string legitimate = "A legitimate application composition root may coordinate several components.";

                ReviewItem item = new(
                    path,
                    pos.Line + 1,
                    pos.Character + 1,
                    symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                    "Candidate signal: " + targetInfo,
                    symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                );

                ReviewAnchor[] related = [];

                if (crossProject
                    && target is not null
                    && targetDocument is not null
                    && target.Locations.FirstOrDefault(
                        location => location.IsInSource && location.SourceTree is not null
                    ) is Location targetLocation)
                {
                    var targetPos = targetLocation.GetLineSpan().StartLinePosition;

                    related = [
                        new ReviewAnchor(
                            context.ProjectIdentity(targetDocument),
                            context.RelativePath(targetDocument),
                            targetPos.Line + 1,
                            targetPos.Character + 1,
                            target.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                            "compiler-resolved-provider-contract-or-symbol"
                        )
                    ];
                }

                subjects.Add(
                    new(
                        id,
                        item,
                        reason,
                        RelatedAnchors: related,
                        ObservedSignal: targetInfo,
                        LegitimateCase: legitimate,
                        PrimaryAnchor: new(
                            context.ProjectIdentity(document),
                            path,
                            pos.Line + 1,
                            pos.Character + 1,
                            symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                            "primary changed/reporting side"
                        )
                    )
                );
            }
        }

        return RuleModuleResult.Subjects(subjects);
    }
}
