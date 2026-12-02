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
        SyntaxNode laidOut = new Walker(text, newline, planner).Run(root);

        return new BoundaryPass(newline).Apply(laidOut);
    }

    /// <summary>Per token: true when the token begins a physical line in the input.</summary>
    private static bool[] NewlineFlags(SyntaxNode root)
    {
        SyntaxToken[] tokens = root.DescendantTokens().ToArray();
        bool[] flags = new bool[tokens.Length];

        for (int index = 0; index < tokens.Length; index++)
        {
            flags[index] = tokens[index].LeadingTrivia.Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia))
                || index > 0 && tokens[index - 1].TrailingTrivia.Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia));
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

        // Right operands whose old trailing-operator newline must be joined after the operator moves to the next line.
        public HashSet<int> LogicalRights { get; } = new();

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
                    case BinaryPatternSyntax pattern when IsLogical(pattern) && !IsSameLogicalLeft(pattern):
                        PlanLogical(pattern);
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
                    case CatchClauseSyntax catchClause:
                        if (catchClause.Block is not null)
                        {
                            PlanBlock(catchClause.Block, catchClause.CatchKeyword);
                        }

                        if (catchClause.Filter is { } filter)
                        {
                            PlanCatchFilter(catchClause, filter);
                        }

                        break;
                    case FinallyClauseSyntax finallyClause when finallyClause.Block is not null:
                        PlanBlock(finallyClause.Block, finallyClause.FinallyKeyword);
                        break;
                    case TryStatementSyntax tryStatement:
                        PlanTry(tryStatement);
                        break;
                // Sibling blank boundaries are evaluated after Walker.Run, against final physical spans.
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
                || node.DescendantNodesAndSelf().Any(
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

        private static bool IsLogical(BinaryPatternSyntax pattern) =>
            pattern.IsKind(SyntaxKind.AndPattern) || pattern.IsKind(SyntaxKind.OrPattern);

        private static bool IsSameLogicalLeft(BinaryExpressionSyntax binary) =>
            binary.Parent is BinaryExpressionSyntax parent
                && parent.Left == binary
                && parent.Kind() == binary.Kind();

        private static bool IsSameLogicalLeft(BinaryPatternSyntax pattern) =>
            pattern.Parent is BinaryPatternSyntax parent
                && parent.Left == pattern
                && parent.Kind() == pattern.Kind();

        private static int LogicalOperatorCount(BinaryExpressionSyntax node) =>
            IsLogical(node)
                ? 1 + (node.Left is BinaryExpressionSyntax left && left.Kind() == node.Kind()
                    ? LogicalOperatorCount(left)
                    : 0)
                    + (node.Right is BinaryExpressionSyntax right && right.Kind() == node.Kind()
                        ? LogicalOperatorCount(right)
                        : 0)
                : 0;

        private static int LogicalOperatorCount(BinaryPatternSyntax node) =>
            IsLogical(node)
                ? 1 + (node.Left is BinaryPatternSyntax left && left.Kind() == node.Kind()
                    ? LogicalOperatorCount(left)
                    : 0)
                    + (node.Right is BinaryPatternSyntax right && right.Kind() == node.Kind()
                        ? LogicalOperatorCount(right)
                        : 0)
                : 0;

        private void PlanArgumentList(ArgumentListSyntax list)
        {
            foreach (ArgumentSyntax argument in list.Arguments)
            {
                Region(argument);
            }

            if (list.Arguments.Count == 0
                || Protected(list)
                || CSharpCanonicalizer.Retained(list, "readability.long-line"))
            {
                return;
            }

            Defer(list.OpenParenToken, columns =>
            {
                // Length is measured on the invocation head only (through the closing parenthesis). An object initializer
                // or other trailing syntax belongs to its own boundary and must not force this argument list to wrap.
                bool wraps = list.Arguments.Any(IsMultilineContent)
                    || list.Arguments.Any(argument => ContainsWrappedLogical(argument, columns))
                    || IsMultilineContent(list)
                    || list.Parent is { } owner
                        && HeadLong(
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

        private bool ContainsWrappedLogical(SyntaxNode node, Func<int, int> columns)
        {
            foreach (SyntaxNode candidate in node.DescendantNodesAndSelf())
            {
                if (candidate is BinaryExpressionSyntax expression
                    && IsLogical(expression)
                    && !IsSameLogicalLeft(expression)
                    && LogicalWrap(expression, LogicalOperatorCount(expression), columns(expression.SpanStart)))
                {
                    return true;
                }

                if (candidate is BinaryPatternSyntax pattern
                    && IsLogical(pattern)
                    && !IsSameLogicalLeft(pattern)
                    && LogicalWrap(pattern, LogicalOperatorCount(pattern), columns(pattern.SpanStart)))
                {
                    return true;
                }
            }

            return false;
        }

        private void PlanParameterList(ParameterListSyntax list)
        {
            foreach (ParameterSyntax parameter in list.Parameters)
            {
                Region(parameter);
            }

            // Parameter lists use the three-parameter/long-list threshold, independent of the physical column.
            if ((list.Parameters.Count >= 3 || Flat(list.Parameters.ToString()) >= 100)
                && !Protected(list)
                && !CSharpCanonicalizer.Retained(list, "readability.parameters"))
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

            if (collection.Elements.Count == 0
                || Protected(collection)
                || CSharpCanonicalizer.Retained(collection, "readability.long-line"))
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

            if (initializer.Expressions.Count == 0
                || Protected(initializer)
                || CSharpCanonicalizer.Retained(initializer, "readability.long-line"))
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
                    if (nested
                        || Long(conditional, columns(conditional.SpanStart))
                        || IsMultilineContent(conditional))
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
                Region(op.OperatorToken.Parent!);
            }

            Region(root);

            if (Protected(root) || CSharpCanonicalizer.Retained(root, "readability.long-line"))
            {
                return;
            }

            if (root.Parent is ParenthesizedExpressionSyntax parenthesized)
            {
                Defer(
                    parenthesized.OpenParenToken,
                    columns =>
                    {
                        int column = columns(parenthesized.OpenParenToken.SpanStart) + 1;

                        if (LogicalWrap(root, operators.Count, column))
                        {
                            Break(root.GetFirstToken(), parenthesized.OpenParenToken, 1);

                            Break(
                                parenthesized.CloseParenToken,
                                ClosingLineAnchor(parenthesized, root.GetFirstToken()),
                                0
                            );
                        }
                    }
                );
            }

            Defer(
                root.GetFirstToken(),
                columns =>
                {
                    if (!LogicalWrap(root, operators.Count, columns(root.SpanStart)))
                    {
                        return;
                    }

                    foreach (BinaryExpressionSyntax op in operators)
                    {
                        ParenthesizedExpressionSyntax? group = root.Parent as ParenthesizedExpressionSyntax;

                        if (group is not null)
                        {
                            Break(root.GetFirstToken(), group.OpenParenToken, 1);
                            Break(group.CloseParenToken, ClosingLineAnchor(group, root.GetFirstToken()), 0);
                        }

                        Break(op.OperatorToken, root.GetFirstToken(), group is null ? 1 : 0);
                        JoinLogicalRight(op.Right.GetFirstToken());
                    }
                }
            );
        }

        private void PlanLogical(BinaryPatternSyntax root)
        {
            List<BinaryPatternSyntax> operators = new();
            BinaryPatternSyntax current = root;

            while (true)
            {
                operators.Add(current);

                if (current.Left is BinaryPatternSyntax left && left.Kind() == root.Kind())
                {
                    current = left;
                }
                else
                {
                    break;
                }
            }

            Region(root);

            if (Protected(root) || CSharpCanonicalizer.Retained(root, "readability.long-line"))
            {
                return;
            }

            if (root.Parent is ParenthesizedPatternSyntax parenthesized)
            {
                Defer(
                    parenthesized.OpenParenToken,
                    columns =>
                    {
                        int column = columns(parenthesized.OpenParenToken.SpanStart) + 1;

                        if (LogicalWrap(root, operators.Count, column))
                        {
                            Break(root.GetFirstToken(), parenthesized.OpenParenToken, 1);

                            Break(
                                parenthesized.CloseParenToken,
                                ClosingLineAnchor(parenthesized, root.GetFirstToken()),
                                0
                            );
                        }
                    }
                );
            }

            Defer(
                root.GetFirstToken(),
                columns =>
                {
                    if (!LogicalWrap(root, operators.Count, columns(root.SpanStart)))
                    {
                        return;
                    }

                    foreach (BinaryPatternSyntax op in operators)
                    {
                        ParenthesizedPatternSyntax? group = root.Parent as ParenthesizedPatternSyntax;

                        if (group is not null)
                        {
                            Break(root.GetFirstToken(), group.OpenParenToken, 1);
                            Break(group.CloseParenToken, ClosingLineAnchor(group, root.GetFirstToken()), 0);
                        }

                        Break(op.OperatorToken, root.GetFirstToken(), group is null ? 1 : 0);
                        JoinLogicalRight(op.Right.GetFirstToken());
                    }
                }
            );
        }

        private void JoinLogicalRight(SyntaxToken token)
=> LogicalRights.Add(token.SpanStart);

        private static SyntaxToken ClosingLineAnchor(SyntaxNode group, SyntaxToken fallback) => group.Parent switch
        {
            BinaryExpressionSyntax { Right: var right } binary when right == group => binary.OperatorToken,
            BinaryPatternSyntax { Right: var right } pattern when right == group => pattern.OperatorToken,
            _ => group.Parent?.GetFirstToken() ?? fallback
        };

        private bool LogicalWrap(
            SyntaxNode root,
            int operatorCount,
            int column
        ) =>
            operatorCount >= 2
                || LogicalLeaves(root) >= 3
                || Long(root, column)
                || IsMultilineContent(root)
                || SourceNewline(root);

        private static int LogicalLeaves(SyntaxNode node) => node switch
        {
            ParenthesizedExpressionSyntax parenthesized when IsLogicalTree(parenthesized.Expression) => LogicalLeaves(
                parenthesized.Expression
            ),
            ParenthesizedPatternSyntax parenthesized => LogicalLeaves(parenthesized.Pattern),
            BinaryExpressionSyntax binary when IsLogical(binary) => LogicalLeaves(binary.Left) + LogicalLeaves(
                binary.Right
            ),
            BinaryPatternSyntax pattern when IsLogical(pattern) => LogicalLeaves(pattern.Left) + LogicalLeaves(
                pattern.Right
            ),
            _ => 1
        };

        private static bool IsLogicalTree(SyntaxNode node) =>
            node is BinaryExpressionSyntax binary && IsLogical(binary)
                || node is BinaryPatternSyntax pattern && IsLogical(pattern);

        private void PlanCatchFilter(CatchClauseSyntax clause, CatchFilterClauseSyntax filter)
        {
            if (Protected(filter) || Protected(clause))
            {
                return;
            }

            Defer(
                filter.OpenParenToken,
                columns =>
                {
                    ExpressionSyntax condition = filter.FilterExpression;

                    bool wraps = condition is BinaryExpressionSyntax expression && IsLogical(expression)
                        ? LogicalWrap(expression, LogicalOperatorCount(expression), columns(expression.SpanStart))
                        : condition is IsPatternExpressionSyntax isPattern
                            && isPattern.Pattern is BinaryPatternSyntax pattern
                            && LogicalWrap(pattern, LogicalOperatorCount(pattern), columns(pattern.SpanStart));

                    if (!wraps)
                    {
                        return;
                    }

                    Break(condition.GetFirstToken(), filter.OpenParenToken, 1);
                    Break(filter.CloseParenToken, clause.CatchKeyword, 0);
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
                    BinaryExpressionSyntax binary when IsLogical(binary) && !IsSameLogicalLeft(binary) => LogicalWrap(
                        binary,
                        LogicalOperatorCount(binary),
                        columns(body.SpanStart)
                    ),
                    IsPatternExpressionSyntax isPattern when isPattern.Pattern is BinaryPatternSyntax pattern => LogicalWrap(
                        pattern,
                        LogicalOperatorCount(pattern),
                        columns(body.SpanStart)
                    ),
                    ConditionalExpressionSyntax conditional => Long(conditional, columns(body.SpanStart))
                        || IsMultilineContent(conditional),
                    InvocationExpressionSyntax invocation => Long(invocation, columns(body.SpanStart))
                        || IsMultilineContent(invocation),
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

                if (planner.LogicalRights.Contains(token.SpanStart)
                    && previous is { } logicalOperator
                    && IsLogicalOperator(logicalOperator))
                {
                    leading = SyntaxFactory.TriviaList().AddRange(leading.Skip(prefix));
                    prefix = 0;

                    SyntaxTriviaList operatorTrailing = Trailing(logicalOperator);

                    if (CountEol(operatorTrailing) > 0)
                    {
                        trailingEdits[logicalOperator.SpanStart] = SyntaxFactory.TriviaList(
                            SyntaxFactory.Whitespace(" ")
                        );
                    }

                    leadingEdits[token.SpanStart] = leading;
                }

                bool previousEnds = previous is { } prior && CountEol(Trailing(prior)) > 0;

                bool startsLine = previous is null
                    || previousEnds
                    || CountEol(leading, prefix) > 0;

                if (previous is { } prev
                    && planner.Breaks.TryGetValue(token.SpanStart, out (int Anchor, int Offset) owned))
                {
                    int indent = (anchorIndent.TryGetValue(owned.Anchor, out int anchor) ? anchor : currentIndent) + Step * owned.Offset;

                    EnsureLineEnd(prev);
                    leadingEdits[token.SpanStart] = Build(indent, [], leading, prefix);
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

            while (count < list.Count
                && (list[count].IsKind(SyntaxKind.EndOfLineTrivia) || list[count].IsKind(SyntaxKind.WhitespaceTrivia)))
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

        private static bool IsLogicalOperator(SyntaxToken token) =>
            token.IsKind(SyntaxKind.AmpersandAmpersandToken)
                || token.IsKind(SyntaxKind.BarBarToken)
                || token.IsKind(SyntaxKind.AndKeyword)
                || token.IsKind(SyntaxKind.OrKeyword);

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

    /// <summary>Applies sibling blank boundaries using the final spans produced by the one layout walk.</summary>
    private sealed class BoundaryPass(string newline)
    {
        private readonly Dictionary<int, (bool Blank, string Indent)> required = new();
        private Microsoft.CodeAnalysis.Text.SourceText layoutText = null!;

        public SyntaxNode Apply(SyntaxNode root)
        {
            string text = root.ToFullString();

            layoutText = Microsoft.CodeAnalysis.Text.SourceText.From(text);

            foreach (SyntaxNode node in root.DescendantNodesAndSelf())
            {
                switch (node)
                {
                    case TypeDeclarationSyntax type:
                        Members(type.Members, text);
                        break;
                    case BaseNamespaceDeclarationSyntax ns:
                        Members(ns.Members, text);
                        break;
                    case CompilationUnitSyntax unit:
                        Members(unit.Members, text);

                        var globals = unit.Members.OfType<GlobalStatementSyntax>().ToArray();

                        Statements(globals.Select(item => item.Statement).ToArray(), text);
                        break;
                    case BlockSyntax block:
                        Statements(block.Statements.ToArray(), text);
                        break;
                    case SwitchSectionSyntax section:
                        Statements(section.Statements.ToArray(), text);
                        break;
                }
            }

            if (required.Count == 0)
            {
                return root;
            }

            SyntaxToken[] tokens = root.DescendantTokens().ToArray();
            Dictionary<int, SyntaxTriviaList> trailing = new();
            Dictionary<int, SyntaxTriviaList> leading = new();
            SyntaxToken? previous = null;

            foreach (SyntaxToken token in tokens)
            {
                if (previous is { } prior
                    && required.TryGetValue(token.SpanStart, out (bool Blank, string Indent) boundary))
                {
                    SyntaxTriviaList before = leading.TryGetValue(token.SpanStart, out SyntaxTriviaList existingLeading)
                        ? existingLeading
                        : token.LeadingTrivia;

                    SyntaxTriviaList after = trailing.TryGetValue(
                        prior.SpanStart,
                        out SyntaxTriviaList existingTrailing
                    )
                        ? existingTrailing
                        : prior.TrailingTrivia;

                    if (boundary.Blank)
                    {
                        int afterEol = CountEol(after);

                        if (afterEol == 0)
                        {
                            int end = after.Count;

                            while (end > 0 && after[end - 1].IsKind(SyntaxKind.WhitespaceTrivia))
                            {
                                end--;
                            }

                            after = SyntaxFactory.TriviaList(after.Take(end)).Add(SyntaxFactory.EndOfLine(newline));
                            afterEol = 1;
                        }

                        int prefix = PrefixLength(before);
                        var items = BoundaryPrefix(before, prefix, Math.Max(0, 2 - afterEol), boundary.Indent);

                        items.AddRange(before.Skip(prefix));
                        leading[token.SpanStart] = SyntaxFactory.TriviaList(items);
                        trailing[prior.SpanStart] = after;
                    }
                    else
                    {
                        // Compact excess whitespace-only blank lines without touching attached comments.
                        int prefix = PrefixLength(before);
                        int total = CountEol(after) + CountEol(before.Take(prefix));

                        if (total > 2 && before.Skip(prefix).All(t => !t.IsKind(SyntaxKind.EndOfLineTrivia)))
                        {
                            int keep = Math.Max(0, 2 - CountEol(after));

                            leading[token.SpanStart] = SyntaxFactory.TriviaList(
                                BoundaryPrefix(before, prefix, keep, boundary.Indent)
                            ).AddRange(
                                before.Skip(prefix)
                            );
                        }
                    }
                }

                previous = token;
            }

            HashSet<int> changed = new(leading.Keys.Concat(trailing.Keys));

            return root.ReplaceTokens(
                tokens.Where(token => changed.Contains(token.SpanStart)),
                (token, _) =>
                {
                    if (leading.TryGetValue(token.SpanStart, out SyntaxTriviaList lead))
                    {
                        token = token.WithLeadingTrivia(lead);
                    }

                    if (trailing.TryGetValue(token.SpanStart, out SyntaxTriviaList trail))
                    {
                        token = token.WithTrailingTrivia(trail);
                    }

                    return token;
                }
            );
        }

        private void Members(IReadOnlyList<MemberDeclarationSyntax> members, string text)
        {
            for (int i = 1; i < members.Count; i++)
            {
                MemberDeclarationSyntax previous = members[i - 1], current = members[i];

                if (ProtectedBoundary(previous, current))
                {
                    continue;
                }

                bool always = IsBlockMember(previous)
                    || IsBlockMember(current)
                    || IsProperty(previous)
                    || IsProperty(current);

                Mark(
                    previous,
                    current,
                    always
                        || Multiline(previous)
                        || Multiline(current),
                    text
                );
            }
        }

        private void Statements(IReadOnlyList<StatementSyntax> statements, string text)
        {
            for (int i = 1; i < statements.Count; i++)
            {
                StatementSyntax previous = statements[i - 1], current = statements[i];

                if (ProtectedBoundary(previous, current))
                {
                    continue;
                }

                bool declarationTransition = (previous is LocalDeclarationStatementSyntax) != (current is LocalDeclarationStatementSyntax);
                bool flow = IsFlow(previous) || IsFlow(current);
                bool localFunction = previous is LocalFunctionStatementSyntax || current is LocalFunctionStatementSyntax;

                Mark(
                    previous,
                    current,
                    declarationTransition
                        || flow
                        || localFunction
                        || Multiline(previous)
                        || Multiline(current),
                    text
                );
            }
        }

        private void Mark(
            SyntaxNode previous,
            SyntaxNode current,
            bool blank,
            string text
        ) => required[current.GetFirstToken().SpanStart] = (blank, LineIndent(text, current.GetFirstToken().SpanStart));

        private static string LineIndent(string text, int position)
        {
            int lineStart = position == 0 ? 0 : text.LastIndexOf('\n', position - 1) + 1;
            int end = lineStart;

            while (end < position && text[end] is ' ' or '\t')
            {
                end++;
            }

            return text[lineStart..end];
        }

        private bool Multiline(SyntaxNode node)
        {
            int start = node is MemberDeclarationSyntax member ? MemberCodeStart(member) : node.SpanStart;

            return layoutText.Lines.GetLineFromPosition(start).LineNumber
                != layoutText.Lines.GetLineFromPosition(node.Span.End).LineNumber;
        }

        private static int MemberCodeStart(MemberDeclarationSyntax member) => member.ChildNodes()
            .FirstOrDefault(
                child => child is not AttributeListSyntax
            )?.SpanStart ?? member.SpanStart;

        private static bool ProtectedBoundary(SyntaxNode previous, SyntaxNode current) =>
            CSharpCanonicalizer.Retained(previous, "readability.visual-block")
                || CSharpCanonicalizer.Retained(current, "readability.visual-block")
                || CSharpCanonicalizer.Retained(previous, "readability.comments")
                || CSharpCanonicalizer.Retained(current, "readability.comments")
                || HasDirectiveTrivia(previous)
                || HasDirectiveTrivia(current);

        private static bool IsBlockMember(MemberDeclarationSyntax member) =>
            member is BaseMethodDeclarationSyntax
                or BaseTypeDeclarationSyntax
                or DelegateDeclarationSyntax
                || member is EventDeclarationSyntax { AccessorList: not null };

        private static bool IsProperty(MemberDeclarationSyntax member) =>
            member is PropertyDeclarationSyntax or IndexerDeclarationSyntax;

        private static bool IsFlow(StatementSyntax statement) =>
            statement is IfStatementSyntax
                or SwitchStatementSyntax
                or ForStatementSyntax
                or ForEachStatementSyntax
                or ForEachVariableStatementSyntax
                or WhileStatementSyntax
                or DoStatementSyntax
                or TryStatementSyntax
                or UsingStatementSyntax
                or LockStatementSyntax
                or CheckedStatementSyntax
                or UnsafeStatementSyntax
                or FixedStatementSyntax
                or BlockSyntax;

        private static bool HasDirectiveTrivia(SyntaxNode node) =>
            node.DescendantTrivia(descendIntoTrivia: true).Any(
                t => t.IsKind(SyntaxKind.DisabledTextTrivia)
                    || t.HasStructure && t.GetStructure() is DirectiveTriviaSyntax
            );

        private static int PrefixLength(SyntaxTriviaList list)
        {
            int i = 0;

            while (i < list.Count
                && (list[i].IsKind(SyntaxKind.EndOfLineTrivia) || list[i].IsKind(SyntaxKind.WhitespaceTrivia)))
            {
                i++;
            }

            return i;
        }

        private List<SyntaxTrivia> BoundaryPrefix(
            SyntaxTriviaList before,
            int prefix,
            int eolCount,
            string lineIndent
        )
        {
            var items = Enumerable.Repeat(SyntaxFactory.EndOfLine(newline), eolCount).ToList();

            if (lineIndent.Length > 0)
            {
                items.Add(SyntaxFactory.Whitespace(lineIndent));
            }

            return items;
        }

        private static int CountEol(IEnumerable<SyntaxTrivia> list) =>
            list.Count(t => t.IsKind(SyntaxKind.EndOfLineTrivia));

        private static int CountEol(SyntaxTriviaList list) => CountEol((IEnumerable<SyntaxTrivia>)list);
    }
}
