using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Finds explicit dynamic, reflection, and service-location constructs for review.</summary>
internal sealed class MechanismExplicitnessReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "architecture.mechanism.explicitness";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        2,
        "review-candidate",
        "review-candidate",
        "Review changed dynamic and reflective mechanisms against simpler explicit alternatives."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [
        new("Q1", "Is the implicit machinery justified by a current need that simpler explicit C# cannot meet?")
    ];

    private static readonly HashSet<string> MechanismMembers = new(StringComparer.Ordinal)
    {
        "CreateInstance",
        "GetType",
        "GetTypes",
        "GetMethods",
        "GetMethod",
        "GetProperty",
        "GetField",
        "Invoke",
        "GetService",
        "GetRequiredService",
        "GetServices",
        "MakeGenericType",
        "MakeGenericMethod",
        "LoadFrom",
        "LoadFile"
    };

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => "Escalate only when a material contract or design decision cannot be resolved from current authority.";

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

            foreach (SyntaxNode node in root.DescendantNodes().Where(IsSyntacticSignal))
            {
                bool dynamicType = IsDynamicDeclaration(node);
                ISymbol? method = null;

                if (!dynamicType)
                {
                    model ??= context.SemanticModel(document);
                    method = model.GetSymbolInfo((InvocationExpressionSyntax)node).Symbol;

                    if (method is not IMethodSymbol m || !IsExplicitMechanism(m))
                    {
                        continue;
                    }
                }

                string? reason = context.AdmitSignal(
                    document,
                    node,
                    BehaviorReviewSupport.OwnerNode(node) ?? node.Parent,
                    IsSyntacticSignal,
                    "new or changed mechanism",
                    "the owner lost a comparable mechanism",
                    Project
                );

                if (reason is null)
                {
                    continue;
                }

                var pos = tree.GetLineSpan(node.Span).StartLinePosition;
                ISymbol? anchor = method;

                if (anchor is null)
                {
                    model ??= context.SemanticModel(document);
                    anchor = model.GetDeclaredSymbol(node.Parent ?? node);
                }

                string symbolName = anchor?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? node.ToString();

                string signal = dynamicType
                    ? "dynamic-typed declaration"
                    : "resolved mechanism call " + method!.ContainingType.ToDisplayString() + "." + method.Name;

                string id = context.ProjectIdentity(document) + "\0" + path + "\0" + symbolName + "\0" + pos.Line + "\0" + node.RawKind;
                const string legitimate = "Framework binding, serialization, interoperability, or a stable plugin ecosystem can justify dynamic mechanisms.";

                ReviewItem item = new(
                    path,
                    pos.Line + 1,
                    pos.Character + 1,
                    symbolName,
                    "Candidate signal: " + signal + ".",
                    anchor?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? signal
                );

                subjects.Add(
                    new(
                        id,
                        item,
                        reason,
                        ObservedSignal: signal,
                        LegitimateCase: legitimate,
                        PrimaryAnchor: new(
                            context.ProjectIdentity(document),
                            path,
                            pos.Line + 1,
                            pos.Character + 1,
                            symbolName,
                            "primary changed/reporting mechanism"
                        )
                    )
                );
            }
        }

        return RuleModuleResult.Subjects(subjects);
    }

    private static string Project(SyntaxNode node) =>
        node is PropertyDeclarationSyntax ? Projections.Header(node) : Projections.Tokens(node);

    private static bool IsDynamicDeclaration(SyntaxNode node) => node switch
    {
        VariableDeclarationSyntax v => v.Type is IdentifierNameSyntax { Identifier.ValueText: "dynamic" },
        ParameterSyntax p => p.Type is IdentifierNameSyntax { Identifier.ValueText: "dynamic" },
        PropertyDeclarationSyntax p => p.Type is IdentifierNameSyntax { Identifier.ValueText: "dynamic" },
        _ => false
    };

    // Syntactic superset of the compiler-confirmed predicate: dynamic declarations and calls named like a mechanism member.
    private static bool IsSyntacticSignal(SyntaxNode node) =>
        node is InvocationExpressionSyntax invocation
            ? MechanismMembers.Contains(
                invocation.Expression switch
                {
                    MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
                    IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
                    GenericNameSyntax generic => generic.Identifier.ValueText,
                    _ => ""
                }
            )
            : IsDynamicDeclaration(node);

    private static bool IsExplicitMechanism(IMethodSymbol method)
    {
        string type = method.ContainingType.ToDisplayString();
        string assembly = method.ContainingAssembly.Identity.Name;

        if ((assembly is "System.Reflection" or "System.Runtime")
            && type.StartsWith("System.Reflection.", StringComparison.Ordinal)
            && MechanismMembers.Contains(method.Name))
        {
            return true;
        }

        if (assembly == "System.Runtime"
            && (type is "System.Type" or "System.Activator")
            && MechanismMembers.Contains(method.Name))
        {
            return true;
        }

        return method.ContainingAssembly.Identity.Name == "Microsoft.Extensions.DependencyInjection.Abstractions"
            && method.ContainingNamespace.ToDisplayString().StartsWith(
                "Microsoft.Extensions.DependencyInjection",
                StringComparison.Ordinal
            )
            && method.Name is "GetService"
                or "GetRequiredService"
                or "GetServices";
    }
}
