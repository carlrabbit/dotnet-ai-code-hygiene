using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The final syntax-boundary layout pass. It owns the physical line breaks and indentation of the boundaries it
/// introduces or canonicalizes: argument, parameter, element and initializer lists; anonymous object members; conditional
/// and logical continuations; expression-bodied and block bodies of lambdas, catch and finally clauses; keyword starts of
/// catch and finally; and blank lines between members and statement groups. Owned indentation is derived from the actual
/// anchor line of the enclosing construct plus one four-space continuation level per nesting, not from ancestor counts.
/// Lines inside a reflowed construct that this pass does not own shift by the same delta as their construct's start line,
/// so SDK-owned interiors keep their relative structure.
/// <para>
/// Length decisions are single-pass and top-down: a construct is decided when the walker reaches its anchor token, using
/// the physical column that the already-decided enclosing layout gives that token. Line breaks already present in the
/// input are sticky, so a second normalization of canonical output reproduces it.
/// </para>
/// </summary>
internal static class CSharpLayoutEngine
{
    private const int SoftLimit = 120;
    private const int Step = 4;

    /// <summary>Returns the root with its trivia laid out. Token text is never changed.</summary>
    internal static SyntaxNode Apply(SyntaxNode root, string newline)
    {
        string text = root.ToFullString();
        Planner planner = new(root, text, NewlineFlags(root));

        return new Walker(text, newline, planner).Run(root);
    }

    /// <summary>Per token: true when the token begins a physical line in the input.</summary>
    private static bool[] NewlineFlags(SyntaxNode root)
    {
        SyntaxToken[] tokens = root.DescendantTokens().ToArray();
        bool[] flags = new bool[tokens.Length];

        for (int index = 0; index < tokens.Length; index++)
        {
            flags[index] = tokens[index].LeadingTrivia.Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia))
                ||
                index > 0 && tokens[index - 1].TrailingTrivia.Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia));
        }

        return flags;
    }

    private static int Flat(SyntaxNode node) => Flat(node.ToString());

    private static int Flat(string text) => Regex.Replace(text, @"\s*\r?\n\s*", " ").Length;

    private sealed class Planner
    {
        private readonly bool[] newlineBefore;
        private readonly string sourceText;
        private readonly Dictionary<int, int> indexes = new();

        public Planner(
            SyntaxNode root,
            string sourceText,
            bool[] newlineBefore
        )
        {
            this.newlineBefore = newlineBefore;
            this.sourceText = sourceText;

            int index = 0;

            foreach (SyntaxToken token in root.DescendantTokens())
            {
                indexes[token.SpanStart] = index++;
            }

            Walk(root);
        }

        // Owned line starts: token start -> (anchor token start, continuation level).
        public Dictionary<int, (int Anchor, int Offset)> Breaks { get; } = new();

        // Owned blank-line boundaries keyed by the token after the boundary: true requires exactly one blank line.
        public Dictionary<int, bool> Blanks { get; } = new();

        // Constructs whose first line may move: their non-owned interior lines shift with them.
        public List<(int Start, int End)> Regions { get; } = new();

        // Length-sensitive decisions, run when the walker reaches their anchor token in document order.
        public Dictionary<int, List<Action<Func<int, int>>>> Deferred { get; } = new();

        private void Walk(SyntaxNode tree)
        {
            foreach (SyntaxNode node in tree.DescendantNodes())
            {
                switch (node)
                {
                    case ArgumentListSyntax list:
                        PlanArgumentList(list);
                        break;
                    case ParameterListSyntax list:
                        PlanParameterList(list);
                        break;
                    case CollectionExpressionSyntax collection:
                        PlanCollection(collection);
                        break;
                    case InitializerExpressionSyntax initializer:
                        PlanInitializer(initializer);
                        break;
                    case AnonymousObjectCreationExpressionSyntax anonymous:
                        PlanAnonymous(anonymous);
                        break;
                    case ConditionalExpressionSyntax conditional:
                        PlanConditional(conditional);
                        break;
                    case BinaryExpressionSyntax binary when IsLogical(binary) && !IsSameLogicalLeft(binary):
                        PlanLogical(binary);
                        break;
                    case ArrowExpressionClauseSyntax arrow:
                        PlanArrow(arrow);
                        break;
                    case AnonymousFunctionExpressionSyntax function:
                        if (function.Block is not null)
                        {
                            PlanBlock(function.Block, function.GetFirstToken());
                        }

                        Region(function);
                        break;
                    case CatchClauseSyntax catchClause when catchClause.Block is not null:
                        PlanBlock(catchClause.Block, catchClause.CatchKeyword);
                        break;
                    case FinallyClauseSyntax finallyClause when finallyClause.Block is not null:
                        PlanBlock(finallyClause.Block, finallyClause.FinallyKeyword);
                        break;
                    case TryStatementSyntax tryStatement:
                        PlanTry(tryStatement);
                        break;
                    case TypeDeclarationSyntax type:
                        PlanMembers(type.Members);
                        break;
                    case BlockSyntax block:
                        PlanStatements(block.Statements);
                        break;
                    case SwitchSectionSyntax section:
                        PlanStatements(section.Statements);
                        break;
                }
            }
        }

        private void Region(SyntaxNode node) => Regions.Add((node.SpanStart, node.Span.End));

        private void Break(
            SyntaxToken token,
            SyntaxToken anchor,
            int offset
        )
        {
            if (token.Span.Length > 0)
            {
                Breaks.TryAdd(token.SpanStart, (anchor.SpanStart, offset));
            }
        }

        private void Defer(SyntaxToken anchor, Action<Func<int, int>> decide)
        {
            if (!Deferred.TryGetValue(anchor.SpanStart, out List<Action<Func<int, int>>>? list))
            {
                Deferred[anchor.SpanStart] = list = [];
            }

            list.Add(decide);
        }

        private static bool Protected(SyntaxNode node) => CSharpCanonicalizer.ProtectedTrivia(node);

        private static bool Long(SyntaxNode node, int column) => column + Flat(node) > SoftLimit;

        private bool HeadLong(
            int start,
            int end,
            int column
        ) => column + Flat(sourceText[start..end]) > SoftLimit;

        /// <summary>True when the input already spans multiple physical lines inside the node.</summary>
        private bool SourceNewline(SyntaxNode node)
        {
            int first = indexes[node.GetFirstToken().SpanStart], last = indexes[node.GetLastToken().SpanStart];

            for (int index = first + 1; index <= last; index++)
            {
                if (newlineBefore[index])
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Syntax that cannot remain on one physical line in canonical output.</summary>
        private bool IsMultilineContent(SyntaxNode node) =>
            SourceNewline(node)
            ||
                node.DescendantNodesAndSelf().Any(
                    candidate => candidate switch
                    {
                        AnonymousFunctionExpressionSyntax function => function.Block is not null,
                        AnonymousObjectCreationExpressionSyntax anonymous => anonymous.Initializers.Count > 0,
                        ConditionalExpressionSyntax conditional => conditional.DescendantNodes().OfType<ConditionalExpressionSyntax>().Any(),
                        _ => false
                    }
                );

        private static bool IsLogical(BinaryExpressionSyntax binary) =>
            binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression);

        private static bool IsSameLogicalLeft(BinaryExpressionSyntax binary) =>
            binary.Parent is BinaryExpressionSyntax parent && parent.Left == binary && parent.Kind() == binary.Kind();

        private void PlanArgumentList(ArgumentListSyntax list)
        {
            foreach (ArgumentSyntax argument in list.Arguments)
            {
                Region(argument);
            }

            if (list.Arguments.Count == 0 ||
                Protected(list) ||
                CSharpCanonicalizer.Retained(list, "readability.long-line"))
            {
                return;
            }

            Defer(list.OpenParenToken, columns =>
            {
                // Length is measured on the invocation head only (through the closing parenthesis). An object initializer
                // or other trailing syntax belongs to its own boundary and must not force this argument list to wrap.
                bool wraps = list.Arguments.Any(IsMultilineContent) ||
                    IsMultilineContent(list)
                    ||
                    list.Parent is { } owner &&
                        HeadLong(
                            owner.SpanStart,
                            list.CloseParenToken.Span.End,
                            columns(owner.GetFirstToken().SpanStart)
                        );

                if (!wraps)
                {
                    return;
                }

                foreach (ArgumentSyntax argument in list.Arguments)
                {
                    Break(argument.GetFirstToken(), list.OpenParenToken, 1);
                }

                Break(list.CloseParenToken, list.OpenParenToken, 0);
            });
        }

        private void PlanParameterList(ParameterListSyntax list)
        {
            foreach (ParameterSyntax parameter in list.Parameters)
            {
                Region(parameter);
            }

            // Parameter lists use the three-parameter/long-list threshold, independent of the physical column.
            if ((list.Parameters.Count >= 3 || Flat(list.Parameters.ToString()) >= 100) &&
                !Protected(list) &&
                !CSharpCanonicalizer.Retained(list, "readability.parameters"))
            {
                foreach (ParameterSyntax parameter in list.Parameters)
                {
                    Break(parameter.GetFirstToken(), list.OpenParenToken, 1);
                }

                Break(list.CloseParenToken, list.OpenParenToken, 0);
            }
        }

        private void PlanCollection(CollectionExpressionSyntax collection)
        {
            foreach (CollectionElementSyntax element in collection.Elements)
            {
                Region(element);
            }

            if (collection.Elements.Count == 0 ||
                Protected(collection) ||
                CSharpCanonicalizer.Retained(collection, "readability.long-line"))
            {
                return;
            }

            Defer(
                collection.OpenBracketToken,
                columns =>
                {
                    if (!Long(collection, columns(collection.SpanStart)) && !IsMultilineContent(collection))
                    {
                        return;
                    }

                    foreach (CollectionElementSyntax element in collection.Elements)
                    {
                        Break(element.GetFirstToken(), collection.OpenBracketToken, 1);
                    }

                    Break(collection.CloseBracketToken, collection.OpenBracketToken, 0);
                }
            );
        }

        private void PlanInitializer(InitializerExpressionSyntax initializer)
        {
            foreach (ExpressionSyntax expression in initializer.Expressions)
            {
                Region(expression);
            }

            if (initializer.Expressions.Count == 0 ||
                Protected(initializer) ||
                CSharpCanonicalizer.Retained(initializer, "readability.long-line"))
            {
                return;
            }

            Defer(
                initializer.OpenBraceToken,
                columns =>
                {
                    if (!Long(initializer, columns(initializer.SpanStart)) && !IsMultilineContent(initializer))
                    {
                        return;
                    }

                    foreach (ExpressionSyntax expression in initializer.Expressions)
                    {
                        Break(expression.GetFirstToken(), initializer.OpenBraceToken, 1);
                    }

                    Break(initializer.CloseBraceToken, initializer.OpenBraceToken, 0);
                }
            );
        }

        private void PlanAnonymous(AnonymousObjectCreationExpressionSyntax anonymous)
        {
            if (anonymous.Initializers.Count == 0)
            {
                return;
            }

            // The SDK owns the one-member-per-line expansion and brace placement of anonymous objects once the
            // fixed setting is present (M0034 A2 capability experiment). Custom layout only shifts their interior
            // when an enclosing construct it reflows moves the `new` anchor, so it does not duplicate that expansion.
            Region(anonymous);

            foreach (AnonymousObjectMemberDeclaratorSyntax member in anonymous.Initializers)
            {
                Region(member);
            }
        }

        private void PlanConditional(ConditionalExpressionSyntax conditional)
        {
            Region(conditional);

            if (Protected(conditional))
            {
                return;
            }

            // Nested conditionals always use the vertical form, one continuation level deeper per nesting.
            bool nested = conditional.Ancestors().Any(ancestor => ancestor is ConditionalExpressionSyntax);

            Defer(
                conditional.GetFirstToken(),
                columns =>
                {
                    if (nested || Long(conditional, columns(conditional.SpanStart)) || IsMultilineContent(conditional))
                    {
                        Break(conditional.QuestionToken, conditional.GetFirstToken(), 1);
                        Break(conditional.ColonToken, conditional.GetFirstToken(), 1);
                    }
                }
            );
        }

        private void PlanLogical(BinaryExpressionSyntax root)
        {
            List<BinaryExpressionSyntax> operators = new();
            BinaryExpressionSyntax current = root;

            while (true)
            {
                operators.Add(current);

                if (current.Left is BinaryExpressionSyntax left && left.Kind() == root.Kind())
                {
                    current = left;
                }
                else
                {
                    break;
                }
            }

            foreach (BinaryExpressionSyntax op in operators)
            {
                Region(op.Right);
            }

            Region(root);

            if (Protected(root) || CSharpCanonicalizer.Retained(root, "readability.long-line"))
            {
                return;
            }

            Defer(
                root.GetFirstToken(),
                columns =>
                {
                    if (!Long(root, columns(root.SpanStart)) && !IsMultilineContent(root))
                    {
                        return;
                    }

                    foreach (BinaryExpressionSyntax op in operators)
                    {
                        Break(op.Right.GetFirstToken(), root.GetFirstToken(), 1);
                    }
                }
            );
        }

        private void PlanArrow(ArrowExpressionClauseSyntax arrow)
        {
            ExpressionSyntax body = arrow.Expression;

            if (Protected(arrow))
            {
                return;
            }

            Defer(arrow.ArrowToken, columns =>
            {
                // The body would start on the arrow's line; break after `=>` when it is long there or inherently multi-line.
                bool wraps = body switch
                {
                    BinaryExpressionSyntax binary when IsLogical(binary) && !IsSameLogicalLeft(binary) => Long(
                        binary,
                        columns(body.SpanStart)
                    ) ||
                        IsMultilineContent(binary),
                    ConditionalExpressionSyntax conditional => Long(conditional, columns(body.SpanStart)) ||
                        IsMultilineContent(conditional),
                    InvocationExpressionSyntax invocation => Long(invocation, columns(body.SpanStart)) ||
                        IsMultilineContent(invocation),
                    _ => false
                };

                if (wraps)
                {
                    Break(body.GetFirstToken(), arrow.ArrowToken, 1);
                }
            });
        }

        private void PlanBlock(BlockSyntax block, SyntaxToken anchor)
        {
            if (Protected(block))
            {
                return;
            }

            Break(block.OpenBraceToken, anchor, 0);

            if (SourceNewline(block))
            {
                return;
            }

            foreach (StatementSyntax statement in block.Statements)
            {
                Break(statement.GetFirstToken(), anchor, 1);
            }

            Break(block.CloseBraceToken, anchor, 0);
        }

        private void PlanTry(TryStatementSyntax statement)
        {
            if (Protected(statement))
            {
                return;
            }

            foreach (CatchClauseSyntax clause in statement.Catches)
            {
                Break(clause.CatchKeyword, statement.TryKeyword, 0);
            }

            if (statement.Finally is { } finallyClause)
            {
                Break(finallyClause.FinallyKeyword, statement.TryKeyword, 0);
            }
        }

        private void PlanMembers(SyntaxList<MemberDeclarationSyntax> members)
        {
            for (int index = 1; index < members.Count; index++)
            {
                MemberDeclarationSyntax previous = members[index - 1], current = members[index];

                if (CSharpCanonicalizer.Retained(current, "readability.comments"))
                {
                    continue;
                }

                // Methods, constructors and nested types are separated by exactly one blank line, and so are their
                // boundaries with fields and properties. Adjacent fields and properties may remain grouped.
                Blanks[current.GetFirstToken().SpanStart] = IsBlockMember(previous) || IsBlockMember(current);
            }
        }

        private static bool IsBlockMember(MemberDeclarationSyntax member) => member is BaseMethodDeclarationSyntax or BaseTypeDeclarationSyntax or DelegateDeclarationSyntax;

        private void PlanStatements(SyntaxList<StatementSyntax> statements)
        {
            for (int index = 1; index < statements.Count; index++)
            {
                StatementSyntax previous = statements[index - 1], current = statements[index];

                if (current is LocalFunctionStatementSyntax
                    ||
                    CSharpCanonicalizer.Retained(current, "readability.visual-block") ||
                    CSharpCanonicalizer.Retained(previous, "readability.visual-block")
                    ||
                    HasDirectiveTrivia(current) ||
                    HasDirectiveTrivia(previous))
                {
                    continue;
                }

                bool declarationTransition = (previous is LocalDeclarationStatementSyntax) != (current is LocalDeclarationStatementSyntax);
                bool flowTransition = IsFlow(previous) != IsFlow(current);

                Blanks[current.GetFirstToken().SpanStart] = declarationTransition || flowTransition;
            }
        }

        private static bool IsFlow(StatementSyntax statement) => statement is IfStatementSyntax or SwitchStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or TryStatementSyntax or UsingStatementSyntax or LockStatementSyntax;

        private static bool HasDirectiveTrivia(SyntaxNode node) =>
            node.DescendantTrivia(descendIntoTrivia: true)
            .Any(
                t => t.IsKind(SyntaxKind.DisabledTextTrivia) ||
                    t.HasStructure && t.GetStructure() is DirectiveTriviaSyntax
            );
    }

    private sealed class Walker(
        string source,
        string newline,
        Planner planner
    )
    {
        private readonly Dictionary<int, SyntaxTriviaList> leadingEdits = new();
        private readonly Dictionary<int, SyntaxTriviaList> trailingEdits = new();
        private readonly Dictionary<int, int> columns = new();
        private int lineStartPosition, lineStartColumn;

        public int ColumnOf(int position) =>
            columns.TryGetValue(position, out int column) ? column : lineStartColumn + (position - lineStartPosition);

        public SyntaxNode Run(SyntaxNode root)
        {
            SyntaxToken[] tokens = root.DescendantTokens().ToArray();
            Dictionary<int, int> anchorIndent = new();
            var regions = planner.Regions.OrderBy(region => region.Start).ThenByDescending(region => region.End).ToArray();
            Stack<(int End, int Delta)> stack = new();
            int regionIndex = 0, currentIndent = 0;
            SyntaxToken? previous = null;

            foreach (SyntaxToken token in tokens)
            {
                while (stack.Count > 0 && stack.Peek().End <= token.SpanStart)
                {
                    stack.Pop();
                }

                int shift = stack.Count > 0 ? stack.Peek().Delta : 0;
                int original = OriginalIndent(token.SpanStart);
                SyntaxTriviaList leading = Leading(token);
                int prefix = PrefixLength(leading);
                bool previousEnds = previous is { } prior && CountEol(Trailing(prior)) > 0;
                bool startsLine = previous is null || previousEnds || CountEol(leading, prefix) > 0;

                if (previous is { } prev &&
                    planner.Breaks.TryGetValue(token.SpanStart, out (int Anchor, int Offset) owned))
                {
                    int indent = (anchorIndent.TryGetValue(owned.Anchor, out int anchor) ? anchor : currentIndent) + Step * owned.Offset;

                    EnsureLineEnd(prev);
                    leadingEdits[token.SpanStart] = Build(indent, [], leading, prefix);
                    currentIndent = indent;
                    startsLine = true;
                }
                else if (previous is { } blankPrev && planner.Blanks.TryGetValue(token.SpanStart, out bool required))
                {
                    int previousEol = CountEol(Trailing(blankPrev));

                    if (previousEol == 0)
                    {
                        EnsureLineEnd(blankPrev);
                        previousEol = 1;
                    }

                    int existingEol = CountEol(leading, prefix);
                    int desired = required || previousEol + existingEol >= 2 ? 2 : 1;
                    int indent = original + shift;

                    leadingEdits[token.SpanStart] = Build(
                        indent,
                        Enumerable.Repeat(SyntaxFactory.EndOfLine(newline), Math.Max(0, desired - previousEol)),
                        leading,
                        prefix
                    );
                    currentIndent = indent;
                    startsLine = true;
                }
                else if (startsLine)
                {
                    int indent = original + shift;
                    List<SyntaxTrivia> items = leading.Take(prefix).ToList();
                    int lastEol = items.FindLastIndex(item => item.IsKind(SyntaxKind.EndOfLineTrivia));

                    if (indent != TrailingWidth(items, lastEol))
                    {
                        items.RemoveRange(lastEol + 1, items.Count - lastEol - 1);

                        if (indent > 0)
                        {
                            items.Add(SyntaxFactory.Whitespace(new string(' ', indent)));
                        }

                        leadingEdits[token.SpanStart] = SyntaxFactory.TriviaList(items).AddRange(leading.Skip(prefix));
                    }

                    currentIndent = indent;
                }

                if (startsLine)
                {
                    lineStartPosition = token.SpanStart;
                    lineStartColumn = currentIndent;
                }

                columns[token.SpanStart] = lineStartColumn + (token.SpanStart - lineStartPosition);
                anchorIndent[token.SpanStart] = currentIndent;

                // Length-sensitive decisions for constructs anchored here, in document order (outer before inner).
                if (planner.Deferred.TryGetValue(token.SpanStart, out List<Action<Func<int, int>>>? decisions))
                {
                    foreach (Action<Func<int, int>> decide in decisions)
                    {
                        decide(ColumnOf);
                    }
                }

                while (regionIndex < regions.Length && regions[regionIndex].Start == token.SpanStart)
                {
                    stack.Push((regions[regionIndex].End, currentIndent - original));
                    regionIndex++;
                }

                previous = token;
            }

            if (leadingEdits.Count == 0 && trailingEdits.Count == 0)
            {
                return root;
            }

            HashSet<int> changed = new(leadingEdits.Keys.Concat(trailingEdits.Keys));

            return root.ReplaceTokens(
                tokens.Where(token => changed.Contains(token.SpanStart)),
                (token, _) =>
                {
                    SyntaxToken updated = token;

                    if (leadingEdits.TryGetValue(token.SpanStart, out SyntaxTriviaList leadingValue))
                    {
                        updated = updated.WithLeadingTrivia(leadingValue);
                    }

                    if (trailingEdits.TryGetValue(token.SpanStart, out SyntaxTriviaList trailingValue))
                    {
                        updated = updated.WithTrailingTrivia(trailingValue);
                    }

                    return updated;
                }
            );
        }

        private SyntaxTriviaList Build(
            int indent,
            IEnumerable<SyntaxTrivia> newlines,
            SyntaxTriviaList leading,
            int prefix
        )
        {
            var items = newlines.ToList();

            if (indent > 0)
            {
                items.Add(SyntaxFactory.Whitespace(new string(' ', indent)));
            }

            return SyntaxFactory.TriviaList(items).AddRange(leading.Skip(prefix));
        }

        private void EnsureLineEnd(SyntaxToken token)
        {
            SyntaxTriviaList trailing = Trailing(token);

            if (CountEol(trailing) > 0)
            {
                return;
            }

            int end = trailing.Count;

            while (end > 0 && trailing[end - 1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                end--;
            }

            trailingEdits[token.SpanStart] = SyntaxFactory.TriviaList(trailing.Take(end)).Add(
                SyntaxFactory.EndOfLine(newline)
            );
        }

        private SyntaxTriviaList Leading(SyntaxToken token) =>
            leadingEdits.TryGetValue(token.SpanStart, out SyntaxTriviaList value) ? value : token.LeadingTrivia;

        private SyntaxTriviaList Trailing(SyntaxToken token) =>
            trailingEdits.TryGetValue(token.SpanStart, out SyntaxTriviaList value) ? value : token.TrailingTrivia;

        private static int PrefixLength(SyntaxTriviaList list)
        {
            int count = 0;

            while (count < list.Count &&
                (list[count].IsKind(SyntaxKind.EndOfLineTrivia) || list[count].IsKind(SyntaxKind.WhitespaceTrivia)))
            {
                count++;
            }

            return count;
        }

        private static int CountEol(SyntaxTriviaList list, int count)
        {
            int total = 0;

            for (int index = 0; index < count && index < list.Count; index++)
            {
                if (list[index].IsKind(SyntaxKind.EndOfLineTrivia))
                {
                    total++;
                }
            }

            return total;
        }

        private static int CountEol(SyntaxTriviaList list) => CountEol(list, list.Count);

        private static int TrailingWidth(List<SyntaxTrivia> items, int lastEol)
        {
            int width = 0;

            for (int index = lastEol + 1; index < items.Count; index++)
            {
                if (items[index].IsKind(SyntaxKind.WhitespaceTrivia))
                {
                    width += items[index].Span.Length;
                }
            }

            return width;
        }

        /// <summary>The leading-space width of the physical line containing a position, read from the input text.</summary>
        private int OriginalIndent(int position)
        {
            int lineStart = position == 0 ? 0 : source.LastIndexOf('\n', position - 1) + 1;
            int width = 0;

            while (lineStart + width < source.Length && source[lineStart + width] == ' ')
            {
                width++;
            }

            return width;
        }
    }
}
