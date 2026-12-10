using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

internal sealed class TestChangeContractCoverageReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "tests.change-contract.coverage";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        4,
        "review-candidate",
        "review-candidate",
        "Review changed production contracts together with compiler-resolved test relationships."
    );

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions
    {
        get;
    } = [
        new("Q1", "Do available tests protect the materially changed behavior and relevant failure paths?")
    ];

    public string EscalationCondition => "Escalate to frontier when the observable contract or the available test evidence cannot be established from repository context.";

    public RuleModuleResult Evaluate(RuleContext context)
    {
        Dictionary<string, List<(Document Document, MemberDeclarationSyntax Node, ISymbol Symbol, string Path, string Reason)>> contracts = new(
            StringComparer.Ordinal
        );

        foreach (Document document in context.ScanDocuments.Where(RuleContext.IsEligibleSourceDocument))
        {
            SyntaxNode root = context.Root(document);
            SemanticModel model = context.SemanticModel(document);
            string path = context.RelativePath(document);

            foreach (MemberDeclarationSyntax declaration in root.DescendantNodes().OfType<MemberDeclarationSyntax>().Where(
                IsProductionContract
            ))
            {
                // A type is in scope through its own header; a member through its header and body. Changes elsewhere in the same file are not.
                string? reason = context.Admit(
                    document,
                    declaration,
                    "production contract changed",
                    node => node is BaseTypeDeclarationSyntax ? Projections.Header(node) : Projections.Tokens(node)
                );

                if (reason is null)
                {
                    continue;
                }

                ISymbol? symbol = GetDeclaredSymbol(model, declaration);

                if (symbol is null)
                {
                    continue;
                }

                string identity = context.ProjectIdentity(document) + "\0" + symbol.ToDisplayString(
                    SymbolDisplayFormat.CSharpErrorMessageFormat
                );

                if (!contracts.TryGetValue(identity, out var group))
                {
                    contracts[identity] = group = [];
                }

                group.Add((document, declaration, symbol, path, reason));
            }
        }

        List<ReviewSubject> subjects = new();

        foreach ((string identity, var group) in contracts)
        {
            var entries = group.OrderBy(entry => entry.Path, StringComparer.Ordinal).ThenBy(
                entry => entry.Node.SpanStart
            ).ToArray();

            var primary = entries[0];
            var lines = context.Tree(primary.Document).GetLineSpan(primary.Node.Span).Span;
            string name = primary.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
            string key = identity + "\0contract:" + name;

            ReviewItem item = new(
                primary.Path,
                lines.Start.Line + 1,
                lines.Start.Character + 1,
                name,
                "Changed compiler-resolved production contract; detailed test-reference relationships are resolved only for selected work.",
                primary.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
            );

            const string legitimate = "No one-to-one test mapping is required; integration or contract tests may protect the behavior. Same-type references to another member are not exact tests of this changed symbol.";
            ISymbol changed = primary.Symbol;

            ReviewAnchor[] partials = entries.Skip(1).Select(
                entry => ReviewRelationshipFacts.Anchor(
                    context,
                    context.Tree(entry.Document),
                    entry.Node.Span,
                    entry.Symbol,
                    "same-symbol-changed-partial-contract"
                )
            ).ToArray();

            subjects.Add(
                new ReviewSubject(
                    key,
                    item,
                    string.Join("; ", entries.Select(entry => entry.Reason).Distinct(StringComparer.Ordinal)),
                    RelatedAnchors: partials,
                    ObservedSignal: "Changed compiler-resolved production declaration; direct and indirect test relationships not yet materialized.",
                    LegitimateCase: legitimate,
                    PrimaryAnchor: new ReviewAnchor(
                        context.ProjectIdentity(primary.Document),
                        primary.Path,
                        lines.Start.Line + 1,
                        lines.Start.Character + 1,
                        name,
                        "changed-production-contract"
                    ),
                    Enrich: (_, selected) => EnrichProduction(selected, changed)
                )
            );
        }

        // Changed tests are inspected only in their reporting scope. Exact source references are
        // retained as evidence; broad type-level association is never described as exact coverage.
        foreach (Document document in context.ScanDocuments.Where(RuleContext.IsEligibleSourceDocument))
        {
            SyntaxNode root = context.Root(document);
            SemanticModel model = context.SemanticModel(document);
            string path = context.RelativePath(document);

            foreach (MethodDeclarationSyntax method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                string? testReason = context.Admit(document, method, "test changed", node => Projections.Tokens(node));

                if (testReason is null)
                {
                    continue;
                }

                if (model.GetDeclaredSymbol(method) is not IMethodSymbol testSymbol
                    || !TestAssertionEffectivenessReviewRuleModule.IsTest(testSymbol))
                {
                    continue;
                }

                Microsoft.CodeAnalysis.Text.LinePositionSpan lines = context.Tree(document).GetLineSpan(method.Span).Span;
                ISymbol[] referenced = References(method, model);

                ISymbol[] production = referenced.Where(
                    symbol => symbol.ContainingAssembly is not null
                        && !SymbolEqualityComparer.Default.Equals(
                            symbol.ContainingAssembly,
                            testSymbol.ContainingAssembly
                        )
                ).ToArray();

                if (production.Length == 0)
                {
                    continue;
                }

                string name = testSymbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

                ReviewAnchor[] referencedAnchors = ReviewRelationshipFacts.RelatedSymbols(
                    context,
                    production,
                    "compiler-resolved-production-reference-from-changed-test"
                );

                subjects.Add(
                    new ReviewSubject(
                        context.ProjectIdentity(document) + "\0test-contract:" + name,
                        new ReviewItem(
                            path,
                            lines.Start.Line + 1,
                            lines.Start.Character + 1,
                            name,
                            "Changed framework-recognized test with compiler-resolved references to production symbols; reference kind is listed in evidence.",
                            testSymbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                        ),
                        testReason,
                        RelatedAnchors: referencedAnchors,
                        ObservedSignal: "Changed framework-recognized test with compiler-resolved production reference(s); a reference alone does not establish what behavior the test protects.",
                        LegitimateCase: "A matching reference does not imply that the test protects every implementation detail or failure path.",
                        PrimaryAnchor: new ReviewAnchor(
                            context.ProjectIdentity(document),
                            path,
                            lines.Start.Line + 1,
                            lines.Start.Character + 1,
                            name,
                            "changed-test-contract"
                        )
                    )
                );
            }
        }

        return RuleModuleResult.Subjects(subjects);

        ReviewSubject EnrichProduction(ReviewSubject subject, ISymbol changedSymbol)
        {
            List<ReviewAnchor> direct = new();
            List<ReviewAnchor> sameTypeOtherMember = new();
            List<ReviewAnchor> containingTypeOnly = new();

            string changedKey = ReviewRelationshipFacts.KeyOf(changedSymbol);

            string? containerKey = changedSymbol.ContainingType is null
                ? null
                : ReviewRelationshipFacts.KeyOf(changedSymbol.ContainingType);

            // The recognized tests and their resolved references are enumerated once per command, then looked up for every candidate.
            foreach (TestReferenceFact test in TestReferenceFacts(context))
            {
                bool exact = test.References.Contains(changedKey);

                bool sibling = !exact
                    && containerKey is not null
                    && test.ReferencedContainers.Contains(containerKey);

                bool typeOnly = !exact
                    && !sibling
                    && containerKey is not null
                    && test.ReferencedTypes.Contains(containerKey);

                if (!exact
                    && !sibling
                    && !typeOnly)
                {
                    continue;
                }

                string relation = exact
                    ? "direct-exact-changed-symbol-reference"
                    : sibling
                        ? "same-containing-type-other-member-reference-not-exact"
                        : "containing-type-reference-only-indirect";

                ReviewAnchor anchor = ReviewRelationshipFacts.Anchor(
                    context,
                    test.Tree,
                    test.Span,
                    test.Symbol,
                    relation
                );

                (exact
                    ? direct
                    : sibling
                        ? sameTypeOtherMember
                        : containingTypeOnly).Add(anchor);
            }

            ReviewAnchor[] all = direct.Concat(sameTypeOtherMember).Concat(containingTypeOnly).Distinct().ToArray();
            string summary = $"Compiler-resolved test references: direct exact symbol={direct.Count}; same-type other member (not exact)={sameTypeOtherMember.Count}; containing-type only={containingTypeOnly.Count}; other integration/contract coverage remains unverified.";

            return subject with
            {
                RelatedAnchors = all,
                ObservedSignal = summary,
                EvidenceLimitation = "Compiler reference analysis does not prove test intent or enumerate integration/contract coverage with no direct symbol relationship."
            };
        }
    }

    private sealed record TestReferenceFact(
        SyntaxTree Tree,
        Microsoft.CodeAnalysis.Text.TextSpan Span,
        IMethodSymbol Symbol,
        HashSet<string> References,
        HashSet<string> ReferencedContainers,
        HashSet<string> ReferencedTypes
    );

    private static IReadOnlyList<TestReferenceFact> TestReferenceFacts(RuleContext context) =>
        context.Session.GetFact(
            ("relationship-index", "test-references"),
            () =>
            {
                context.CountRelationshipEnumeration("test-references");

                List<TestReferenceFact> facts = new();

                foreach (Project project in context.Session.Projects)
                {
                    Compilation compilation = context.Session.GetCompilation(project);

                    foreach (SyntaxTree tree in compilation.SyntaxTrees)
                    {
                        SemanticModel model = compilation.GetSemanticModel(tree);

                        foreach (MethodDeclarationSyntax testMethod in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
                        {
                            if (model.GetDeclaredSymbol(testMethod) is not IMethodSymbol test
                                || !TestAssertionEffectivenessReviewRuleModule.IsTest(test))
                            {
                                continue;
                            }

                            ISymbol[] references = References(testMethod, model);

                            facts.Add(
                                new TestReferenceFact(
                                    tree,
                                    testMethod.Span,
                                    test,
                                    references.Select(ReviewRelationshipFacts.KeyOf).ToHashSet(StringComparer.Ordinal),
                                    references.Where(reference => reference.ContainingType is not null).Select(
                                        reference => ReviewRelationshipFacts.KeyOf(reference.ContainingType)
                                    ).ToHashSet(
                                        StringComparer.Ordinal
                                    ),
                                    references.OfType<INamedTypeSymbol>().Select(ReviewRelationshipFacts.KeyOf).ToHashSet(
                                        StringComparer.Ordinal
                                    )
                                )
                            );
                        }
                    }
                }

                return (IReadOnlyList<TestReferenceFact>)facts;
            }
        );

    private static ISymbol[] References(MethodDeclarationSyntax method, SemanticModel model) =>
        method.DescendantNodes().OfType<IdentifierNameSyntax>()
        .Select(
            identifier => model.GetSymbolInfo(identifier).Symbol?.OriginalDefinition
        ).Where(
            symbol => symbol is not null
        ).Cast<ISymbol>()
        .Distinct(
            SymbolEqualityComparer.Default
        ).ToArray();

    private static bool IsProductionContract(MemberDeclarationSyntax declaration) =>
        declaration is MethodDeclarationSyntax
            or PropertyDeclarationSyntax
            or EventDeclarationSyntax
            or ConstructorDeclarationSyntax
            or ClassDeclarationSyntax
            or StructDeclarationSyntax
            or RecordDeclarationSyntax
            or InterfaceDeclarationSyntax;

    private static ISymbol? GetDeclaredSymbol(SemanticModel model, MemberDeclarationSyntax declaration) => declaration switch
    {
        BaseTypeDeclarationSyntax type => model.GetDeclaredSymbol(type),
        MethodDeclarationSyntax method => model.GetDeclaredSymbol(method),
        PropertyDeclarationSyntax property => model.GetDeclaredSymbol(property),
        EventDeclarationSyntax @event => model.GetDeclaredSymbol(@event),
        ConstructorDeclarationSyntax constructor => model.GetDeclaredSymbol(constructor),
        _ => null
    };
}
