using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Finds changed public boundaries and calls crossing project assembly boundaries.</summary>
internal sealed class BoundaryOwnershipReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "architecture.boundary.ownership";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        3,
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

        context.NoteDeletedMethods(RuleId);

        // Every eligible document is enumerated: an unchanged consumer is in scope when the contract of the provider it calls changed,
        // so there only calls whose invoked name matches a changed contract are resolved by the compiler.
        foreach (Document document in context.Documents)
        {
            if (!RuleContext.IsEligibleSourceDocument(document))
            {
                continue;
            }

            string path = context.RelativePath(document);
            var root = context.Root(document);
            var model = context.SemanticModel(document);
            var tree = context.Tree(document);

            bool unchanged = context.IsDifferential && !context.Facts!.IsChanged(document);

            foreach (SyntaxNode node in root.DescendantNodes().Where(
                n => unchanged
                    ? n is InvocationExpressionSyntax call
                        && context.ChangedMethodContractNames().Contains(RuleContext.InvokedName(call))
                    : n is BaseTypeDeclarationSyntax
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

                // The provider's project is resolved from its declaring syntax, which follows a project reference to the originating project.
                string? providerProject = target is null
                    ? null
                    : ReviewRelationshipFacts.SourceProjectOf(context, target);

                bool crossProject = providerProject is not null
                    && !string.Equals(providerProject, context.ProjectIdentity(document), StringComparison.Ordinal);

                if (!publicBoundary && !crossProject)
                {
                    continue;
                }

                // A public declaration is in scope through its header; a cross-project call through its own edit or a changed provider contract.
                string? reason = publicBoundary
                    ? context.Admit(document, node, "public boundary changed", Projections.Header)
                    : context.AdmitEdit(document, node.Span, "cross-project call changed");

                bool viaProvider = reason is null
                    && crossProject
                    && context.ContractChanged(target);

                if (viaProvider)
                {
                    reason = "provider contract changed (" + target!.Name + ")";
                }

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

                ReviewAnchor consumer = new(
                    context.ProjectIdentity(document),
                    path,
                    pos.Line + 1,
                    pos.Character + 1,
                    symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                    viaProvider ? "unchanged-consumer-subject" : "primary changed/reporting side"
                );

                ReviewAnchor? provider = crossProject
                    ? ReviewRelationshipFacts.Declarations(
                        context,
                        target,
                        viaProvider
                            ? "changed-provider-contract"
                            : "compiler-resolved-provider-contract-or-symbol"
                    ).FirstOrDefault()
                    : null;

                if (viaProvider && provider is not null)
                {
                    related = [consumer];
                }
                else if (provider is not null)
                {
                    related = [provider];
                }

                subjects.Add(
                    new(
                        id,
                        item,
                        reason,
                        RelatedAnchors: related,
                        ObservedSignal: targetInfo,
                        LegitimateCase: legitimate,
                        PrimaryAnchor: viaProvider && provider is not null ? provider : consumer
                    )
                );
            }
        }

        return RuleModuleResult.Subjects(subjects);
    }
}
