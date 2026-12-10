using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Reviews changed abstraction decisions with selected-only implementation/consumer context.</summary>
internal sealed class AbstractionNecessityReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "architecture.abstraction.necessity";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        3,
        "review-candidate",
        "review-candidate",
        "Review changed abstractions against current contracts and variability."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [
        new("Q1", "Does it serve a current contract, boundary, side effect or meaningful variability?")
    ];

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => "Escalate only when a material contract or design decision cannot be resolved from current authority.";

    private sealed record Entry(
        Document Document,
        SyntaxNode Node,
        ISymbol Symbol,
        string Reason
    );

    public RuleModuleResult Evaluate(RuleContext context)
    {
        // One group per project-qualified symbol: partial declarations and implementation-triggered entries share it.
        Dictionary<string, List<Entry>> groups = new(StringComparer.Ordinal);
        Dictionary<Document, SemanticModel> models = new();

        SemanticModel ModelOf(Document document) =>
            models.TryGetValue(document, out SemanticModel? model)
                ? model
                : models[document] = context.SemanticModel(document);

        foreach (Document document in context.ScanDocuments)
        {
            if (!RuleContext.IsEligibleSourceDocument(document))
            {
                continue;
            }

            SyntaxNode root = context.Root(document);

            foreach (SyntaxNode node in root.DescendantNodes().Where(IsCandidateShape))
            {
                if (TryAbstraction(context, document, node, ModelOf(document)) is not ISymbol symbol)
                {
                    continue;
                }

                // A contract change (header, base list, type parameters, public member signatures) puts the abstraction in scope; body edits do not.
                string? reason = context.Admit(document, node, "abstraction contract changed", Projections.Contract);

                if (reason is not null)
                {
                    Add(groups, context, document, node, symbol, reason);
                }
            }
        }

        if (context.IsDifferential)
        {
            // A changed base list can put an unchanged abstraction in scope through its changed implementation.
            foreach (Document document in context.ScanDocuments)
            {
                if (!RuleContext.IsEligibleSourceDocument(document))
                {
                    continue;
                }

                foreach (BaseTypeDeclarationSyntax implementation in context.Root(document).DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(
                    type => type.BaseList is not null
                ))
                {
                    if (context.Admit(
                        document,
                        implementation,
                        "base list changed",
                        node => Projections.Tokens(((BaseTypeDeclarationSyntax)node).BaseList)
                    ) is null)
                    {
                        continue;
                    }

                    SemanticModel model = ModelOf(document);

                    foreach (BaseTypeSyntax baseType in implementation.BaseList!.Types)
                    {
                        if (model.GetTypeInfo(baseType.Type).Type is not INamedTypeSymbol baseSymbol)
                        {
                            continue;
                        }

                        INamedTypeSymbol definition = baseSymbol.OriginalDefinition;

                        foreach (SyntaxReference reference in definition.DeclaringSyntaxReferences)
                        {
                            if (context.DocumentOf(reference.SyntaxTree) is not Document declaringDocument
                                || !RuleContext.IsEligibleSourceDocument(declaringDocument))
                            {
                                continue;
                            }

                            SyntaxNode declaration = reference.GetSyntax();

                            if (TryAbstraction(context, declaringDocument, declaration, ModelOf(declaringDocument)) is not ISymbol symbol)
                            {
                                continue;
                            }

                            Add(
                                groups,
                                context,
                                declaringDocument,
                                declaration,
                                symbol,
                                "implementation base list changed (" + implementation.Identifier.ValueText + ")"
                            );
                        }
                    }
                }
            }
        }

        List<ReviewSubject> subjects = new();

        foreach ((string key, List<Entry> group) in groups)
        {
            Entry primary = group.OrderBy(entry => context.RelativePath(entry.Document), StringComparer.Ordinal).ThenBy(
                entry => entry.Node.SpanStart
            ).First();

            SyntaxTree tree = context.Tree(primary.Document);
            var position = tree.GetLineSpan(primary.Node.Span).StartLinePosition;
            string path = context.RelativePath(primary.Document);
            string symbolName = primary.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

            string signal = primary.Symbol is INamedTypeSymbol { TypeKind: TypeKind.Interface }
                ? "Declared interface contract"
                :
                primary.Symbol.IsAbstract && primary.Symbol is INamedTypeSymbol { TypeParameters.Length: > 0 }
                    ? "Declared abstract generic type contract"
                    :
                primary.Symbol.IsAbstract
                    ? "Declared abstract contract"
                    : primary.Symbol is IMethodSymbol { TypeParameters.Length: > 0 }
                        ? "Generic factory abstraction method"
                        :
                    "Factory-shaped method with abstract/delegate return contract";

            ReviewItem item = new(
                path,
                position.Line + 1,
                position.Character + 1,
                symbolName,
                "Candidate signal: " + signal + ". Related implementation and consumer resolution is performed for selected work.",
                primary.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
            );

            const string legitimate = "A one-implementation interface may legitimately isolate a persistence, transport, or public contract.";
            ISymbol capturedSymbol = primary.Symbol;

            subjects.Add(
                new ReviewSubject(
                    key,
                    item,
                    string.Join("; ", group.Select(entry => entry.Reason).Distinct(StringComparer.Ordinal)),
                    ObservedSignal: signal,
                    LegitimateCase: legitimate,
                    PrimaryAnchor: new(
                        context.ProjectIdentity(primary.Document),
                        path,
                        position.Line + 1,
                        position.Character + 1,
                        symbolName,
                        "changed-abstraction-contract"
                    ),
                    Enrich: (_, selected) => Enrich(selected, capturedSymbol, signal)
                )
            );
        }

        return RuleModuleResult.Subjects(subjects);

        ReviewSubject Enrich(
            ReviewSubject subject,
            ISymbol abstraction,
            string signal
        )
        {
            List<ReviewAnchor> related = new();

            related.AddRange(
                ReviewRelationshipFacts.Declarations(context, abstraction, "compiler-resolved-abstraction-declaration")
            );

            if (abstraction is INamedTypeSymbol named)
            {
                related.AddRange(ReviewRelationshipFacts.InterfaceImplementations(context, named));
                related.AddRange(ReviewRelationshipFacts.TypeConsumers(context, named));
            }
            else if (abstraction is IMethodSymbol contractMethod)
            {
                related.AddRange(ReviewRelationshipFacts.Callers(context, contractMethod));

                if (contractMethod.ReturnType is INamedTypeSymbol factoryContract)
                {
                    related.AddRange(
                        ReviewRelationshipFacts.Declarations(
                            context,
                            factoryContract,
                            "factory-returned-abstraction-contract"
                        )
                    );

                    related.AddRange(ReviewRelationshipFacts.InterfaceImplementations(context, factoryContract));
                    related.AddRange(ReviewRelationshipFacts.TypeConsumers(context, factoryContract));
                }
            }

            return subject with
            {
                RelatedAnchors = related.Distinct().ToArray(),
                ObservedSignal = signal + "; compiler-resolved implementation/consumer relationship anchors: " + related.Count +
                    "; unresolved external/reflection/dynamic users are not inferred.",
                EvidenceLimitation = related.Count == 0
                    ? "No source-backed implementation or consumer was resolved in loaded project context; external, reflection, and dynamic use remains unknown."
                    : null
            };
        }
    }

    private static bool IsCandidateShape(SyntaxNode node) =>
        node is InterfaceDeclarationSyntax
            or ClassDeclarationSyntax
            or StructDeclarationSyntax
            or RecordDeclarationSyntax
            or MethodDeclarationSyntax;

    private static ISymbol? TryAbstraction(
        RuleContext context,
        Document document,
        SyntaxNode node,
        SemanticModel model
    )
    {
        if (!IsCandidateShape(node))
        {
            return null;
        }

        ISymbol? symbol = node switch
        {
            BaseTypeDeclarationSyntax type => model.GetDeclaredSymbol(type),
            MethodDeclarationSyntax method => model.GetDeclaredSymbol(method),
            _ => null
        };

        if (symbol is null)
        {
            return null;
        }

        bool genericAbstraction = symbol is INamedTypeSymbol { TypeParameters.Length: > 0, IsAbstract: true }
            || symbol is IMethodSymbol { TypeParameters.Length: > 0, ReturnType: INamedTypeSymbol { TypeKind: TypeKind.Interface
                or TypeKind.Delegate } };

        bool abstraction = node is InterfaceDeclarationSyntax
            || symbol.IsAbstract
            || genericAbstraction;

        bool factory = node is MethodDeclarationSyntax methodNode
            && model.GetTypeInfo(methodNode.ReturnType).Type is INamedTypeSymbol { TypeKind: TypeKind.Interface
                or TypeKind.Delegate }
                or { IsAbstract: true };

        return abstraction || factory ? symbol : null;
    }

    private static void Add(
        Dictionary<string, List<Entry>> groups,
        RuleContext context,
        Document document,
        SyntaxNode node,
        ISymbol symbol,
        string reason
    )
    {
        string key = context.ProjectIdentity(document) + "\0symbol:" + symbol.ToDisplayString(
            SymbolDisplayFormat.CSharpErrorMessageFormat
        );

        if (!groups.TryGetValue(key, out List<Entry>? group))
        {
            groups[key] = group = [];
        }

        if (!group.Any(entry => entry.Document.Id == document.Id && entry.Node.Span == node.Span))
        {
            group.Add(new Entry(document, node, symbol, reason));
        }
    }
}
