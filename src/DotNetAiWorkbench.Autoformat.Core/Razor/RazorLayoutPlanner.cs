namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>One ordered source-span replacement. Every edit replaces whitespace-owned text only: a structural gap, a tag-internal separator, a directive separator, or a Roslyn-formatted embedded C# fragment.</summary>
internal sealed record RazorEdit(int Start, int End, string Replacement, string Owner);

/// <summary>A deliberate, source-level ineligibility: the file is left byte-identical and reported with its position and reason.</summary>
internal sealed record RazorSkip(string Reason, int Line, int Column);

/// <summary>The planned result for one file: the proposed bytes after verified edits, or a skip. An unchanged file has no edits.</summary>
internal sealed record RazorLayoutPlan(string Original, string Proposed, RazorSkip? Skip, IReadOnlyList<RazorEdit> Edits, IReadOnlyList<string> Notices)
{
    public bool Changed => Skip is null && !string.Equals(Original, Proposed, StringComparison.Ordinal);
}

/// <summary>
/// The structural Razor layout planner. It walks the projection of one component and emits ordered, disjoint whitespace edits: canonical
/// structural gaps for element-only bodies and top-level sibling groups, tag-internal attribute layout, directive separators, Allman
/// control-flow braces and clauses, and Roslyn-formatted embedded C# fragments. Mixed or opaque content, protected literals and comments are
/// never rewritten; they are recorded as protected spans and verified byte-identical after the edits are applied.
/// </summary>
internal sealed class RazorLayoutPlanner
{
    internal const int MaxColumns = 120;
    internal const int IndentWidth = 4;

    private static readonly HashSet<string> ControlKeywords = new(StringComparer.Ordinal) { "if", "for", "foreach", "while", "switch", "try", "using", "lock", "else", "catch", "finally" };
    private static readonly HashSet<string> HeaderKeywords = new(StringComparer.Ordinal) { "if", "for", "foreach", "while", "switch", "using", "lock", "catch" };
    private static readonly HashSet<string> OpaqueElements = new(StringComparer.OrdinalIgnoreCase) { "pre", "textarea", "script", "style" };

    /// <summary>The explicit Razor literal element: its bytes are preserved verbatim in both ordinary and mixed traversal.</summary>
    private const string LiteralIsland = "text";

    private readonly RazorDocument document;
    private readonly string text;
    private readonly string newline;
    private readonly List<RazorEdit> edits = [];
    private readonly List<(int Start, int End)> protectedSpans = [];
    private readonly List<string> notices = [];

    private RazorLayoutPlanner(RazorDocument document)
    {
        this.document = document;
        text = document.Text;
        newline = DetectNewline(text);
    }

    /// <summary>Plans the layout of one parsed component. The proposed bytes are verified against the original projection before they are returned.</summary>
    internal static RazorLayoutPlan Plan(RazorDocument document, Func<string, RazorDocument> reparse)
    {
        RazorSkip? skip = RazorSourceEligibility.Classify(document);
        if (skip is not null) { return new RazorLayoutPlan(document.Text, document.Text, skip, [], []); }

        var planner = new RazorLayoutPlanner(document);
        planner.PlanRoot();
        IReadOnlyList<RazorEdit> ordered = planner.Ordered();
        string proposed = Apply(document.Text, ordered);
        RazorLayoutVerifier.Verify(document, proposed, ordered, planner.protectedSpans, reparse);
        return new RazorLayoutPlan(document.Text, proposed, null, ordered, planner.notices);
    }

    /// <summary>The first newline sequence of the source (CRLF or LF); LF when the source has none.</summary>
    internal static string DetectNewline(string source)
    {
        int index = source.IndexOf('\n');
        return index > 0 && source[index - 1] == '\r' ? "\r\n" : "\n";
    }

    private void PlanRoot()
    {
        RazorNode markup = document.Root.Children.Select(i => document.Nodes[i]).First(node => node.Kind == "MarkupBlock");
        // The top level has no edge gaps: the bytes before the first item and after the last item belong to the file itself.
        Container(ChildNodes(markup), 0, text.Length, depth: 0, closeIndent: 0, mixed: false, edgeGaps: false);
    }

    /// <summary>
    /// One container of sibling items. Any inline item (literal text, an expression or an unknown construct) makes the container mixed: its
    /// bytes are preserved, and only the tag-internal layout of its descendant elements may change. Otherwise the gaps between structural items
    /// are rewritten to canonical structural whitespace, and each item is laid out at the container's depth.
    /// </summary>
    private void Container(List<RazorNode> items, int regionStart, int regionEnd, int depth, int closeIndent, bool mixed, bool edgeGaps)
    {
        List<RazorNode> core = items.Where(node => CoreWidth(node) > 0).OrderBy(CoreStart).ToList();
        if (core.Count == 0) { return; }

        // A body whose only content is explicit expressions (no literal text, no other markup) takes internal expression layout only: the
        // @( ) delimiters, the element adjacency and every text byte are unchanged.
        if (!mixed && core.All(node => ExplicitOf(node) is not null))
        {
            foreach (RazorNode node in core) { ExplicitLayout(ExplicitOf(node)!); }
            return;
        }

        if (mixed || core.Any(node => Classify(node) == ItemKind.Inline))
        {
            var exceptions = new List<(int Start, int End)>();
            foreach (RazorNode node in core)
            {
                if (Classify(node) == ItemKind.Element) { exceptions.AddRange(MixedTags(node, depth)); }
            }

            ProtectExcept(regionStart, regionEnd, exceptions);
            return;
        }

        string indent = Indent(depth);
        if (edgeGaps) { ReplaceGap(regionStart, CoreStart(core[0]), newline + indent); }

        for (int i = 0; i + 1 < core.Count; i++)
        {
            RazorNode previous = core[i];
            RazorNode next = core[i + 1];
            int start = CoreEnd(previous);
            int end = CoreStart(next);
            ReplaceGap(start, end, SiblingGap(text[start..end], Classify(previous), Classify(next), indent));
        }

        if (edgeGaps) { ReplaceGap(CoreEnd(core[^1]), regionEnd, newline + Indent(closeIndent)); }

        foreach (RazorNode node in core)
        {
            switch (Classify(node))
            {
                case ItemKind.Element: Element(node, depth); break;
                case ItemKind.Directive: Directive(node); break;
                case ItemKind.Code: Code(node, depth); break;
                case ItemKind.Control: Control(node, depth); break;
                case ItemKind.Comment: Protect(CoreStart(node), CoreEnd(node)); break;
            }
        }
    }

    /// <summary>
    /// Canonical whitespace between two structural siblings: a line break in the file's newline sequence, a blank line around a directive group
    /// boundary, or a blank line that already existed.
    /// </summary>
    private string SiblingGap(string original, ItemKind previous, ItemKind next, string indent)
    {
        int breaks = original.Count(ch => ch == '\n');
        bool directiveBoundary = (previous == ItemKind.Directive) != (next == ItemKind.Directive);
        bool blank = directiveBoundary || breaks >= 2;
        return (blank ? newline + newline : newline) + indent;
    }

    /// <summary>The explicit expression of an item (`@( ... )`), or null when the item is anything else.</summary>
    private RazorNode? ExplicitOf(RazorNode node)
    {
        if (node.Kind == "CSharpExplicitExpression") { return node; }
        if (node.Kind != "CSharpCodeBlock" || node.Children.Count != 1) { return null; }
        RazorNode child = document.Nodes[node.Children[0]];
        return child.Kind == "CSharpExplicitExpression" ? child : null;
    }

    /// <summary>
    /// Internal layout of one explicit expression: the expression between its parentheses is formatted by Roslyn when that is proven
    /// token-preserving; the delimiters and all surrounding bytes stay unchanged. An unsafe expression is left unchanged with a notice.
    /// </summary>
    private void ExplicitLayout(RazorNode explicitNode)
    {
        List<RazorNode> leaves = Leaves(explicitNode);
        RazorNode? open = leaves.FirstOrDefault(token => token.Kind == "LeftParenthesis");
        RazorNode? close = leaves.LastOrDefault(token => token.Kind == "RightParenthesis");
        if (open is null || close is null || close.Start <= open.End) { return; }
        string inner = text[open.End..close.Start];
        if (inner.All(IsWhitespace)) { return; }
        string? formatted = RazorCSharpLayout.FormatExpression(inner);
        if (formatted is null)
        {
            Protect(open.Start, close.End);
            Notice(open.Start, "explicit expression kept unchanged: it contains a multi-line literal or comment, or it cannot be formatted without changing its tokens");
            return;
        }

        Replace(open.End, close.Start, formatted, "csharp");
    }

    private void Element(RazorNode element, int depth)
    {
        RazorNode? startTag = ChildOfKind(element, "MarkupStartTag");
        RazorNode? endTag = ChildOfKind(element, "MarkupEndTag");
        if (startTag is null) { return; }

        // An explicit Razor <text> island is literal bytes: the whole element is protected, not just its body.
        if (ElementName(startTag) == LiteralIsland) { Protect(element.Start, element.End); return; }

        TagLayout(startTag, depth, mixed: false);
        if (endTag is not null) { EndTagLayout(endTag); }
        if (ChildOfKind(startTag, "ForwardSlash") is not null || endTag is null) { return; }

        if (OpaqueElements.Contains(ElementName(startTag)))
        {
            // Opaque bodies (pre, textarea, script, style) are protected verbatim, boundary whitespace included.
            Protect(startTag.End, endTag.Start);
            return;
        }

        List<RazorNode> body = ChildNodes(element).Where(child => child.Kind is not ("MarkupStartTag" or "MarkupEndTag")).ToList();
        Container(body, startTag.End, endTag.Start, depth + 1, depth, mixed: false, edgeGaps: true);
    }

    /// <summary>
    /// The tag-internal layout of a mixed-content element and its descendant elements. Their bodies are never rewritten; only start and end
    /// tags are laid out. Returns the rewritable tag ranges, which are excluded from the protected spans of the mixed container.
    /// </summary>
    private List<(int Start, int End)> MixedTags(RazorNode element, int depth)
    {
        var ranges = new List<(int Start, int End)>();
        RazorNode? startTag = ChildOfKind(element, "MarkupStartTag");
        RazorNode? endTag = ChildOfKind(element, "MarkupEndTag");
        if (startTag is null) { return ranges; }

        // An explicit Razor <text> island is literal: no tag or descendant is rewritten, so the whole element stays protected.
        if (ElementName(startTag) == LiteralIsland) { return ranges; }

        TagLayout(startTag, depth, mixed: true);
        ranges.Add((startTag.Start, startTag.End));
        if (endTag is not null)
        {
            EndTagLayout(endTag);
            ranges.Add((endTag.Start, endTag.End));
        }

        // An opaque body (pre, textarea, script, style) keeps its outer tags laid out but its body, and every descendant tag, is protected.
        if (endTag is null || ChildOfKind(startTag, "ForwardSlash") is not null || OpaqueElements.Contains(ElementName(startTag))) { return ranges; }
        foreach (RazorNode child in ChildNodes(element))
        {
            if (child.Kind == "MarkupElement") { ranges.AddRange(MixedTags(child, depth)); }
        }

        return ranges;
    }

    /// <summary>
    /// Tag-internal layout: attributes on one line (two or fewer, within 120 columns) or one per line with the closing delimiter on the last
    /// attribute line; a single space before a self-closing slash and none before a closing angle. Attribute bytes are re-emitted verbatim.
    /// </summary>
    private void TagLayout(RazorNode startTag, int depth, bool mixed)
    {
        RazorNode? nameToken = ChildOfKind(startTag, "Text");
        if (nameToken is null) { return; }
        bool selfClosing = ChildOfKind(startTag, "ForwardSlash") is not null;
        RazorNode? closingToken = ChildOfKind(startTag, selfClosing ? "ForwardSlash" : "CloseAngle");
        if (closingToken is null) { return; }

        var attributes = new List<(int Start, int End)>();
        foreach (RazorNode child in ChildNodes(startTag))
        {
            switch (child.Kind)
            {
                case "OpenAngle":
                case "Text":
                case "ForwardSlash":
                case "CloseAngle":
                    break;
                case "MarkupMiscAttributeContent":
                    // Miscellaneous tag content is layout only when it is whitespace; any other bytes make the whole tag opaque.
                    if (!text[child.Start..child.End].All(IsWhitespace)) { Protect(startTag.Start, startTag.End); return; }
                    break;
                case "MarkupAttributeBlock":
                case "MarkupMinimizedAttributeBlock":
                    attributes.Add(AttributeCore(child));
                    break;
                default:
                    // An unknown tag construct (a tag helper or an unexpected token) is opaque: the whole tag stays unchanged.
                    Protect(startTag.Start, startTag.End);
                    return;
            }
        }

        if (attributes.Any(attribute => text[attribute.Start..attribute.End].Contains('\n') || text[attribute.Start..attribute.End].Contains('\r')))
        {
            // A multi-line attribute value is opaque: its bytes and the separators around it stay unchanged.
            Protect(nameToken.End, startTag.End);
            return;
        }

        // The separators are the gaps between the name, the attributes and the closing delimiter. Each gap must be pure whitespace; any other
        // bytes in a gap make the tag opaque rather than guessed.
        var gaps = new List<(int Start, int End)>();
        int previous = nameToken.End;
        foreach ((int start, int end) in attributes)
        {
            gaps.Add((previous, start));
            previous = end;
        }

        gaps.Add((previous, closingToken.Start));
        if (gaps.Any(gap => !text[gap.Start..gap.End].All(IsWhitespace)))
        {
            Protect(nameToken.End, startTag.End);
            return;
        }

        int tagColumn = mixed ? ColumnOf(startTag.Start) : depth * IndentWidth;
        int nameLength = nameToken.End - nameToken.Start;
        int singleWidth = tagColumn + 1 + nameLength + attributes.Sum(attribute => 1 + (attribute.End - attribute.Start)) + (selfClosing ? 3 : 1);
        bool singleLine = attributes.Count == 0 || (attributes.Count <= 2 && singleWidth <= MaxColumns);
        string attributeIndent = new(' ', mixed ? tagColumn + IndentWidth : (depth + 1) * IndentWidth);
        string closingGap = selfClosing ? " " : string.Empty;
        for (int i = 0; i < gaps.Count; i++)
        {
            bool last = i == gaps.Count - 1;
            string replacement = last ? closingGap : singleLine ? " " : newline + attributeIndent;
            Replace(gaps[i].Start, gaps[i].End, replacement, "tag");
        }

        // Whitespace on either side of an attribute's equals sign is tag syntax, proven by its syntax-only ancestry; value bytes are never touched.
        RazorNode[] leaves = Leaves(startTag).ToArray();
        for (int i = 0; i < leaves.Length; i++)
        {
            if (leaves[i].Kind != "Whitespace" || leaves[i].Width == 0 || !IsSyntaxLeaf(leaves[i], startTag)) { continue; }
            RazorNode? before = PreviousNonWhitespace(leaves, i);
            RazorNode? after = NextNonWhitespace(leaves, i);
            if (before?.Kind == "Equals" || after?.Kind == "Equals") { Replace(leaves[i].Start, leaves[i].End, string.Empty, "tag"); }
        }
    }

    /// <summary>The core extent of an attribute: from its first to its last non-whitespace leaf (the separator before it is a gap).</summary>
    private (int Start, int End) AttributeCore(RazorNode attribute)
    {
        RazorNode[] leaves = Leaves(attribute).Where(token => token.Width > 0 && token.Kind is not ("Whitespace" or "NewLine")).ToArray();
        if (leaves.Length == 0) { return (attribute.Start, attribute.End); }
        return (leaves[0].Start, leaves[^1].End);
    }

    /// <summary>A leaf is tag syntax when no ancestor below its tag is a value, an expression or another Razor construct.</summary>
    private bool IsSyntaxLeaf(RazorNode leaf, RazorNode startTag)
    {
        for (int parent = leaf.Parent; parent >= 0 && parent != startTag.Index; parent = document.Nodes[parent].Parent)
        {
            string kind = document.Nodes[parent].Kind;
            if (kind is "GenericBlock" || kind.StartsWith("MarkupLiteralAttributeValue", StringComparison.Ordinal) || kind.StartsWith("MarkupDynamicAttributeValue", StringComparison.Ordinal)
                || kind.StartsWith("CSharp", StringComparison.Ordinal) || kind.StartsWith("Razor", StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static RazorNode? PreviousNonWhitespace(RazorNode[] leaves, int index)
    {
        for (int i = index - 1; i >= 0; i--) { if (leaves[i].Kind is not ("Whitespace" or "NewLine") && leaves[i].Width > 0) { return leaves[i]; } }
        return null;
    }

    private static RazorNode? NextNonWhitespace(RazorNode[] leaves, int index)
    {
        for (int i = index + 1; i < leaves.Length; i++) { if (leaves[i].Kind is not ("Whitespace" or "NewLine") && leaves[i].Width > 0) { return leaves[i]; } }
        return null;
    }

    /// <summary>An end tag has no internal whitespace before its closing angle; that separator is removed.</summary>
    private void EndTagLayout(RazorNode endTag)
    {
        RazorNode? nameToken = ChildOfKind(endTag, "Text");
        if (nameToken is null) { return; }
        string tail = text[nameToken.End..endTag.End];
        if (tail.Length > 1 && tail[^1] == '>' && tail[..^1].All(IsWhitespace))
        {
            Replace(nameToken.End, endTag.End, ">", "tag");
        }
    }

    /// <summary>Directive separator canonicalization: a single space between a directive name and its argument, where both are tokens of the directive.</summary>
    private void Directive(RazorNode directive)
    {
        // Only the separator immediately after the directive name is canonicalized; spacing inside the directive body is never rewritten.
        List<RazorNode> leaves = Leaves(directive);
        int name = leaves.FindIndex(token => token.Kind is "Keyword" or "Identifier");
        if (name < 0 || name + 2 >= leaves.Count) { return; }
        RazorNode separator = leaves[name + 1];
        RazorNode argument = leaves[name + 2];
        if (separator.Kind == "Whitespace" && separator.Width > 0 && IsSpacesOnly(separator) && argument.Kind is not ("Whitespace" or "NewLine"))
        {
            Replace(separator.Start, separator.End, " ", "directive");
        }
    }

    /// <summary>
    /// An embedded member block (@code or @functions): the Allman brace starts its own line at the structural indentation, and the members
    /// are formatted by Roslyn. A fragment that Roslyn cannot format safely stays unchanged.
    /// </summary>
    private void Code(RazorNode node, int depth)
    {
        if (node.Kind == "CSharpStatement")
        {
            StatementBlock(node, depth);
            return;
        }

        RazorNode? directive = DirectChild(node, "RazorDirective");
        if (directive is null) { return; }
        List<RazorNode> leaves = Leaves(directive);
        RazorNode? name = leaves.FirstOrDefault(token => token.Kind is "Identifier" or "Keyword");
        RazorNode? open = leaves.FirstOrDefault(token => token.Kind == "LeftBrace");
        RazorNode? close = leaves.LastOrDefault(token => token.Kind == "RightBrace");
        if (name is null || open is null || close is null || close.Start <= open.End) { return; }

        string indent = Indent(depth);
        string inner = text[open.End..close.Start];
        string replacement;
        if (inner.All(IsWhitespace))
        {
            replacement = newline + indent;
        }
        else
        {
            IReadOnlyList<string>? lines = RazorCSharpLayout.FormatMembers(inner);
            if (lines is null)
            {
                Protect(open.Start, close.End);
                Notice(open.Start, "embedded C# member block kept unchanged: it contains a multi-line literal or comment, or it cannot be formatted without changing its tokens");
                return;
            }

            string bodyIndent = Indent(depth + 1);
            replacement = newline + string.Join(newline, lines.Select(line => line.Length == 0 ? string.Empty : bodyIndent + line)) + newline + indent;
        }

        ReplaceGap(name.End, open.Start, newline + indent);
        Replace(open.End, close.Start, replacement, "csharp");
    }

    /// <summary>A complete C# statement block (@{ ... }): the statements are formatted; the braces keep their line.</summary>
    private void StatementBlock(RazorNode statement, int depth)
    {
        List<RazorNode> leaves = Leaves(statement);
        RazorNode? open = leaves.FirstOrDefault(token => token.Kind == "LeftBrace");
        RazorNode? close = leaves.LastOrDefault(token => token.Kind == "RightBrace");
        if (open is null || close is null || close.Start <= open.End) { return; }
        string inner = text[open.End..close.Start];
        if (inner.All(IsWhitespace)) { return; }
        IReadOnlyList<string>? lines = RazorCSharpLayout.FormatStatements(inner);
        if (lines is null)
        {
            Protect(open.Start, close.End);
            Notice(open.Start, "embedded C# statement block kept unchanged: it contains a multi-line literal or comment, or it cannot be formatted without changing its tokens");
            return;
        }

        string bodyIndent = Indent(depth + 1);
        Replace(open.End, close.Start, newline + string.Join(newline, lines.Select(line => line.Length == 0 ? string.Empty : bodyIndent + line)) + newline + Indent(depth), "csharp");
    }

    /// <summary>
    /// A control-flow statement and its clauses (if, else if, else, for, foreach, while, switch, try, catch, finally, using, lock). The whole
    /// statement is analysed before any edit is planned; an ambiguous statement stays unchanged.
    /// </summary>
    private void Control(RazorNode block, int depth)
    {
        List<RazorNode> leaves = Leaves(block);
        var plan = new List<RazorEdit>();
        var bodies = new List<(RazorNode Open, RazorNode Close, List<RazorNode> Items)>();
        if (!AnalyzeControl(block, leaves, depth, plan, bodies)) { return; }

        edits.AddRange(plan);
        foreach (var body in bodies)
        {
            Container(body.Items, body.Open.End, body.Close.Start, depth + 1, depth, mixed: false, edgeGaps: true);
        }
    }

    private bool AnalyzeControl(RazorNode block, List<RazorNode> leaves, int depth, List<RazorEdit> plan, List<(RazorNode Open, RazorNode Close, List<RazorNode> Items)> bodies)
    {
        string indent = Indent(depth);
        int index = NextNonTrivia(leaves, 0);
        if (index < 0 || leaves[index].Kind != "Transition" && leaves[index].Kind != "Keyword") { return false; }
        if (leaves[index].Kind == "Transition") { index = NextNonTrivia(leaves, index + 1); }
        if (index < 0 || leaves[index].Kind != "Keyword" || !ControlKeywords.Contains(TokenText(leaves[index]))) { return false; }

        RazorNode? previousClose = null;
        while (true)
        {
            RazorNode clause = leaves[index];
            RazorNode keyword = clause;
            string word = TokenText(keyword);
            if (word == "else")
            {
                // "else if" is one clause: its header keyword is the if that follows the else, and the else keeps its line.
                int next = NextNonTrivia(leaves, index + 1);
                if (next >= 0 && leaves[next].Kind == "Keyword" && TokenText(leaves[next]) == "if") { index = next; keyword = leaves[index]; word = "if"; }
            }

            if (previousClose is not null)
            {
                // The clause's first keyword (else, catch, finally or if) starts its own line, at the owning indentation.
                plan.Add(new RazorEdit(previousClose.End, clause.Start, newline + indent, "control"));
            }

            int cursor = index + 1;
            int headerEnd = keyword.End;
            if (HeaderKeywords.Contains(word))
            {
                int parenOpen = NextNonTrivia(leaves, cursor);
                if (parenOpen < 0 || leaves[parenOpen].Kind != "LeftParenthesis") { return false; }
                int parenClose = MatchingParen(leaves, parenOpen);
                if (parenClose < 0) { return false; }
                headerEnd = leaves[parenClose].End;
                string header = text[keyword.Start..headerEnd];
                if (header.Contains('\n') || header.Contains('\r')) { return false; }
                if (word != "catch")
                {
                    string? formatted = RazorCSharpLayout.FormatHeader(header);
                    if (formatted is null) { Notice(keyword.Start, "control header kept unchanged: it cannot be formatted without changing its tokens"); }
                    else if (!string.Equals(formatted, header, StringComparison.Ordinal)) { plan.Add(new RazorEdit(keyword.Start, headerEnd, formatted, "csharp")); }
                }

                cursor = parenClose + 1;
            }

            int brace = NextNonTrivia(leaves, cursor);
            if (brace < 0 || leaves[brace].Kind != "LeftBrace") { return false; }
            // The opening brace starts its own line at the owning indentation (Allman).
            if (!ContainsOnlyWhitespace(headerEnd, leaves[brace].Start)) { return false; }
            plan.Add(new RazorEdit(headerEnd, leaves[brace].Start, newline + indent, "control"));

            int closeIndex = MatchingBrace(leaves, brace);
            if (closeIndex < 0) { return false; }
            RazorNode open = leaves[brace];
            RazorNode close = leaves[closeIndex];
            List<RazorNode> items = BodyItems(block, open.End, close.Start, out bool clean);
            if (!clean) { return false; }
            bodies.Add((open, close, items));
            previousClose = close;

            int after = NextNonTrivia(leaves, closeIndex + 1);
            if (after < 0 || leaves[after].Kind != "Keyword") { break; }
            string continuation = TokenText(leaves[after]);
            if (continuation is not ("else" or "catch" or "finally")) { break; }
            index = after;
        }

        return true;
    }

    private bool ContainsOnlyWhitespace(int start, int end)
    {
        return text[start..end].All(IsWhitespace);
    }

    /// <summary>The markup items inside one clause's braces. Any C# statement content between the braces makes the clause unsafe.</summary>
    private List<RazorNode> BodyItems(RazorNode block, int start, int end, out bool clean)
    {
        clean = true;
        var items = new List<RazorNode>();
        var stack = new Stack<RazorNode>();
        foreach (int child in block.Children.Reverse<int>()) { stack.Push(document.Nodes[child]); }
        while (stack.Count > 0)
        {
            RazorNode node = stack.Pop();
            if (node.End <= start || node.Start >= end) { continue; }
            if (node.Kind == "MarkupBlock" && node.Start >= start && node.End <= end)
            {
                items.AddRange(ChildNodes(node));
                continue;
            }

            if (node.IsToken)
            {
                if (node.Width > 0 && node.Kind is not ("Whitespace" or "NewLine" or "LeftBrace" or "RightBrace" or "Transition")) { clean = false; }
                continue;
            }

            foreach (int child in node.Children.Reverse<int>()) { stack.Push(document.Nodes[child]); }
        }

        return items;
    }

    private static int NextNonTrivia(List<RazorNode> leaves, int from)
    {
        for (int i = from; i < leaves.Count; i++)
        {
            if (leaves[i].Kind is "Whitespace" or "NewLine" || leaves[i].Width == 0) { continue; }
            return i;
        }

        return -1;
    }

    private static int MatchingParen(List<RazorNode> leaves, int open)
    {
        int depth = 0;
        for (int i = open; i < leaves.Count; i++)
        {
            if (leaves[i].Kind == "LeftParenthesis") { depth++; }
            else if (leaves[i].Kind == "RightParenthesis" && --depth == 0) { return i; }
        }

        return -1;
    }

    private static int MatchingBrace(List<RazorNode> leaves, int open)
    {
        int depth = 0;
        for (int i = open; i < leaves.Count; i++)
        {
            if (leaves[i].Kind == "LeftBrace") { depth++; }
            else if (leaves[i].Kind == "RightBrace" && --depth == 0) { return i; }
        }

        return -1;
    }

    /// <summary>The structural kind of a container item. Inline items (literal text, expressions, unknown constructs) make their container mixed.</summary>
    private ItemKind Classify(RazorNode node)
    {
        switch (node.Kind)
        {
            case "MarkupElement": return ItemKind.Element;
            case "MarkupCommentBlock":
            case "RazorComment": return ItemKind.Comment;
            case "CSharpStatement": return ItemKind.Code;
            case "CSharpCodeBlock":
            {
                if (DirectChild(node, "RazorUsingDirective") is not null) { return ItemKind.Directive; }
                RazorNode? directive = DirectChild(node, "RazorDirective");
                if (directive is not null)
                {
                    return DirectiveName(directive) is "code" or "functions" ? ItemKind.Code : ItemKind.Directive;
                }

                RazorNode? first = Leaves(node).FirstOrDefault(token => token.Kind is not ("Transition" or "Whitespace" or "NewLine") && token.Width > 0);
                return first is not null && first.Kind == "Keyword" && ControlKeywords.Contains(TokenText(first)) ? ItemKind.Control : ItemKind.Inline;
            }
            default:
                return ItemKind.Inline;
        }
    }

    private enum ItemKind { Element, Directive, Code, Control, Comment, Inline }

    private string DirectiveName(RazorNode directive)
    {
        RazorNode? name = Leaves(directive).FirstOrDefault(token => token.Kind is "Identifier" or "Keyword");
        return name is null ? string.Empty : TokenText(name);
    }

    private string ElementName(RazorNode startTag)
    {
        RazorNode? name = ChildOfKind(startTag, "Text");
        return name is null ? string.Empty : TokenText(name);
    }

    private int ColumnOf(int position)
    {
        int line = position == 0 ? -1 : text.LastIndexOf('\n', position - 1);
        return position - (line + 1);
    }

    private static string Indent(int depth) => new(' ', depth * IndentWidth);

    private static bool IsWhitespace(char ch) => ch is ' ' or '\t' or '\r' or '\n';

    private bool IsSpacesOnly(RazorNode token) => text[token.Start..token.End].All(ch => ch is ' ' or '\t');

    private string TokenText(RazorNode token) => text.Substring(token.Start, token.End - token.Start);

    private int CoreStart(RazorNode node)
    {
        int start = node.Start;
        while (start < node.End && IsWhitespace(text[start])) { start++; }
        return start;
    }

    private int CoreEnd(RazorNode node)
    {
        int start = CoreStart(node);
        int end = node.End;
        while (end > start && IsWhitespace(text[end - 1])) { end--; }
        return end;
    }

    private int CoreWidth(RazorNode node) => CoreEnd(node) - CoreStart(node);

    /// <summary>Replaces the whitespace between two items. A gap that is not pure whitespace is protected instead, never rewritten.</summary>
    private void ReplaceGap(int start, int end, string replacement)
    {
        if (end < start) { throw new RazorAdapterException($"The planned gap [{start},{end}) is inverted."); }
        if (!text[start..end].All(IsWhitespace))
        {
            Protect(start, end);
            return;
        }

        Replace(start, end, replacement, "gap");
    }

    private void Replace(int start, int end, string replacement, string owner)
    {
        if (start < 0 || end > text.Length || end < start) { throw new RazorAdapterException($"Planned {owner} edit [{start},{end}) is out of bounds."); }
        if (text.AsSpan(start, end - start).SequenceEqual(replacement.AsSpan())) { return; }
        edits.Add(new RazorEdit(start, end, replacement, owner));
    }

    private void Protect(int start, int end)
    {
        if (end > start) { protectedSpans.Add((start, end)); }
    }

    /// <summary>A targeted notice for a fragment left unchanged, positioned by its line and column in the original source.</summary>
    private void Notice(int position, string reason)
    {
        RazorSkip location = RazorSourceEligibility.Locate(document, position, reason);
        notices.Add($"line {location.Line}, column {location.Column}: {reason}");
    }

    /// <summary>Protects a mixed region except the tag ranges that the descendants may rewrite (tag-internal layout only).</summary>
    private void ProtectExcept(int start, int end, List<(int Start, int End)> exceptions)
    {
        int cursor = start;
        foreach ((int exceptStart, int exceptEnd) in exceptions.OrderBy(range => range.Start))
        {
            if (exceptStart < cursor || exceptEnd > end) { continue; }
            Protect(cursor, exceptStart);
            cursor = exceptEnd;
        }

        Protect(cursor, end);
    }

    private IReadOnlyList<RazorEdit> Ordered() => OrderEdits(edits, protectedSpans);

    /// <summary>
    /// Orders the planned edits and refuses any plan whose edits overlap each other or cross a protected span. Exposed for the layout tests,
    /// which inject illegal plans; the planner itself always passes its own edits through this check.
    /// </summary>
    internal static IReadOnlyList<RazorEdit> OrderEdits(IReadOnlyList<RazorEdit> edits, IReadOnlyList<(int Start, int End)> protectedSpans)
    {
        List<RazorEdit> ordered = edits.OrderBy(edit => edit.Start).ThenBy(edit => edit.End).ToList();
        for (int i = 0; i + 1 < ordered.Count; i++)
        {
            if (ordered[i].End > ordered[i + 1].Start)
            {
                throw new RazorAdapterException($"Planned {ordered[i].Owner} and {ordered[i + 1].Owner} edits overlap; no output is published.");
            }
        }

        foreach (RazorEdit edit in ordered)
        {
            foreach ((int start, int end) in protectedSpans)
            {
                if (edit.Start < end && start < edit.End)
                {
                    throw new RazorAdapterException($"Planned {edit.Owner} edit [{edit.Start},{edit.End}) crosses a protected span [{start},{end}); no output is published.");
                }
            }
        }

        return ordered;
    }

    private static string Apply(string source, IReadOnlyList<RazorEdit> ordered)
    {
        var builder = new System.Text.StringBuilder(source.Length + 64);
        int cursor = 0;
        foreach (RazorEdit edit in ordered)
        {
            builder.Append(source, cursor, edit.Start - cursor);
            builder.Append(edit.Replacement);
            cursor = edit.End;
        }

        builder.Append(source, cursor, source.Length - cursor);
        return builder.ToString();
    }

    private List<RazorNode> ChildNodes(RazorNode node) => node.Children.Select(index => document.Nodes[index]).ToList();

    private RazorNode? ChildOfKind(RazorNode node, string kind) => node.Children.Select(index => document.Nodes[index]).FirstOrDefault(child => child.Kind == kind);

    private RazorNode? DirectChild(RazorNode node, string kind)
    {
        foreach (int index in node.Children)
        {
            RazorNode child = document.Nodes[index];
            if (child.Kind == kind) { return child; }
        }

        return null;
    }

    /// <summary>Leaf tokens of a subtree in source order.</summary>
    private List<RazorNode> Leaves(RazorNode root)
    {
        var result = new List<RazorNode>();
        var stack = new Stack<RazorNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            RazorNode current = stack.Pop();
            if (current.IsToken)
            {
                result.Add(current);
                continue;
            }

            for (int i = current.Children.Count - 1; i >= 0; i--) { stack.Push(document.Nodes[current.Children[i]]); }
        }

        return result;
    }
}
