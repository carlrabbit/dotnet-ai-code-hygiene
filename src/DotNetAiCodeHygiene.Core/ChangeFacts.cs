using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DotNetAiCodeHygiene.Core;

/// <summary>The reconstructed pre-change text of one changed file, parsed lazily with the current parse options. No historical compilation exists.</summary>
internal sealed class OldFile(SourceChange change, SyntaxTree tree)
{
    internal SourceChange Change { get; } = change;

    internal SyntaxTree Tree { get; } = tree;

    internal SyntaxNode Root { get; } = tree.GetRoot();

    internal SourceText Text { get; } = tree.GetText();

    internal IReadOnlyDictionary<string, List<SyntaxNode>> Index { get; } = DeclarationKeys.Index(tree.GetRoot());
}

/// <summary>
/// Shared change facts for one differential scan: net per-file hunks, lazily reconstructed old syntax, and the small primitives
/// rules compose into their own locality (hunk overlap as a coarse filter, declaration pairing, syntax-projection comparison).
/// It carries no rule policy and no admission DSL.
/// </summary>
internal sealed class ChangeFacts(RuleContext context, ChangeSet changes)
{
    private readonly ConcurrentDictionary<DocumentId, Lazy<OldFile?>> olds = new();
    private readonly ConcurrentDictionary<DocumentId, Lazy<IReadOnlyDictionary<string, int>>> currentKeyCounts = new();

    internal ChangeSet Set { get; } = changes;

    internal SourceChange? ChangeFor(Document document) =>
        document.FilePath is string path
            ? Set.Find(context.Session.Relative(path)) ?? FindIgnoringCase(context.Session.Relative(path))
            : null;

    private SourceChange? FindIgnoringCase(string path) =>
        OperatingSystem.IsWindows()
            ? Set.Files.FirstOrDefault(file => string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase))
            : null;

    internal bool IsChanged(Document document) => ChangeFor(document) is { HasTextualChange: true };

    private static (int First, int Last) Lines(SourceText text, TextSpan span)
    {
        int first = text.Lines.GetLineFromPosition(Math.Min(span.Start, Math.Max(0, text.Length - 1))).LineNumber + 1;

        int last = span.Length == 0
            ? first
            : text.Lines.GetLineFromPosition(Math.Min(span.End - 1, Math.Max(0, text.Length - 1))).LineNumber + 1;

        return (first, last);
    }

    /// <summary>True when an added or modified line (not a bare deletion) intersects the span; a coarse filter, never an admission by itself.</summary>
    internal bool HasEdit(
        SourceChange change,
        SourceText text,
        TextSpan span
    )
    {
        (int first, int last) = Lines(text, span);
        return change.Hunks.Any(hunk => hunk.New.Overlaps(first, last));
    }

    /// <summary>True when an edit intersects the span or a bare deletion boundary lies inside or at the edges of it; the decision is made by comparison with old syntax.</summary>
    internal bool MayAffect(
        SourceChange change,
        SourceText text,
        TextSpan span
    )
    {
        (int first, int last) = Lines(text, span);

        return change.Hunks.Any(
            hunk => hunk.New.Overlaps(first, last)
                || (
                    hunk.New.Count == 0
                    && hunk.New.Start >= first - 1
                    && hunk.New.Start <= last
                )
        );
    }

    private IReadOnlyList<DeletedSource>? deleted;

    /// <summary>Deleted eligible C# files with their reconstructed text. The old text comes from the exact-commit hunks, never from a historical compilation.</summary>
    internal IReadOnlyList<DeletedSource> DeletedSources => deleted ??= Set.Files.Where(
        file => file.Kind == ChangeKind.Deleted
            && file.Hunks.Count > 0
            && RuleContext.IsSourcePathEligible(file.Path.Replace('/', System.IO.Path.DirectorySeparatorChar))
    ).Select(
        file => new DeletedSource(
            file.Path,
            new OldFile(
                file,
                CSharpSyntaxTree.ParseText(
                    string.Join(
                        "\n",
                        file.Hunks.SelectMany(hunk => hunk.RemovedLines).Select(line => line.TrimEnd('\r'))
                    ),
                    path: file.Path
                )
            )
        )
    ).ToArray();

    internal OldFile? Old(Document document) => olds.GetOrAdd(
        document.Id,
        _ => new Lazy<OldFile?>(() => BuildOld(document))
    ).Value;

    private OldFile? BuildOld(Document document)
    {
        SourceChange? change = ChangeFor(document);

        if (change is null
            || change.Kind == ChangeKind.Added
            || change.Hunks.Count == 0)
        {
            return null;
        }

        SourceText text = context.Text(document);
        List<string> current = new(text.Lines.Count);

        foreach (TextLine line in text.Lines)
        {
            current.Add(line.ToString());
        }

        List<string> old = new();
        int next = 1;

        foreach (ChangeHunk hunk in change.Hunks.OrderBy(hunk => hunk.New.Start).ThenBy(hunk => hunk.Old.Start))
        {
            int copyUntil = hunk.New.Count == 0 ? hunk.New.Start : hunk.New.Start - 1;

            if (copyUntil < next - 1 || copyUntil > current.Count)
            {
                return Inconsistent(document);
            }

            for (int i = next; i <= copyUntil; i++)
            {
                old.Add(current[i - 1]);
            }

            if (hunk.New.Start - 1 + hunk.New.Count > current.Count)
            {
                return Inconsistent(document);
            }

            for (int i = 0; i < hunk.New.Count; i++)
            {
                if (hunk.AddedLines.Count != hunk.New.Count
                    || !string.Equals(
                        current[hunk.New.Start - 1 + i].TrimEnd('\r'),
                        hunk.AddedLines[i].TrimEnd('\r'),
                        StringComparison.Ordinal
                    ))
                {
                    return Inconsistent(document);
                }
            }

            old.AddRange(hunk.RemovedLines.Select(line => line.TrimEnd('\r')));
            next = hunk.New.Count == 0 ? hunk.New.Start + 1 : hunk.New.Start + hunk.New.Count;
        }

        for (int i = next; i <= current.Count; i++)
        {
            old.Add(current[i - 1]);
        }

        var options = context.Tree(document).Options as CSharpParseOptions;
        SyntaxTree tree = CSharpSyntaxTree.ParseText(string.Join("\n", old), options, document.FilePath ?? "");

        return new OldFile(change, tree);
    }

    private OldFile? Inconsistent(Document document)
    {
        context.MarkIncomplete(
            $"The working-tree content of '{context.RelativePath(document)}' no longer matches the Git patch; old-syntax comparison is unavailable for it and its locality uses hunk overlap only."
        );

        return null;
    }

    /// <summary>Maps a current one-based line to the corresponding old line through the net hunks (inside a changed range, the start of the old range).</summary>
    internal static int MapNewLineToOld(SourceChange change, int newLine)
    {
        int delta = 0;

        foreach (ChangeHunk hunk in change.Hunks.OrderBy(hunk => hunk.New.Start))
        {
            int firstNew = hunk.New.Count == 0 ? hunk.New.Start + 1 : hunk.New.Start;

            if (newLine < firstNew)
            {
                break;
            }

            if (hunk.New.Count > 0 && newLine < hunk.New.EndExclusive)
            {
                return hunk.Old.Count == 0
                    ? hunk.Old.Start + 1
                    : hunk.Old.Start + Math.Min(newLine - hunk.New.Start, hunk.Old.Count - 1);
            }

            delta += hunk.Old.Count - hunk.New.Count;
        }

        return newLine + delta;
    }

    private IReadOnlyDictionary<string, int> CurrentCounts(Document document) => currentKeyCounts.GetOrAdd(
        document.Id,
        _ =>
            new Lazy<IReadOnlyDictionary<string, int>>(
                () => DeclarationKeys.Index(context.Root(document)).ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value.Count,
                    StringComparer.Ordinal
                )
            )
    ).Value;

    /// <summary>
    /// Pairs a current declaration with its old counterpart by project-scope-free key (container path, kind, name and signature),
    /// or, when the key changed, by hunk-mapped position among old declarations of the same kind and container. Ambiguity pairs nothing.
    /// </summary>
    internal SyntaxNode? OldCounterpart(Document document, SyntaxNode node)
    {
        OldFile? old = Old(document);

        if (old is null)
        {
            return null;
        }

        string? key = DeclarationKeys.KeyOf(node);

        if (key is null)
        {
            return null;
        }

        if (old.Index.TryGetValue(key, out List<SyntaxNode>? exact)
            && exact.Count == 1
            && CurrentCounts(document).GetValueOrDefault(key) == 1)
        {
            return exact[0];
        }

        if (exact is { Count: > 1 })
        {
            return null;
        }

        SourceText text = context.Text(document);
        int line = MapNewLineToOld(old.Change, text.Lines.GetLineFromPosition(node.SpanStart).LineNumber + 1);
        string container = DeclarationKeys.ContainerKey(key);

        SyntaxNode[] candidates = old.Index.Where(pair => DeclarationKeys.ContainerKey(pair.Key) == container).SelectMany(
            pair => pair.Value
        )
            .Where(
                candidate => candidate.RawKind == node.RawKind
                    && old.Text.Lines.GetLineFromPosition(
                        Math.Min(candidate.SpanStart, Math.Max(0, old.Text.Length - 1))
                    ).LineNumber + 1 == line
            ).ToArray();

        return candidates.Length == 1 ? candidates[0] : null;
    }
}

/// <summary>Declaration identity inside one file: container path plus kind, name and signature, with no semantic model (usable on old syntax).</summary>
internal static class DeclarationKeys
{
    internal static IReadOnlyDictionary<string, List<SyntaxNode>> Index(SyntaxNode root)
    {
        Dictionary<SyntaxNode, string?> memo = new();
        Dictionary<string, List<SyntaxNode>> index = new(StringComparer.Ordinal);

        foreach (SyntaxNode node in root.DescendantNodes())
        {
            if (Segment(node) is null)
            {
                continue;
            }

            string? key = KeyOf(node, memo);

            if (key is null)
            {
                continue;
            }

            if (!index.TryGetValue(key, out List<SyntaxNode>? list))
            {
                index[key] = list = [];
            }

            list.Add(node);
        }

        return index;
    }

    internal static string? KeyOf(SyntaxNode node) => Segment(node) is null ? null : KeyOf(node, []);

    private static string? KeyOf(SyntaxNode node, Dictionary<SyntaxNode, string?> memo)
    {
        if (memo.TryGetValue(node, out string? known))
        {
            return known;
        }

        string? segment = Segment(node);

        if (segment is null)
        {
            return memo[node] = null;
        }

        SyntaxNode? parent = node.Parent;

        while (parent is not null && Segment(parent) is null)
        {
            parent = parent.Parent;
        }

        string prefix = parent is null ? "" : KeyOf(parent, memo) ?? "";

        return memo[node] = prefix + "/" + segment;
    }

    internal static string ContainerKey(string key)
    {
        int split = key.LastIndexOf('/');

        return split <= 0 ? "" : key[..split];
    }

    private static string? Segment(SyntaxNode node) => node switch
    {
        BaseNamespaceDeclarationSyntax ns => "ns:" + ns.Name,
        TypeDeclarationSyntax type => "type:" + type.Keyword.Text + ":" + type.Identifier.ValueText + "`" + (type.TypeParameterList?.Parameters.Count ?? 0),
        EnumDeclarationSyntax @enum => "type:enum:" + @enum.Identifier.ValueText,
        DelegateDeclarationSyntax @delegate => "type:delegate:" + @delegate.Identifier.ValueText,
        MethodDeclarationSyntax method => "m:" + (method.ExplicitInterfaceSpecifier?.ToString() ?? "") + method.Identifier.ValueText + "`" + (method.TypeParameterList?.Parameters.Count ?? 0) + Parameters(
            method.ParameterList
        ),
        ConstructorDeclarationSyntax ctor => "ctor:" + (ctor.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static" : "") + Parameters(
            ctor.ParameterList
        ),
        DestructorDeclarationSyntax => "dtor",
        OperatorDeclarationSyntax op => "op:" + op.OperatorToken.Text + Parameters(op.ParameterList),
        ConversionOperatorDeclarationSyntax conversion => "conv:" + conversion.Type + Parameters(
            conversion.ParameterList
        ),
        PropertyDeclarationSyntax property => "p:" + (property.ExplicitInterfaceSpecifier?.ToString() ?? "") + property.Identifier.ValueText,
        IndexerDeclarationSyntax indexer => "ix:" + (indexer.ExplicitInterfaceSpecifier?.ToString() ?? "") + Parameters(
            indexer.ParameterList
        ),
        EventDeclarationSyntax @event => "e:" + @event.Identifier.ValueText,
        EventFieldDeclarationSyntax eventField => "ef:" + string.Join(
            ",",
            eventField.Declaration.Variables.Select(variable => variable.Identifier.ValueText)
        ),
        FieldDeclarationSyntax field => "f:" + string.Join(
            ",",
            field.Declaration.Variables.Select(variable => variable.Identifier.ValueText)
        ),
        EnumMemberDeclarationSyntax member => "em:" + member.Identifier.ValueText,
        AccessorDeclarationSyntax accessor => "acc:" + accessor.Keyword.Text,
        LocalFunctionStatementSyntax local => "lf:" + local.Identifier.ValueText + Parameters(local.ParameterList),
        _ => null
    };

    private static string Parameters(BaseParameterListSyntax? list) => "(" + string.Join(
        ",",
        (list?.Parameters ?? default).Select(
            parameter =>
                string.Concat(parameter.Modifiers.Select(modifier => modifier.Text + " ")) + (parameter.Type?.ToString().Replace(
                    " ",
                    "",
                    StringComparison.Ordinal
                ) ?? "")
        )
    ) + ")";
}

/// <summary>Whitespace- and comment-insensitive syntax projections that rules compare between old and current syntax.</summary>
internal static class Projections
{
    /// <summary>The code tokens of a node, ignoring all trivia (including comments and documentation).</summary>
    internal static string Tokens(SyntaxNode? node) =>
        node is null ? "" : string.Join(" ", node.DescendantTokens().Select(token => token.Text));

    /// <summary>Text with whitespace runs collapsed; used for prose and comment comparison.</summary>
    internal static string Collapse(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The declaration contract without body, nested members or initializers: modifiers, name, parameters, type parameters, return/type and constraints.</summary>
    internal static string Header(SyntaxNode node)
    {
        int end = HeaderEnd(node);

        string tokens = string.Join(
            " ",
            node.DescendantTokens().TakeWhile(token => token.SpanStart < end).Select(token => token.Text)
        );

        return node switch
        {
            BasePropertyDeclarationSyntax { AccessorList: { } accessors } => tokens + " {" + string.Join(
                ";",
                accessors.Accessors.Select(
                    accessor => string.Concat(accessor.Modifiers.Select(m => m.Text + " ")) + accessor.Keyword.Text
                )
            ) + "}",
            _ => tokens
        };
    }

    /// <summary>Leading-trivia start (documentation) through the end of the header; the span used to test whether an edit touches the contract at all.</summary>
    internal static TextSpan HeaderSpan(SyntaxNode node) =>
        TextSpan.FromBounds(node.FullSpan.Start, Math.Max(node.SpanStart, HeaderEnd(node)));

    private static int HeaderEnd(SyntaxNode node) => node switch
    {
        BaseTypeDeclarationSyntax type => type.OpenBraceToken.IsMissing ? node.Span.End : type.OpenBraceToken.SpanStart,
        ConstructorDeclarationSyntax ctor => ctor.Initializer?.SpanStart ?? ctor.Body?.SpanStart ?? ctor.ExpressionBody?.SpanStart ?? ctor.SemicolonToken.SpanStart,
        BaseMethodDeclarationSyntax method => method.Body?.SpanStart ?? method.ExpressionBody?.SpanStart ?? method.SemicolonToken.SpanStart,
        PropertyDeclarationSyntax property => property.AccessorList?.SpanStart ?? property.ExpressionBody?.SpanStart ?? property.Initializer?.SpanStart ?? property.SemicolonToken.SpanStart,
        IndexerDeclarationSyntax indexer => indexer.AccessorList?.SpanStart ?? indexer.ExpressionBody?.SpanStart ?? indexer.SemicolonToken.SpanStart,
        EventDeclarationSyntax @event => @event.AccessorList?.SpanStart ?? @event.Span.End,
        FieldDeclarationSyntax field => field.Declaration.Variables.First().Initializer?.SpanStart ?? field.SemicolonToken.SpanStart,
        LocalFunctionStatementSyntax local => local.Body?.SpanStart ?? local.ExpressionBody?.SpanStart ?? local.SemicolonToken.SpanStart,
        AccessorDeclarationSyntax accessor => accessor.Body?.SpanStart ?? accessor.ExpressionBody?.SpanStart ?? accessor.SemicolonToken.SpanStart,
        _ => node.Span.End
    };

    /// <summary>Contract of an abstraction type or method: its header plus every member header (never member bodies).</summary>
    internal static string Contract(SyntaxNode node) =>
        node is TypeDeclarationSyntax type
            ? Header(type) + "|" + string.Join(
                "|",
                type.Members.Select(
                    member => member is TypeDeclarationSyntax nested
                        ? Contract(nested)
                        : Header(member)
                )
            )
            : Header(node);

    /// <summary>All code tokens of a declaration including its body.</summary>
    internal static string Full(SyntaxNode node) => Tokens(node);
}

/// <summary>A deleted C# file: its removed text, parsed without a project, is the only remaining source of its declarations and relationships.</summary>
internal sealed record DeletedSource(string Path, OldFile Old);
