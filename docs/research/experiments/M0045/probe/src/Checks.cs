namespace M0045.Probe;

internal static class Checks
{
    public static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\r", "\r").Replace("\n", "\n").Replace("\"", "\\\"");

    public static int IndexOnce(string input, string literal)
    {
        int first = input.IndexOf(literal, StringComparison.Ordinal);
        if (first < 0) throw new InvalidOperationException("literal not in fixture: " + literal);
        if (input.IndexOf(literal, first + 1, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException("literal not unique in fixture: " + literal);
        return first;
    }

    public static string Dump(ParsedDoc d)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"fileKind={d.FileKind} languageVersion={d.LanguageVersion} useRoslynTokenizer={d.UseRoslynTokenizer}");
        sb.AppendLine("directives=" + string.Join(",", d.Directives.OrderBy(x => x, StringComparer.Ordinal)));
        sb.AppendLine($"inputLength={d.Input.Length} rootTextEqualsInput={d.RootText == d.Input}");
        foreach (var n in d.Nodes)
        {
            sb.AppendLine($"{n.Index,4} p={n.Parent,-4} dep={n.Depth,-2} {n.Kind,-34} [{n.Start},{n.End}) w={n.Width} tok={(n.IsToken ? 1 : 0)} miss={(n.IsMissing ? 1 : 0)} diag={(n.HasDiag ? 1 : 0)} \"{Esc(n.Text)}\"");
        }
        foreach (var x in d.Diagnostics) sb.AppendLine($"DIAG [{x.Start},{x.Start + x.Length}) {Esc(x.Message)}");
        return sb.ToString();
    }

    // Structural and fidelity checks independent of the compiler's own text (sliced from the input literal).
    public static List<string> Fidelity(ParsedDoc d)
    {
        var v = new List<string>();
        var root = d.Nodes[0];
        if (root.Start != 0 || root.Width != d.Input.Length) v.Add($"root span [{root.Start},{root.End}) != input length {d.Input.Length}");
        if (d.RootText != d.Input) v.Add("root text != input");

        var tokens = d.Nodes.Where(n => n.IsToken && !n.IsMissing && n.Width > 0).ToList();
        int pos = 0;
        foreach (var t in tokens)
        {
            if (t.Start != pos) v.Add($"token coverage gap/overlap at {pos}: next token {t.Kind} starts {t.Start}");
            if (t.End > d.Input.Length) v.Add($"token {t.Kind} beyond input");
            else if (d.Input.Substring(t.Start, t.Width) != t.Text) v.Add($"token {t.Kind} [{t.Start},{t.End}) text != input slice");
            pos = t.End;
        }
        if (pos != d.Input.Length) v.Add($"token coverage ends at {pos}, input length {d.Input.Length}");
        if (string.Concat(tokens.Select(t => t.Text)) != d.Input) v.Add("concatenated token text != input");

        // Hierarchy: children of every node are contiguous, ordered and cover the parent.
        foreach (var p in d.Nodes.Where(n => !n.IsToken))
        {
            var kids = d.Nodes.Where(k => k.Parent == p.Index).OrderBy(k => k.Index).ToList();
            if (kids.Count == 0) continue;
            int cursor = p.Start;
            foreach (var k in kids)
            {
                if (k.Start != cursor) { v.Add($"child {k.Kind}[{k.Start},{k.End}) of {p.Kind}[{p.Start},{p.End}) starts at {k.Start}, expected {cursor}"); break; }
                cursor = k.End;
            }
            if (cursor != p.End) v.Add($"children of {p.Kind}[{p.Start},{p.End}) end at {cursor}");
        }
        return v;
    }

    // Deepest-first ancestry (root..leaf) of the non-empty nodes covering an offset.
    public static List<PNode> Chain(ParsedDoc d, int offset)
    {
        var cover = d.Nodes.Where(n => n.Width > 0 && n.Start <= offset && offset < n.End).ToList();
        if (cover.Count == 0) return new List<PNode>();
        var leaf = cover.OrderByDescending(n => n.Depth).ThenBy(n => n.Index).First();
        var chain = new List<PNode>();
        for (var cur = leaf; cur != null; cur = cur.Parent < 0 ? null : d.Nodes[cur.Parent])
            chain.Insert(0, cur);
        return chain;
    }

    public static bool ChainHas(ParsedDoc d, int offset, Func<string, bool> kindPred) =>
        Chain(d, offset).Any(n => kindPred(n.Kind));

    public static string ChainText(ParsedDoc d, int offset) => string.Join(" > ", Chain(d, offset).Select(n => n.Kind));

    public static PNode? Find(ParsedDoc d, string kind, int start, int end) =>
        d.Nodes.FirstOrDefault(n => n.Kind == kind && n.Start == start && n.End == end);

    public static PNode? FindAt(ParsedDoc d, string kind, int start) =>
        d.Nodes.FirstOrDefault(n => n.Kind == kind && n.Start == start);

    public static PNode? TokenAt(ParsedDoc d, int start) =>
        d.Nodes.FirstOrDefault(n => n.IsToken && n.Width > 0 && n.Start == start);

    public static bool IsMarkup(string kind) => kind.StartsWith("Markup", StringComparison.Ordinal) || kind == "MarkupBlock";
    public static bool IsCSharp(string kind) => kind.StartsWith("CSharp", StringComparison.Ordinal) || kind == "RazorMetaCode";
}
