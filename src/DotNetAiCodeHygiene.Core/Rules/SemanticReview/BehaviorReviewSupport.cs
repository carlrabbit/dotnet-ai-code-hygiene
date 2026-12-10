using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Mechanical source anchoring and signal-level locality shared by the fixed behavior-review contracts.</summary>
internal static class BehaviorReviewSupport
{
    /// <summary>
    /// Enumerates the compiler-confirmed signals of one behavior contract in the documents in scope and admits each through
    /// <see cref="RuleContext.AdmitSignal"/>. <paramref name="syntactic"/> must be a syntactic superset of <paramref name="isSignal"/>: it is
    /// the only predicate that can be evaluated on the old text, which has no semantic model.
    /// </summary>
    internal static List<ReviewSubject> Collect(
        RuleContext context,
        string label,
        string legitimateCase,
        Func<SyntaxNode, SemanticModel, bool> isSignal,
        Func<SyntaxNode, bool> syntactic,
        Func<SyntaxNode, string>? project = null,
        Func<RuleContext, Document, SemanticModel, SyntaxNode, ISymbol?, ReviewSubject, ReviewSubject>? refine = null,
        Func<SyntaxNode, SyntaxNode, bool>? removalAffects = null
    )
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

            foreach (SyntaxNode node in root.DescendantNodes().Where(syntactic).OrderBy(
                candidate => candidate.SpanStart
            ))
            {
                model ??= context.SemanticModel(document);

                if (!isSignal(node, model))
                {
                    continue;
                }

                // Every confirmed signal takes its duplicate ordinal before admission, so identities match between full and differential scans.
                ISymbol? owner = DeclaredOwner(context, document, node);
                ReviewSubject subject = Create(context, document, node, owner, label, legitimateCase, ordinals, "");

                string? reason = context.AdmitSignal(
                    document,
                    node,
                    OwnerNode(node),
                    syntactic,
                    "new or changed " + label,
                    "the owner lost a related " + label,
                    project,
                    removalAffects
                );

                if (reason is null)
                {
                    continue;
                }

                subject = subject with
                {
                    LocalityReason = reason
                };

                subjects.Add(refine is null ? subject : refine(context, document, model, node, owner, subject));
            }
        }

        return subjects;
    }

    internal static ReviewSubject Create(
        RuleContext context,
        Document document,
        SyntaxNode signal,
        ISymbol? owner,
        string signalLabel,
        string legitimateCase,
        Dictionary<string, int> duplicateOrdinals,
        string reason
    )
    {
        string path = context.RelativePath(document);
        string project = context.ProjectIdentity(document);
        string symbol = owner?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? signal.Kind().ToString();

        string normalized = string.Join(
            " ",
            signal.WithoutTrivia().ToFullString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        );

        string key = project + "\0" + path + "\0" + signalLabel + "\0" + symbol + "\0" + normalized;
        int ordinal = duplicateOrdinals.GetValueOrDefault(key);

        duplicateOrdinals[key] = ordinal + 1;

        var position = context.Tree(document).GetLineSpan(signal.Span).StartLinePosition;
        string declaration = owner?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? "";

        ReviewItem item = new(
            path,
            position.Line + 1,
            position.Character + 1,
            symbol + " — " + signalLabel,
            "",
            declaration
        );

        return new ReviewSubject(
            key + "\0" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture),
            item,
            reason,
            ObservedSignal: signalLabel + " syntax: " + normalized,
            LegitimateCase: legitimateCase,
            PrimaryAnchor: new ReviewAnchor(
                project,
                path,
                position.Line + 1,
                position.Character + 1,
                symbol,
                "changed behavior signal"
            )
        );
    }

    internal static SyntaxNode? OwnerNode(SyntaxNode node) =>
        node.AncestorsAndSelf().FirstOrDefault(
            candidate => candidate is BaseMethodDeclarationSyntax
                or AccessorDeclarationSyntax
                or LocalFunctionStatementSyntax
                or PropertyDeclarationSyntax
                or FieldDeclarationSyntax
                or ConstructorDeclarationSyntax
        );

    internal static ISymbol? DeclaredOwner(
        RuleContext context,
        Document document,
        SyntaxNode node
    ) => OwnerNode(node) switch
    {
        BaseMethodDeclarationSyntax method => context.SemanticModel(document).GetDeclaredSymbol(method),
        AccessorDeclarationSyntax accessor => context.SemanticModel(document).GetDeclaredSymbol(accessor),
        LocalFunctionStatementSyntax local => context.SemanticModel(document).GetDeclaredSymbol(local),
        PropertyDeclarationSyntax property => context.SemanticModel(document).GetDeclaredSymbol(property),
        FieldDeclarationSyntax field => field.Declaration.Variables.Select(
            variable => context.SemanticModel(document).GetDeclaredSymbol(variable)
        ).FirstOrDefault(
            symbol => symbol is not null
        ),
        _ => null
    };
}
