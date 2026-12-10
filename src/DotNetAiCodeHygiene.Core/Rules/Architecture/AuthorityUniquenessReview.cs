using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Finds related writes to version/configuration/materialization-like state.</summary>
internal sealed class AuthorityUniquenessReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "architecture.authority.uniqueness";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        3,
        "review-candidate",
        "review-candidate",
        "Review related configuration, version, and derived-state writes for source-of-truth clarity."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [
        new("Q1", "Is a derived value incorrectly treated as an independently authoritative choice?")
    ];

    private static readonly string[] StateMarkers = [
        "version",
        "config",
        "option",
        "snapshot",
        "cache",
        "derived",
        "materialized",
        "sourceoftruth"
    ];

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => "Escalate only when a material authority or state-provenance decision cannot be resolved from current authority.";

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
            var tree = context.Tree(document);
            SemanticModel? model = null;

            foreach (MethodDeclarationSyntax method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                // Cheap syntactic pre-filter: at least two assignments whose target text carries a state marker.
                if (method.DescendantNodes().OfType<AssignmentExpressionSyntax>().Count(
                    assignment => IsMarked(assignment)
                ) < 2)
                {
                    continue;
                }

                string? reason = context.Admit(document, method, "related state writes changed", Projection);

                if (reason is null)
                {
                    continue;
                }

                model ??= context.SemanticModel(document);

                var relatedWrites = method.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Select(
                        assignment => (Assignment: assignment, Target: model.GetSymbolInfo(assignment.Left).Symbol)
                    )
                    .Where(
                        pair => pair.Target is IFieldSymbol or IPropertySymbol
                            && StateMarkers.Any(
                                marker => pair.Target.Name.Contains(marker, StringComparison.OrdinalIgnoreCase)
                            )
                    )
                    .ToArray();

                if (relatedWrites.Select(pair => pair.Target).Distinct(SymbolEqualityComparer.Default).Count() < 2)
                {
                    continue;
                }

                IMethodSymbol? symbol = model.GetDeclaredSymbol(method) as IMethodSymbol;

                if (symbol is null)
                {
                    continue;
                }

                string[] names = relatedWrites.Select(
                    pair => pair.Target!.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                ).Distinct(
                    StringComparer.Ordinal
                ).Order(
                    StringComparer.Ordinal
                ).ToArray();

                ISymbol[] provenance = relatedWrites.SelectMany(
                    pair => pair.Assignment.Right.DescendantNodesAndSelf()
                        .OfType<IdentifierNameSyntax>().Select(
                            identifier => model.GetSymbolInfo(identifier).Symbol
                        )
                )
                    .Where(
                        value => value is IParameterSymbol
                            or IFieldSymbol
                            or IPropertySymbol
                    ).Cast<ISymbol>()
                    .Distinct(
                        SymbolEqualityComparer.Default
                    ).ToArray();

                var pos = tree.GetLineSpan(method.Span).StartLinePosition;

                string id = context.ProjectIdentity(document) + "\0" + path + "\0" + symbol.ToDisplayString(
                    SymbolDisplayFormat.CSharpErrorMessageFormat
                );

                string signal = "One method writes multiple compiler-resolved configuration/version/materialization-like state members: " + string.Join(
                    ", ",
                    names
                ) +
                    "; direct right-hand-side provenance symbols: " + (provenance.Length == 0
                        ? "none resolved"
                        : string.Join(
                            ", ",
                            provenance.Select(
                                value => value.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                            ).Order(
                                StringComparer.Ordinal
                            )
                        )) +
                    ". No transitive dataflow is claimed.";

                const string legitimate = "Caches, snapshots, and versioned materializations can be correct when provenance and invalidation are explicit.";

                ReviewItem item = new(
                    path,
                    pos.Line + 1,
                    pos.Character + 1,
                    symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                    "Candidate signal: " + signal,
                    symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                );

                ReviewAnchor[] anchors = relatedWrites.Select(
                    pair => ReviewRelationshipFacts.Anchor(
                        context,
                        tree,
                        pair.Assignment.Left.Span,
                        pair.Target,
                        "related-authoritative-or-derived-state-write"
                    )
                )
                    .Concat(
                        ReviewRelationshipFacts.RelatedSymbols(context, provenance, "direct-right-hand-side-provenance")
                    )
                    .Distinct().ToArray();

                subjects.Add(
                    new(
                        id,
                        item,
                        reason,
                        RelatedAnchors: anchors,
                        ObservedSignal: signal,
                        LegitimateCase: legitimate,
                        PrimaryAnchor: new(
                            context.ProjectIdentity(document),
                            path,
                            pos.Line + 1,
                            pos.Character + 1,
                            symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                            "primary changed/reporting method"
                        ),
                        EvidenceLimitation: provenance.Length == 0
                            ? "Direct source provenance from the related state writes could not be resolved; no derived-value relationship is asserted."
                            : null
                    )
                );
            }
        }

        return RuleModuleResult.Subjects(subjects);
    }

    private static bool IsMarked(AssignmentExpressionSyntax assignment) =>
        StateMarkers.Any(marker => assignment.Left.ToString().Contains(marker, StringComparison.OrdinalIgnoreCase));

    // The method header and the related writes (not unrelated statements) define the authority-relevant shape.
    private static string Projection(SyntaxNode node) =>
        node is MethodDeclarationSyntax method
            ? Projections.Header(method) + "|" + string.Join(
                "\u001f",
                method.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(IsMarked).Select(Projections.Tokens)
            )
            : "";
}
