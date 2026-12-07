namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>
/// The post-edit proof for one planned file, independent of the planner's edit list. Four facts must hold: every protected span keeps its exact
/// bytes after the edits (a span boundary maps through the edits so an insertion at a start shifts it and an insertion at an end does not
/// extend it); the proposed text re-parses through the same adapter with no error diagnostic and no required missing token that the original
/// did not have; the ordered structural signature of the proposed tree equals the original's (element, control, directive and opaque
/// boundaries, tag names and paired or self-closing form, attribute names, order and value bytes, owning parent and child relations, and every
/// non-whitespace token); and the signature treats whitespace as layout only outside attribute values, expressions and other exact regions.
/// </summary>
internal static class RazorLayoutVerifier
{
    /// <summary>
    /// Node kinds whose subtree is exact: every token inside, whitespace included, must match byte for byte. These are attribute values (literal
    /// and dynamic) and comments. Tag syntax around an attribute and embedded C# expressions are layout, compared without their whitespace.
    /// </summary>
    private static readonly HashSet<string> ExactKinds = new(StringComparer.Ordinal)
    {
        "MarkupLiteralAttributeValue", "MarkupDynamicAttributeValue", "MarkupCommentBlock", "RazorComment",
    };

    /// <summary>Node kinds that open and close a structural boundary in the signature.</summary>
    private static readonly HashSet<string> StructuralKinds = new(StringComparer.Ordinal)
    {
        "MarkupElement", "MarkupStartTag", "MarkupEndTag", "MarkupAttributeBlock", "MarkupMinimizedAttributeBlock", "RazorDirective", "RazorUsingDirective",
        "CSharpStatement", "CSharpCodeBlock", "CSharpExplicitExpression", "CSharpImplicitExpression", "MarkupCommentBlock", "RazorComment", "GenericBlock",
    };

    internal static void Verify(RazorDocument original, string proposed, IReadOnlyList<RazorEdit> edits, IReadOnlyList<(int Start, int End)> protectedSpans, Func<string, RazorDocument> reparse)
    {
        foreach ((int start, int end) in protectedSpans)
        {
            int mappedStart = MapStart(start, edits);
            int mappedEnd = MapEnd(end, edits);
            if (mappedEnd - mappedStart != end - start || !proposed.AsSpan(mappedStart, mappedEnd - mappedStart).SequenceEqual(original.Text.AsSpan(start, end - start)))
            {
                throw new RazorAdapterException($"A protected span [{start},{end}) changed during layout; no output is published.");
            }
        }

        RazorDocument after = reparse(proposed);
        foreach (RazorDiagnostic diagnostic in after.Diagnostics)
        {
            if (diagnostic.IsError && !original.Diagnostics.Any(known => known.IsError && known.Message == diagnostic.Message))
            {
                throw new RazorAdapterException($"The proposed layout introduced a parser error: {diagnostic.Message}; no output is published.");
            }
        }

        if (RequiredMissing(after) > RequiredMissing(original))
        {
            throw new RazorAdapterException("The proposed layout introduced a missing required syntax token; no output is published.");
        }

        var before = Signature(original);
        var afterSignature = Signature(after);
        if (!before.AsSpan().SequenceEqual(afterSignature.AsSpan()))
        {
            int index = 0;
            while (index < before.Length && index < afterSignature.Length && before[index] == afterSignature[index]) { index++; }
            string was = index < before.Length ? before[index] : "end of structure";
            string now = index < afterSignature.Length ? afterSignature[index] : "end of structure";
            throw new RazorAdapterException($"The proposed layout changed the structural signature at entry {index} ({was} became {now}); no output is published.");
        }
    }

    /// <summary>Maps a protected start: an insertion at the same offset is before the bytes, so it shifts the start.</summary>
    internal static int MapStart(int offset, IReadOnlyList<RazorEdit> edits)
    {
        int delta = 0;
        foreach (RazorEdit edit in edits)
        {
            if (edit.End <= offset) { delta += edit.Replacement.Length - (edit.End - edit.Start); }
            else { break; }
        }

        return offset + delta;
    }

    /// <summary>
    /// Maps a protected end: an insertion at the end is after the bytes and does not extend the span; a replacement that ends exactly at the
    /// end lies inside the bytes' prefix and counts.
    /// </summary>
    internal static int MapEnd(int offset, IReadOnlyList<RazorEdit> edits)
    {
        int delta = 0;
        foreach (RazorEdit edit in edits)
        {
            bool before = edit.End < offset || edit.End == offset && edit.Start < edit.End;
            if (before) { delta += edit.Replacement.Length - (edit.End - edit.Start); }
            else { break; }
        }

        return offset + delta;
    }

    private static int RequiredMissing(RazorDocument document) => document.Nodes.Count(node => node.IsMissing && RazorCompilerHost.RequiredTokenKinds.Contains(node.Kind));

    /// <summary>
    /// The ordered structural signature of one parsed document: an open and close entry for every structural boundary, and every token that is
    /// not layout (whitespace and newlines outside exact regions are layout). Exact regions contribute every token byte-for-byte.
    /// </summary>
    internal static string[] Signature(RazorDocument document)
    {
        var entries = new List<string>();
        var stack = new Stack<(RazorNode Node, bool Exit, bool Exact)>();
        stack.Push((document.Root, false, false));
        while (stack.Count > 0)
        {
            (RazorNode node, bool exit, bool exact) = stack.Pop();
            if (exit)
            {
                entries.Add("close " + node.Kind);
                continue;
            }

            if (node.IsToken)
            {
                if (node.IsMissing || node.Width == 0) { continue; }
                string tokenText = document.Text.Substring(node.Start, node.Width);
                if (exact || node.Kind is not ("Whitespace" or "NewLine"))
                {
                    entries.Add(node.Kind + " " + tokenText);
                }

                continue;
            }

            bool childExact = exact || ExactKinds.Contains(node.Kind);
            if (StructuralKinds.Contains(node.Kind))
            {
                entries.Add("open " + node.Kind);
                stack.Push((node, true, exact));
            }

            for (int i = node.Children.Count - 1; i >= 0; i--)
            {
                stack.Push((document.Nodes[node.Children[i]], false, childExact));
            }
        }

        return entries.ToArray();
    }
}
