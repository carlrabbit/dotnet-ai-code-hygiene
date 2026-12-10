using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

internal sealed class BehaviorErrorContractReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "behavior.error.contract";
    private const string Question = "Can a failure be misrepresented as success, denial or a different business outcome?";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        4,
        "review-candidate",
        "review-candidate",
        "Review changed failure-to-outcome paths using compiler-backed source signals."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [new("Q1", Question)];
    private const string EscalationText = "Escalate only when a missing or conflicting business, security, or data-boundary contract requires a policy decision. If runtime context is unavailable, report uncertainty rather than inventing an outcome.";

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => EscalationText;

    public RuleModuleResult Evaluate(RuleContext context) =>
        RuleModuleResult.Subjects(
            BehaviorReviewSupport.Collect(
                context,
                "failure/outcome path",
                "Intentional domain fallbacks and handled expected errors may be correct.",
                IsFailureOutcomeSignal,
                IsSyntacticSignal,
                removalAffects: RemovedHandlerAffects
            )
        );

    // Syntactic superset of the compiler-confirmed predicate; the only form comparable on the old text.
    private static bool IsSyntacticSignal(SyntaxNode node) => node switch
    {
        CatchClauseSyntax
            or ThrowExpressionSyntax
            or CatchFilterClauseSyntax => true,
        ConditionalExpressionSyntax conditional => conditional.WhenTrue is ThrowExpressionSyntax
            || conditional.WhenFalse is ThrowExpressionSyntax,
        BinaryExpressionSyntax binary => binary.IsKind(SyntaxKind.CoalesceExpression),
        InvocationExpressionSyntax invocation => InvokedName(invocation) is "Retry"
            or "RetryAsync"
            or "Fallback"
            or "FallbackAsync"
            or "ToResult"
            or "ToError"
            or "ToFailure"
            or "FromException"
            or "MapError"
            or "MapFailure"
            or "HandleException",
        _ => false
    };

    // A removed catch affects a surviving one only through the same old try: the survivor is a broader handler that followed it,
    // so failures the removed clause used to handle now flow into the survivor. An unrelated removed catch affects nothing.
    private static bool RemovedHandlerAffects(SyntaxNode removed, SyntaxNode surviving)
    {
        if (removed is not CatchClauseSyntax { Parent: TryStatementSyntax oldTry } removedCatch
            || surviving is not CatchClauseSyntax survivor
            || !IsBroadHandler(survivor))
        {
            return false;
        }

        string survivorText = Projections.Tokens(survivor);
        int removedIndex = oldTry.Catches.IndexOf(removedCatch);

        return oldTry.Catches.Select((handler, index) => (handler, index)).Any(
            pair => pair.index > removedIndex && Projections.Tokens(pair.handler) == survivorText
        );
    }

    private static bool IsBroadHandler(CatchClauseSyntax handler) =>
        handler.Declaration is null
            || handler.Declaration.Type.ToString() is "Exception"
                or "System.Exception"
                or "object"
                or "System.Object";

    private static string InvokedName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        GenericNameSyntax generic => generic.Identifier.ValueText,
        _ => ""
    };

    private static bool IsFailureOutcomeSignal(SyntaxNode node, SemanticModel model) => node switch
    {
        CatchClauseSyntax => true,
        ThrowExpressionSyntax => true,
        CatchFilterClauseSyntax => true,
        ConditionalExpressionSyntax conditional => conditional.WhenTrue is ThrowExpressionSyntax
            || conditional.WhenFalse is ThrowExpressionSyntax,
        BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.CoalesceExpression)
            && IsObservableFallback(binary, model) => true,
        InvocationExpressionSyntax invocation => IsOutcomeConversionOrRetry(invocation, model),
        _ => false
    };

    private static bool IsObservableFallback(BinaryExpressionSyntax binary, SemanticModel model) =>
        binary.Right is ThrowExpressionSyntax
            || binary.Right.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(
                invocation =>
                    model.GetSymbolInfo(invocation).Symbol is IMethodSymbol method
                        && LooksLikeFailureOutcome(method.ReturnType)
            );

    private static bool IsOutcomeConversionOrRetry(InvocationExpressionSyntax invocation, SemanticModel model)
    {
        if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol method)
        {
            return false;
        }

        bool named = method.Name is "Retry"
            or "RetryAsync"
            or "Fallback"
            or "FallbackAsync"
            or "ToResult"
            or "ToError"
            or "ToFailure"
            or "FromException"
            or "MapError"
            or "MapFailure"
            or "HandleException";

        if (!named)
        {
            return false;
        }

        bool exceptionContext = invocation.Ancestors().Any(
            node => node is CatchClauseSyntax
                or ThrowStatementSyntax
                or ThrowExpressionSyntax
        );

        bool failureInput = method.Parameters.Any(parameter => LooksLikeFailureOutcome(parameter.Type))
            || invocation.ArgumentList.Arguments.Any(
                argument => LooksLikeFailureOutcome(model.GetTypeInfo(argument.Expression).Type)
            );

        return exceptionContext
            || failureInput
            || LooksLikeFailureOutcome(method.ReturnType)
            || LooksLikeFailureOutcome(method.ContainingType);
    }

    private static bool LooksLikeFailureOutcome(ITypeSymbol? type)
    {
        for (ITypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (current.Name.Contains("Exception", StringComparison.OrdinalIgnoreCase)
                || current.Name.Contains("Error", StringComparison.OrdinalIgnoreCase)
                || current.Name.Contains("Failure", StringComparison.OrdinalIgnoreCase)
                || current.Name.Contains("Result", StringComparison.OrdinalIgnoreCase)
                || current.Name.Contains("Problem", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
