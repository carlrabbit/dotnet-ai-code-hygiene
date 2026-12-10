using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Finds changed type responsibility clusters and preserves all partial declarations.</summary>
internal sealed class ResponsibilityCohesionReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "architecture.responsibility.cohesion";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        3,
        "review-candidate",
        "review-candidate",
        "Review changed type responsibility clusters without using size as a verdict."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [
        new("Q1", "Does the type have a coherent responsibility, or mix separable owners?")
    ];

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => "Escalate only when a material ownership or design decision cannot be resolved from current authority.";

    private sealed record Entry(
        Document Document,
        TypeDeclarationSyntax Node,
        INamedTypeSymbol Symbol,
        string Path,
        string? Reason
    );

    public RuleModuleResult Evaluate(RuleContext context)
    {
        // Partial declarations of one project-qualified type form one subject; every declaration is enumerated so the aggregate
        // projection is complete, while only the changed documents can put the type in scope.
        Dictionary<string, List<Entry>> groups = new(StringComparer.Ordinal);
        IReadOnlyList<Document> scope = context.ScanDocuments;
        HashSet<DocumentId> scoped = new(scope.Select(document => document.Id));

        foreach (Document document in scope)
        {
            if (!RuleContext.IsEligibleSourceDocument(document))
            {
                continue;
            }

            string path = context.RelativePath(document);
            SemanticModel? model = null;

            foreach (TypeDeclarationSyntax type in context.Root(document).DescendantNodes().OfType<TypeDeclarationSyntax>().Where(
                type => type is not InterfaceDeclarationSyntax
            ))
            {
                // Responsibility shape: member headers, state declarations and which members touch state, not method bodies or comments.
                string? reason = context.Admit(document, type, "responsibility shape changed", Shape);

                if (reason is null)
                {
                    continue;
                }

                model ??= context.SemanticModel(document);

                if (model.GetDeclaredSymbol(type) is not INamedTypeSymbol symbol)
                {
                    continue;
                }

                string identity = context.ProjectIdentity(document) + "\0type:" + symbol.ToDisplayString(
                    SymbolDisplayFormat.CSharpErrorMessageFormat
                );

                if (!groups.TryGetValue(identity, out var group))
                {
                    groups[identity] = group = [];
                }

                group.Add(new Entry(document, type, symbol, path, reason));
            }
        }

        List<ReviewSubject> subjects = new();

        foreach ((string identity, var group) in groups)
        {
            Entry[] entries = group.OrderBy(entry => entry.Path, StringComparer.Ordinal).ThenBy(
                entry => entry.Node.SpanStart
            ).ToArray();

            // Every other partial declaration (also in unchanged files) completes the cohesion evidence.
            ISymbol symbolOfGroup = entries[0].Symbol;
            List<(Document Document, TypeDeclarationSyntax Node)> allDeclarations = new();

            foreach (SyntaxReference reference in symbolOfGroup.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax() is TypeDeclarationSyntax node
                    && context.DocumentOf(reference.SyntaxTree) is Document owner)
                {
                    allDeclarations.Add((owner, node));
                }
            }

            bool hasState = allDeclarations.Any(
                entry => entry.Node.Members.OfType<FieldDeclarationSyntax>().Any()
                    || entry.Node.Members.OfType<PropertyDeclarationSyntax>().Any()
            );

            bool hasOperations = allDeclarations.Any(
                entry => entry.Node.Members.OfType<MethodDeclarationSyntax>().Any()
            );

            bool hasNested = allDeclarations.Any(entry => entry.Node.Members.OfType<TypeDeclarationSyntax>().Any());

            if (!(hasState && hasOperations) && !(
                hasNested
                && (hasState || hasOperations)
            ))
            {
                continue;
            }

            Entry primary = entries[0];
            var position = context.Tree(primary.Document).GetLineSpan(primary.Node.Span).StartLinePosition;
            string symbolName = primary.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

            string signal = "Compiler-resolved type combines persistent state and operations" + (hasNested
                ? " with at least one nested type owner"
                : "") +
                "; declaration count=" + allDeclarations.Count + ". Member counts are not scored.";

            const string legitimate = "Type size, member count, and the presence of multiple methods are not defects.";

            ReviewItem item = new(
                primary.Path,
                position.Line + 1,
                position.Character + 1,
                symbolName,
                "Candidate signal: " + signal,
                primary.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
            );

            ReviewAnchor[] partials = allDeclarations.Where(
                entry => entry.Document.Id != primary.Document.Id || entry.Node.Span != primary.Node.Span
            )
                .Select(
                    entry => ReviewRelationshipFacts.Anchor(
                        context,
                        context.Tree(entry.Document),
                        entry.Node.Span,
                        primary.Symbol,
                        "same-symbol-partial-type-declaration"
                    )
                ).ToArray();

            subjects.Add(
                new ReviewSubject(
                    identity,
                    item,
                    string.Join("; ", entries.Select(entry => entry.Reason).Distinct(StringComparer.Ordinal)),
                    RelatedAnchors: partials,
                    ObservedSignal: signal,
                    LegitimateCase: legitimate,
                    PrimaryAnchor: new ReviewAnchor(
                        context.ProjectIdentity(primary.Document),
                        primary.Path,
                        position.Line + 1,
                        position.Character + 1,
                        symbolName,
                        "changed-reporting-type"
                    ),
                    EvidenceLimitation: "Unchanged partial declarations outside loaded project source may not be available."
                )
            );
        }

        return RuleModuleResult.Subjects(subjects);
    }

    private static string Shape(SyntaxNode node)
    {
        if (node is not TypeDeclarationSyntax type)
        {
            return "";
        }

        List<string> parts = [Projections.Header(type)];

        foreach (MemberDeclarationSyntax member in type.Members)
        {
            switch (member)
            {
                case FieldDeclarationSyntax
                    or PropertyDeclarationSyntax
                    or EventFieldDeclarationSyntax
                    or TypeDeclarationSyntax:
                    parts.Add(Projections.Header(member));
                    break;
                case BaseMethodDeclarationSyntax method:
                    // A member's contribution is its header plus the identifiers of state it touches; the statements themselves are not.
                    parts.Add(
                        Projections.Header(method) + "{" + string.Join(
                            ",",
                            method.DescendantNodes().OfType<IdentifierNameSyntax>().Select(
                                identifier => identifier.Identifier.ValueText
                            ).Distinct(
                                StringComparer.Ordinal
                            ).Order(
                                StringComparer.Ordinal
                            )
                        ) + "}"
                    );

                    break;
            }
        }

        return string.Join("\u001f", parts);
    }
}
