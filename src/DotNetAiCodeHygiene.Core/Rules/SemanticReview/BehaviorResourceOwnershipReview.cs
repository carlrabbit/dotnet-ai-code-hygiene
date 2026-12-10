using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

internal sealed class BehaviorResourceOwnershipReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "behavior.resource.ownership";
    private const string Question = "Is the resource owner responsible for valid cleanup and propagation across lifecycle paths?";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        4,
        "review-candidate",
        "review-candidate",
        "Review changed acquisition, subscription, cancellation and cleanup paths."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [new("Q1", Question)];
    private const string EscalationText = "Escalate only when a missing or conflicting ownership/business boundary contract requires a policy decision. If external lifetime or borrowed ownership cannot be established, report uncertainty.";

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => EscalationText;

    public RuleModuleResult Evaluate(RuleContext context) =>
        RuleModuleResult.Subjects(
            BehaviorReviewSupport.Collect(
                context,
                "resource lifecycle",
                "Borrowed resources must not necessarily be disposed by their consumer.",
                IsResourceSignal,
                IsSyntacticSignal,
                refine: Refine,
                removalAffects: ReleaseRemovedFromOwner
            )
        );

    // A removed release (disposal, unsubscription, using) affects a surviving acquisition only when it released that same resource:
    // the receiver or event expression names the surviving allocation target or subscription.
    private static bool ReleaseRemovedFromOwner(SyntaxNode removed, SyntaxNode surviving)
    {
        string? released = removed switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } call when member.Name.Identifier.ValueText is "Dispose"
                or "DisposeAsync"
                or "Cancel" => member.Expression.ToString(),
            AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.SubtractAssignmentExpression) => assignment.Left.ToString(),
            UsingStatementSyntax scope => scope.Declaration?.Variables.FirstOrDefault()?.Identifier.ValueText ?? scope.Expression?.ToString(),
            LocalDeclarationStatementSyntax declaration when declaration.UsingKeyword != default => declaration.Declaration.Variables.FirstOrDefault()?.Identifier.ValueText,
            _ => null
        };

        if (released is null)
        {
            return false;
        }

        string? acquired = surviving switch
        {
            AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.AddAssignmentExpression) => assignment.Left.ToString(),
            ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax => surviving.Ancestors().OfType<VariableDeclaratorSyntax>().FirstOrDefault()?.Identifier.ValueText
                ?? (surviving.Parent as AssignmentExpressionSyntax)?.Left.ToString(),
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } when member.Name.Identifier.ValueText == "Register" => member.Expression.ToString(),
            _ => null
        };

        return acquired is not null && acquired == released;
    }

    private static bool IsSyntacticSignal(SyntaxNode node) => node switch
    {
        UsingStatementSyntax
            or ObjectCreationExpressionSyntax
            or ImplicitObjectCreationExpressionSyntax => true,
        LocalDeclarationStatementSyntax declaration => declaration.UsingKeyword != default,
        InvocationExpressionSyntax invocation => (invocation.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.ValueText is "Dispose"
            or "DisposeAsync"
            or "Cancel"
            or "Register",
        AssignmentExpressionSyntax assignment => assignment.IsKind(SyntaxKind.AddAssignmentExpression)
            || assignment.IsKind(SyntaxKind.SubtractAssignmentExpression),
        _ => false
    };

    private static ReviewSubject Refine(
        RuleContext context,
        Document document,
        SemanticModel model,
        SyntaxNode node,
        ISymbol? owner,
        ReviewSubject subject
    )
    {
        string observed = node switch
        {
            AssignmentExpressionSyntax assignment => "Compiler-resolved event " + model.GetSymbolInfo(assignment.Left).Symbol?.ToDisplayString(
                SymbolDisplayFormat.CSharpErrorMessageFormat
            ) +
                (assignment.IsKind(SyntaxKind.AddAssignmentExpression) ? " subscription (+=)" : " unsubscription (-=)"),
            ObjectCreationExpressionSyntax allocation => "Compiler-resolved resource allocation type: " + model.GetTypeInfo(
                allocation
            ).Type?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
            InvocationExpressionSyntax invocation => "Compiler-resolved lifecycle invocation: " + model.GetSymbolInfo(
                invocation
            ).Symbol?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
            _ => "Explicit using/await using lifecycle construct"
        };

        return subject with
        {
            ObservedSignal = observed + "; other lifecycle paths, exception propagation and external ownership are not inferred.",
            EvidenceLimitation = "Only same-owner source operations are included; exceptional, cancellation, and external ownership paths may remain unknown.",
            Enrich = (_, selected) =>
            {
                SyntaxNode? ownerNode = BehaviorReviewSupport.OwnerNode(node);

                ReviewAnchor[] lifecycle = (ownerNode?.DescendantNodesAndSelf().Where(
                    candidate => IsSyntacticSignal(candidate) && IsResourceSignal(candidate, model)
                ) ?? [])
                    .Where(
                        candidate => !ReferenceEquals(candidate, node)
                    ).Select(
                        candidate =>
                            ReviewRelationshipFacts.Anchor(
                                context,
                                context.Tree(document),
                                candidate.Span,
                                candidate is InvocationExpressionSyntax call
                                    ? model.GetSymbolInfo(call).Symbol
                                    : candidate is ObjectCreationExpressionSyntax creation
                                        ? model.GetTypeInfo(creation).Type
                                        : null,
                                "related-acquisition-use-or-release-in-owner"
                            )
                    ).Distinct().ToArray();

                return selected with
                {
                    RelatedAnchors = lifecycle
                };
            }
        };
    }

    private static bool IsResourceSignal(SyntaxNode node, SemanticModel model) => node switch
    {
        UsingStatementSyntax => true,
        LocalDeclarationStatementSyntax declaration when declaration.UsingKeyword != default => true,
        InvocationExpressionSyntax invocation when IsLifecycleInvocation(invocation, model) => true,
        AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.AddAssignmentExpression)
            || assignment.IsKind(SyntaxKind.SubtractAssignmentExpression)
            => model.GetSymbolInfo(assignment.Left).Symbol is IEventSymbol,
        ObjectCreationExpressionSyntax creation when model.GetTypeInfo(creation).Type is ITypeSymbol type
            && (IsDisposable(type) || type.ToDisplayString() == "System.Threading.CancellationTokenSource") => true,
        _ => false
    };

    private static bool IsLifecycleInvocation(InvocationExpressionSyntax invocation, SemanticModel model)
    {
        if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol method)
        {
            return false;
        }

        if (method.Name is not (
            "Dispose"
            or "DisposeAsync"
            or "Cancel"
            or "Register"
        ))
        {
            return false;
        }

        return IsDisposable(method.ContainingType)
            || IsDisposable(method.ReturnType)
            || method.ContainingType.ToDisplayString() == "System.Threading.CancellationTokenSource";
    }

    private static bool IsDisposable(ITypeSymbol type)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (current.AllInterfaces.Any(
                iface => iface.ToDisplayString() is "System.IDisposable" or "System.IAsyncDisposable"
            ))
            {
                return true;
            }
        }

        return false;
    }
}
