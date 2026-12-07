namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>
/// Source eligibility for layout: a file with a parser diagnostic, a missing syntax token, or clearly unmatched element structure is skipped
/// whole, with its first position. The parser does not diagnose an omitted end tag, so pairing is checked on the projection. Component names
/// (leading uppercase) match case-sensitively; ordinary HTML names match case-insensitively; lowercase void elements need no end tag.
/// </summary>
internal static class RazorSourceEligibility
{
    private static readonly HashSet<string> VoidElements = new(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr",
    };

    /// <summary>Null when the source is eligible for layout; otherwise the deterministic reason and position of the first problem.</summary>
    internal static RazorSkip? Classify(RazorDocument document)
    {
        // Only error diagnostics make a source malformed; warnings are reported by the compiler but do not disqualify a safe file.
        foreach (RazorDiagnostic diagnostic in document.Diagnostics)
        {
            if (diagnostic.IsError) { return Locate(document, diagnostic.Start, $"malformed Razor source: {diagnostic.Message}"); }
        }

        // Only a missing required syntax token is malformed; harmless missing markers (empty literals, implicit terminators) are not.
        foreach (RazorNode node in document.Nodes)
        {
            if (node.IsMissing && RazorCompilerHost.RequiredTokenKinds.Contains(node.Kind))
            {
                return Locate(document, node.Start, $"malformed Razor source: missing {node.Kind} token");
            }
        }

        foreach (RazorNode node in document.Nodes)
        {
            if (node.Kind != "MarkupElement") { continue; }
            RazorSkip? pairing = Pairing(document, node);
            if (pairing is not null) { return pairing; }
        }

        return null;
    }

    private static RazorSkip? Pairing(RazorDocument document, RazorNode element)
    {
        RazorNode? startTag = Child(document, element, "MarkupStartTag");
        if (startTag is null) { return Locate(document, element.Start, "malformed Razor source: element without a start tag"); }
        RazorNode? endTag = Child(document, element, "MarkupEndTag");
        bool selfClosing = Child(document, startTag, "ForwardSlash") is not null;
        string name = NameOf(document, startTag);
        if (selfClosing)
        {
            return endTag is null ? null : Locate(document, endTag.Start, $"malformed Razor source: self-closing element <{name}> has an end tag");
        }

        if (endTag is null)
        {
            if (VoidElements.Contains(name)) { return null; }
            return Locate(document, startTag.Start, $"malformed Razor source: element <{name}> has no matching end tag");
        }

        string endName = NameOf(document, endTag);
        bool matches = IsComponentName(name) ? name == endName : string.Equals(name, endName, StringComparison.OrdinalIgnoreCase);
        if (!matches || VoidElements.Contains(name) && !IsComponentName(name))
        {
            return Locate(document, endTag.Start, $"malformed Razor source: end tag </{endName}> does not match <{name}>");
        }

        return null;
    }

    private static bool IsComponentName(string name) => name.Length > 0 && char.IsUpper(name[0]);

    private static string NameOf(RazorDocument document, RazorNode tag)
    {
        RazorNode? name = Child(document, tag, "Text");
        return name is null ? string.Empty : document.Text.Substring(name.Start, name.Width);
    }

    private static RazorNode? Child(RazorDocument document, RazorNode node, string kind)
    {
        foreach (int index in node.Children)
        {
            if (document.Nodes[index].Kind == kind) { return document.Nodes[index]; }
        }

        return null;
    }

    /// <summary>The skip at a source position, with its 1-based line and column.</summary>
    internal static RazorSkip Locate(RazorDocument document, int position, string reason)
    {
        string text = document.Text;
        int clamped = Math.Clamp(position, 0, text.Length);
        int line = 1;
        for (int i = 0; i < clamped; i++)
        {
            if (text[i] == '\n') { line++; }
        }

        int lineStart = clamped == 0 ? 0 : text.LastIndexOf('\n', clamped - 1) + 1;
        return new RazorSkip(reason, line, clamped - lineStart + 1);
    }
}
