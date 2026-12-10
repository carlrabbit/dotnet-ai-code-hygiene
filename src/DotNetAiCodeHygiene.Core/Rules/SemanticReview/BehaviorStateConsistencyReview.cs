using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

internal sealed class BehaviorStateConsistencyReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "behavior.state.consistency";
    private const string Question = "Could stale results or state updates apply to the wrong active context?";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        3,
        "review-candidate",
        "review-candidate",
        "Review changed asynchronous and mutable state transitions for context-sensitive updates."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [new("Q1", Question)];
    private const string EscalationText = "Escalate a missing or conflicting business, security, or data-boundary state contract to the planner. Unsupported runtime scheduling or callback context remains uncertain.";

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => EscalationText;

    public RuleModuleResult Evaluate(RuleContext context)
    {
        List<ReviewSubject> subjects = new();

        foreach (Document document in context.ScanDocuments)
        {
            if (!RuleContext.IsEligibleSourceDocument(document))
            {
                continue;
            }

            SyntaxNode root = context.Root(document);
            SemanticModel? model = null;
            Dictionary<string, int> ordinals = new(StringComparer.Ordinal);

            foreach (MethodDeclarationSyntax method in root.DescendantNodes().OfType<MethodDeclarationSyntax>().OrderBy(
                candidate => candidate.SpanStart
            ))
            {
                bool async = method.Modifiers.Any(token => token.ValueText == "async");

                bool asyncState = async
                    && method.DescendantNodes().OfType<AwaitExpressionSyntax>().Any()
                    && method.DescendantNodes().Any(IsStateMutation);

                bool contextualName = method.Identifier.ValueText.Contains("Cache", StringComparison.OrdinalIgnoreCase)
                    || method.Identifier.ValueText.Contains("Select", StringComparison.OrdinalIgnoreCase)
                    || method.Identifier.ValueText.Contains("Context", StringComparison.OrdinalIgnoreCase)
                    || method.Identifier.ValueText.Contains("Request", StringComparison.OrdinalIgnoreCase);

                bool eventCallback = method.ParameterList.Parameters.Any(
                    parameter => parameter.Type?.ToString().Contains("EventArgs", StringComparison.Ordinal) == true
                )
                    && method.DescendantNodes().Any(IsStateMutation);

                if (!asyncState
                    && !eventCallback
                    && !(contextualName && method.DescendantNodes().Any(IsStateMutation)))
                {
                    continue;
                }

                // The transition is the async/await shape and the state writes; unrelated body edits do not change it.
                string? reason = context.Admit(document, method, "async/state transition changed", Transition);

                if (reason is null)
                {
                    continue;
                }

                model ??= context.SemanticModel(document);

                ISymbol? owner = model.GetDeclaredSymbol(method);

                ReviewSubject subject = BehaviorReviewSupport.Create(
                    context,
                    document,
                    method,
                    owner,
                    "asynchronous/state transition",
                    "Sequential code or isolated concurrent operations need no extra cancellation machinery.",
                    ordinals,
                    reason
                );

                AssignmentExpressionSyntax[] writes = method.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(
                    IsStateMutation
                ).ToArray();

                ISymbol[] stateTargets = writes.Select(write => model.GetSymbolInfo(write.Left).Symbol).Where(
                    symbol => symbol is not null
                ).Cast<ISymbol>()
                    .Distinct(
                        SymbolEqualityComparer.Default
                    ).ToArray();

                SemanticModel resolved = model;

                subjects.Add(
                    subject with
                    {
                        ObservedSignal = "Asynchronous/context-sensitive method; compiler-resolved state target(s): " +
                            (stateTargets.Length == 0
                                ? "none resolved"
                                : string.Join(
                                    ", ",
                                    stateTargets.Select(
                                        target => target.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                                    ).Order(
                                        StringComparer.Ordinal
                                    )
                                )) +
                            "; mechanically observed trigger: " + (asyncState
                                ? "async+await+state mutation"
                                : eventCallback
                                    ? "EventArgs callback+state mutation"
                                    : "context-like method name+state mutation") +
                            "; await count=" + method.DescendantNodes().OfType<AwaitExpressionSyntax>().Count() + ". Scheduler behavior is not inferred.",
                        Enrich = (_, selected) => selected with
                        {
                            RelatedAnchors = stateTargets.SelectMany(
                                target => ReviewRelationshipFacts.Declarations(context, target, "mutated-state-owner")
                            )
                                .Concat(
                                    writes.Select(
                                        write => ReviewRelationshipFacts.Anchor(
                                            context,
                                            context.Tree(document),
                                            write.Span,
                                            resolved.GetSymbolInfo(write.Left).Symbol,
                                            "state-transition-write"
                                        )
                                    )
                                ).Distinct().ToArray()
                        },
                        EvidenceLimitation = stateTargets.Length == 0
                            ? "No compiler-resolved mutable state target was found in the selected transition; runtime context/state remains unknown."
                            : null
                    }
                );
            }
        }

        return RuleModuleResult.Subjects(subjects);
    }

    private static string Transition(SyntaxNode node)
    {
        if (node is not MethodDeclarationSyntax method)
        {
            return "";
        }

        return Projections.Header(method) + "|awaits=" + method.DescendantNodes().OfType<AwaitExpressionSyntax>().Count() + "|" +
            string.Join("\u001f", method.DescendantNodes().Where(IsStateMutation).Select(Projections.Tokens));
    }

    private static bool IsStateMutation(SyntaxNode node) =>
        node is AssignmentExpressionSyntax assignment
            && assignment.Kind() is SyntaxKind.SimpleAssignmentExpression
                or SyntaxKind.AddAssignmentExpression
                or SyntaxKind.SubtractAssignmentExpression;
}
