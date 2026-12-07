namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>
/// The post-edit proof for one planned file, independent of the planner: every protected span keeps its exact bytes after the edits, the
/// proposed text re-parses through the same adapter with no new diagnostic, and the ordered non-trivia token stream (kind and text) of the
/// proposed document equals the original's. Whitespace-only parser nodes may appear or disappear; they are not part of that stream.
/// </summary>
internal static class RazorLayoutVerifier
{
    internal static void Verify(RazorDocument original, string proposed, IReadOnlyList<RazorEdit> edits, IReadOnlyList<(int Start, int End)> protectedSpans, Func<string, RazorDocument> reparse)
    {
        foreach ((int start, int end) in protectedSpans)
        {
            int mappedStart = Map(start, edits);
            int mappedEnd = Map(end, edits);
            if (mappedEnd - mappedStart != end - start || !proposed.AsSpan(mappedStart, mappedEnd - mappedStart).SequenceEqual(original.Text.AsSpan(start, end - start)))
            {
                throw new RazorAdapterException($"A protected span [{start},{end}) changed during layout; no output is published.");
            }
        }

        RazorDocument after = reparse(proposed);
        if (after.HasDiagnostics && !original.HasDiagnostics)
        {
            throw new RazorAdapterException($"The proposed layout introduced a parser diagnostic: {after.Diagnostics[0].Message}; no output is published.");
        }

        var before = Tokens(original);
        var afterTokens = Tokens(after);
        if (!before.AsSpan().SequenceEqual(afterTokens.AsSpan()))
        {
            int index = 0;
            while (index < before.Length && index < afterTokens.Length && before[index] == afterTokens[index]) { index++; }
            string was = index < before.Length ? $"{before[index].Kind} '{before[index].Text}'" : "end of stream";
            string now = index < afterTokens.Length ? $"{afterTokens[index].Kind} '{afterTokens[index].Text}'" : "end of stream";
            throw new RazorAdapterException($"The proposed layout changed the ordered non-trivia token stream at token {index} ({was} became {now}); no output is published.");
        }
    }

    /// <summary>Maps an original offset through the ordered, disjoint edits.</summary>
    private static int Map(int offset, IReadOnlyList<RazorEdit> edits)
    {
        int delta = 0;
        foreach (RazorEdit edit in edits)
        {
            if (edit.End <= offset) { delta += edit.Replacement.Length - (edit.End - edit.Start); }
            else { break; }
        }

        return offset + delta;
    }

    /// <summary>The non-trivia leaf tokens: kind and exact text, in order. Whitespace and line breaks and zero-width or missing tokens are excluded.</summary>
    private static (string Kind, string Text)[] Tokens(RazorDocument document)
    {
        var result = new List<(string, string)>();
        foreach (RazorNode node in document.Nodes)
        {
            if (!node.IsToken || node.IsMissing || node.Width == 0) { continue; }
            if (node.Kind is "Whitespace" or "NewLine") { continue; }
            result.Add((node.Kind, document.Text.Substring(node.Start, node.Width)));
        }

        return result.ToArray();
    }
}
