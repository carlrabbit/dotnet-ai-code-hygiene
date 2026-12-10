using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Finds changed methods whose body is a single forwarding operation.</summary>
internal sealed class IndirectionValueReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "architecture.indirection.value";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        4,
        "review-candidate",
        "review-candidate",
        "Review changed forwarding methods and delegation chains for owned behavior."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [
        new("Q1", "Does the intermediary own meaningful transformation, policy, integration or isolation?")
    ];

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => "Escalate only when a material ownership or boundary decision cannot be resolved from current authority.";

    public RuleModuleResult Evaluate(RuleContext context)
    {
        List<ReviewSubject> subjects = new();

        // A forwarder in an unchanged document is in scope when the contract of the method it forwards to changed, so every eligible
        // document is enumerated syntactically; only a call whose name matches a changed contract is resolved semantically.
        HashSet<string>? changedContracts = null;

        foreach (Document document in context.Documents)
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
                if (!IsForwarder(method))
                {
                    continue;
                }

                InvocationExpressionSyntax? call = ForwardedInvocation(method);

                if (call is null)
                {
                    continue;
                }

                if (context.IsDifferential
                    && !context.Facts!.IsChanged(document)
                    && !(changedContracts ??= ChangedContractNames(context)).Contains(InvokedName(call)))
                {
                    continue;
                }

                model ??= context.SemanticModel(document);

                ISymbol? symbol = model.GetDeclaredSymbol(method);

                if (symbol is null)
                {
                    continue;
                }

                IMethodSymbol? target = model.GetSymbolInfo(call).Symbol as IMethodSymbol;

                // The forwarder itself (header and forwarded call) or the contract of the declaration it forwards to changed.
                string? reason = context.Admit(
                    document,
                    method,
                    "forwarding method changed",
                    node => Projections.Tokens(node)
                );

                bool viaCallee = reason is null && context.ContractChanged(target);

                if (viaCallee)
                {
                    reason = "forwarded callee contract changed (" + target!.Name + ")";
                }

                if (reason is null)
                {
                    continue;
                }

                string relation = target?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? "unresolved call target";

                string key = context.ProjectIdentity(document) + "\0" + path + "\0" + symbol.ToDisplayString(
                    SymbolDisplayFormat.CSharpErrorMessageFormat
                );

                var line = tree.GetLineSpan(method.Span).StartLinePosition;
                const string signal = "Method body contains one invocation and no other executable statement";
                const string legitimate = "A cross-boundary adapter or authorization boundary can legitimately forward.";

                ReviewItem item = new(
                    path,
                    line.Line + 1,
                    line.Character + 1,
                    symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                    "Candidate signal: " + signal + ". Callee: " + relation,
                    symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                );

                subjects.Add(
                    new(
                        key,
                        item,
                        reason,
                        ObservedSignal: signal + "; resolved callee: " + relation,
                        LegitimateCase: legitimate,
                        PrimaryAnchor: viaCallee
                            ? ReviewRelationshipFacts.Declarations(context, target, "changed-callee-contract").FirstOrDefault()
                            : new ReviewAnchor(
                                context.ProjectIdentity(document),
                                path,
                                line.Line + 1,
                                line.Character + 1,
                                symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                                "changed-intermediary-method"
                            ),
                        Enrich: (_, selected) => Enrich(
                            selected,
                            symbol,
                            target,
                            viaCallee
                                ? new ReviewAnchor(
                                    context.ProjectIdentity(document),
                                    path,
                                    line.Line + 1,
                                    line.Character + 1,
                                    symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                                    "unchanged-forwarding-subject"
                                )
                                : null
                        )
                    )
                );

                ReviewSubject Enrich(
                    ReviewSubject subject,
                    ISymbol intermediary,
                    IMethodSymbol? resolvedCallee,
                    ReviewAnchor? subjectAnchor
                )
                {
                    List<ReviewAnchor> related = new();

                    if (subjectAnchor is not null)
                    {
                        related.Add(subjectAnchor);
                    }

                    related.AddRange(ReviewRelationshipFacts.Callers(context, (IMethodSymbol)intermediary));

                    if (resolvedCallee is not null)
                    {
                        related.AddRange(
                            ReviewRelationshipFacts.Declarations(
                                context,
                                resolvedCallee,
                                "compiler-resolved-callee-of-intermediary"
                            )
                        );
                    }

                    return subject with
                    {
                        RelatedAnchors = related.Distinct().ToArray(),
                        ObservedSignal = signal + "; intermediary identity: " + intermediary.ToDisplayString(
                            SymbolDisplayFormat.CSharpErrorMessageFormat
                        ) +
                            "; callee: " + (resolvedCallee?.ToDisplayString(
                                SymbolDisplayFormat.CSharpErrorMessageFormat
                            ) ?? "unresolved; no callee relationship asserted") +
                            "; caller relationship: " + (related.Any(
                                anchor => anchor.Relation == "compiler-resolved-caller-of-intermediary"
                            )
                                ? "resolved"
                                : "none resolved"),
                        EvidenceLimitation = resolvedCallee is null
                            || !related.Any(anchor => anchor.Relation == "compiler-resolved-caller-of-intermediary")
                            ? "Caller/intermediary/callee chain is incomplete in loaded source context; unresolved or external call paths are not inferred."
                            : null
                    };
                }
            }
        }

        return RuleModuleResult.Subjects(subjects);
    }

    private static HashSet<string> ChangedContractNames(RuleContext context)
    {
        HashSet<string> names = new(StringComparer.Ordinal);

        foreach (Document document in context.ChangedDocuments.Where(RuleContext.IsEligibleSourceDocument))
        {
            foreach (MethodDeclarationSyntax method in context.Root(document).DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                if (context.Admit(document, method, "contract changed", Projections.Header) is not null)
                {
                    names.Add(method.Identifier.ValueText);
                }
            }
        }

        return names;
    }

    private static string InvokedName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        GenericNameSyntax generic => generic.Identifier.ValueText,
        _ => ""
    };

    private static bool IsForwarder(MethodDeclarationSyntax method)
    {
        if (method.ExpressionBody is not null)
        {
            return method.ExpressionBody.Expression is InvocationExpressionSyntax;
        }

        if (method.Body is null)
        {
            return false;
        }

        StatementSyntax[] executable = method.Body.Statements.Where(s => s is not LocalFunctionStatementSyntax).ToArray();

        return executable.Length == 1
            && executable[0] switch
            {
                ReturnStatementSyntax { Expression: InvocationExpressionSyntax } => true,
                ExpressionStatementSyntax { Expression: InvocationExpressionSyntax } => true,
                _ => false
            };
    }

    private static InvocationExpressionSyntax? ForwardedInvocation(MethodDeclarationSyntax method)
    {
        if (method.ExpressionBody?.Expression is InvocationExpressionSyntax expressionCall)
        {
            return expressionCall;
        }

        if (method.Body is null)
        {
            return null;
        }

        StatementSyntax[] executable = method.Body.Statements.Where(
            statement => statement is not LocalFunctionStatementSyntax
        ).ToArray();

        if (executable.Length != 1)
        {
            return null;
        }

        return executable[0] switch
        {
            ReturnStatementSyntax { Expression: InvocationExpressionSyntax returnedCall } => returnedCall,
            ExpressionStatementSyntax { Expression: InvocationExpressionSyntax statementCall } => statementCall,
            _ => null
        };
    }
}
