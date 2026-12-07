using System.Text;
using static M0045.Probe.Checks;

namespace M0045.Probe;

// Independent fixture assertions. Every anchor is a literal from the input (IndexOnce enforces uniqueness);
// expected kinds and spans are written from the Razor syntax reading of the fixture, never copied from output.
internal static class Fixtures
{
    private static string Read(string dir, string name) => File.ReadAllText(Path.Combine(dir, name), Encoding.UTF8);

    private static bool IsMarkupContent(string k) => k.StartsWith("Markup", StringComparison.Ordinal) && k != "MarkupBlock";

    private static void Save(string outDir, string name, ParsedDoc d) =>
        File.WriteAllText(Path.Combine(outDir, name + ".tree.txt"), Dump(d), Encoding.UTF8);

    public static void RunAll(SdkRazorHost host, string inputs, string outDir, Report r)
    {
        RunF1(host, Read(inputs, "f1-mixed-structure.razor"), outDir, r);
        RunF2(host, Read(inputs, "f2-protected-lf.razor"), "LF", "f2-protected-lf", outDir, r);
        RunF2(host, Read(inputs, "f2-protected-crlf.razor"), "CRLF", "f2-protected-crlf", outDir, r);
        RunF3(host, inputs, outDir, r);
        RunDeterminism(host, Read(inputs, "f1-mixed-structure.razor"), r);
        RunLegacyControl(host, Read(inputs, "f1-mixed-structure.razor"), r);
    }

    private static void RunF1(SdkRazorHost h, string input, string outDir, Report r)
    {
        var d = h.Parse(input, "Component", "f1.razor");
        Save(outDir, "f1-mixed-structure", d);
        const string P = "F1";

        var fid = Fidelity(d);
        r.Expect(P + ".fidelity-coverage-hierarchy", fid.Count == 0,
            fid.Count == 0 ? $"root span == input ({input.Length}); token coverage exact; children contiguous" : string.Join(" | ", fid));
        r.Expect(P + ".no-diagnostics", d.Diagnostics.Count == 0, $"diagnostics={d.Diagnostics.Count}");

        // @using is a using directive node, not implicit markup.
        const string us = "@using System.Collections.Generic";
        int ui = IndexOnce(input, us);
        r.Expect(P + ".using-directive-node", Find(d, "RazorUsingDirective", ui, ui + us.Length) is not null
            && !ChainHas(d, ui, k => IsMarkupContent(k) || k == "CSharpImplicitExpression"),
            "chain=" + ChainText(d, ui));

        // @typeparam is a component directive recognized by the configured engine.
        const string tp = "@typeparam TItem";
        int ti = IndexOnce(input, tp);
        var tpNode = FindAt(d, "RazorDirective", ti);
        r.Expect(P + ".typeparam-directive-node", tpNode is not null && tpNode.Text.StartsWith(tp, StringComparison.Ordinal)
            && !ChainHas(d, ti, k => IsMarkupContent(k) || k == "CSharpImplicitExpression"),
            "node=" + (tpNode is null ? "none" : $"RazorDirective[{tpNode.Start},{tpNode.End})") + " chain=" + ChainText(d, ti));

        // @if is a C# control-flow block; its content is C# until the markup element.
        const string ifLit = "if (CanDisplay<TItem>())";
        int ifi = IndexOnce(input, ifLit);
        var ifBlock = FindAt(d, "CSharpCodeBlock", IndexOnce(input, "@if"));
        var ifStmt = FindAt(d, "CSharpStatementLiteral", ifi);
        int closeBrace = IndexOnce(input, "\n}") + 1;
        r.Expect(P + ".if-block-is-csharp", ifBlock is not null && ifStmt is not null && ifStmt.Text.StartsWith(ifLit, StringComparison.Ordinal)
            && ifBlock.End >= closeBrace + 1,
            $"block={(ifBlock is null ? "none" : $"[{ifBlock.Start},{ifBlock.End})")} stmt={(ifStmt is null ? "none" : "CSharpStatementLiteral")}");

        // The generic angle brackets in CanDisplay<TItem>() are C# tokens, never markup.
        int lt = IndexOnce(input, "CanDisplay<TItem>") + "CanDisplay".Length;
        int gt = lt + "<TItem".Length;
        var ltTok = TokenAt(d, lt); var gtTok = TokenAt(d, gt);
        r.Expect(P + ".generic-brackets-are-csharp",
            ltTok?.Kind == "LessThan" && gtTok?.Kind == "GreaterThan"
            && !ChainHas(d, lt, k => IsMarkupContent(k)) && !ChainHas(d, gt, k => IsMarkupContent(k)),
            $"lt={ltTok?.Kind} gt={gtTok?.Kind} chain={ChainText(d, lt)}");

        // DocumentEditor start tag and element span are exact.
        const string sTag = "<DocumentEditor @key=\"item.Id\" Item=\"item\" OnChanged=\"@(() => Handle(item))\" @attributes=\"attributes\">";
        const string eTag = "</DocumentEditor>";
        int si = IndexOnce(input, sTag);
        int ei = IndexOnce(input, eTag) + eTag.Length;
        var startTag = Find(d, "MarkupStartTag", si, si + sTag.Length);
        var element = Find(d, "MarkupElement", si, ei);
        r.Expect(P + ".component-element-span", startTag is not null && element is not null,
            $"startTag={(startTag is null ? "missing" : "exact")} element={(element is null ? "missing" : "exact")}");

        // Attributes are separate, ordered children of the start tag.
        string[] expectedAttrs = { " @key=\"item.Id\"", " Item=\"item\"", " OnChanged=\"@(() => Handle(item))\"", " @attributes=\"attributes\"" };
        var attrs = d.Nodes.Where(n => n.Kind == "MarkupAttributeBlock" && n.Start >= si && n.End <= si + sTag.Length)
            .OrderBy(n => n.Start).ToList();
        bool attrsOk = attrs.Count == expectedAttrs.Length && attrs.Select(a => a.Text).SequenceEqual(expectedAttrs);
        r.Expect(P + ".attributes-ordered", attrsOk,
            "attributes=[" + string.Join(" | ", attrs.Select(a => a.Text)) + "]");

        // The event lambda sits inside its own attribute and is C# expression content.
        const string lam = "() => Handle(item)";
        int li = IndexOnce(input, lam);
        var lamNode = FindAt(d, "CSharpExpressionLiteral", li);
        var onChanged = attrs.Count >= 3 ? attrs[2] : null;
        r.Expect(P + ".event-lambda-in-attribute", lamNode is not null && lamNode.Text == lam && onChanged is not null
            && onChanged.Start <= li && li + lam.Length <= onChanged.End,
            $"lambdaNode={(lamNode is null ? "none" : "CSharpExpressionLiteral")} withinOnChanged={(onChanged is not null && onChanged.Start <= li && li + lam.Length <= onChanged.End)}");

        // ChildContent is a nested markup element inside the DocumentEditor element.
        const string cc = "<ChildContent><span>Hello @item.Name!</span></ChildContent>";
        int ci = IndexOnce(input, cc);
        var ccNode = Find(d, "MarkupElement", ci, ci + cc.Length);
        bool nested = ccNode is not null && element is not null && ccNode.Depth > element.Depth && IsAncestor(d, element, ccNode);
        r.Expect(P + ".childcontent-nested", nested, $"childContent={(ccNode is null ? "missing" : "exact")} nested={nested}");

        // Text and implicit expressions remain distinguishable.
        const string ie = "@item.Name";
        int ii = IndexOnce(input, ie);
        var implicitNode = FindAt(d, "CSharpImplicitExpression", ii);
        int hi = IndexOnce(input, "Hello ");
        var helloNode = FindAt(d, "MarkupTextLiteral", hi);
        r.Expect(P + ".text-and-implicit-expression", implicitNode is not null && implicitNode.Width == ie.Length
            && helloNode is not null && helloNode.Text == "Hello ",
            $"implicit={(implicitNode is null ? "none" : "CSharpImplicitExpression " + implicitNode.Text)} hello={(helloNode is null ? "none" : "MarkupTextLiteral")}");
    }

    private static bool IsAncestor(ParsedDoc d, PNode anc, PNode node)
    {
        for (int p = node.Parent; p >= 0; p = d.Nodes[p].Parent) if (p == anc.Index) return true;
        return false;
    }

    private static void RunF2(SdkRazorHost h, string input, string variant, string name, string outDir, Report r)
    {
        var d = h.Parse(input, "Component", name + ".razor");
        Save(outDir, name, d);
        string P = "F2[" + variant + "]";
        string nl = variant == "CRLF" ? "\r\n" : "\n";

        var fid = Fidelity(d);
        r.Expect(P + ".fidelity-coverage-hierarchy", fid.Count == 0,
            fid.Count == 0 ? $"root span == input ({input.Length} UTF-16 units); token coverage exact" : string.Join(" | ", fid));
        r.Expect(P + ".round-trip-root-text", d.RootText == input, $"rootText==input:{d.RootText == input} length={input.Length}");
        r.Expect(P + ".no-diagnostics", d.Diagnostics.Count == 0, $"diagnostics={d.Diagnostics.Count} " + string.Join(" | ", d.Diagnostics.Select(x => $"[{x.Start},{x.Start + x.Length}) {x.Message}")));

        // @preservewhitespace is a recognized component directive (not implicit markup).
        const string pw = "@preservewhitespace true";
        int pwi = IndexOnce(input, pw);
        bool pwDirective = d.Nodes.Any(n => n.Kind.Contains("Directive") && n.Start == pwi && n.Text.StartsWith(pw, StringComparison.Ordinal));
        r.Expect(P + ".preservewhitespace-directive", pwDirective && !ChainHas(d, pwi, k => k == "CSharpImplicitExpression"),
            "chain=" + ChainText(d, pwi));

        // Element text with escaped transition: exact span and no C# expression at the escaped @@.
        const string pEl = "<p>Hello <strong>@Name</strong>!  @@literal 😀</p>";
        int pi = IndexOnce(input, pEl);
        var pNode = Find(d, "MarkupElement", pi, pi + pEl.Length);
        r.Expect(P + ".paragraph-element-exact", pNode is not null, pNode is null ? "missing" : "exact span, text preserved");
        int esc = IndexOnce(input, "@@literal");
        string[] csharpKinds = { "CSharpImplicitExpression", "CSharpExplicitExpression", "CSharpStatementLiteral", "CSharpCodeBlock", "CSharpExpressionLiteral" };
        r.Expect(P + ".escaped-transition-is-text", !ChainHas(d, esc, k => csharpKinds.Contains(k)) && !ChainHas(d, esc + 1, k => csharpKinds.Contains(k)),
            "chain=" + ChainText(d, esc));

        // Surrogate pair counted as two UTF-16 code units in one token.
        const string emoji = "😀";
        int emi = IndexOnce(input, emoji);
        var emTok = TokenAt(d, emi);
        r.Expect(P + ".surrogate-pair-offsets", emTok is not null && emTok.Text == emoji && emTok.Width == 2,
            $"token={emTok?.Kind} width={emTok?.Width} start={emi}");

        // pre content: exact element span, no element children, newline preserved in literal text.
        string pre = "<pre>first" + nl + "  second</pre>";
        int pri = IndexOnce(input, pre);
        var preNode = Find(d, "MarkupElement", pri, pri + pre.Length);
        int innerTags = d.Nodes.Count(n => n.Kind == "MarkupStartTag" && n.Start > pri && n.End <= pri + pre.Length);
        r.Expect(P + ".pre-content-literal", preNode is not null && innerTags == 0 && TokenAt(d, IndexOnce(input, "first")) is not null,
            $"element={(preNode is null ? "missing" : "exact")} innerStartTags={innerTags}");

        // HTML comment and Razor comment: comment context, not rendered child elements.
        const string htmlCm = "<!-- <AlsoNotMarkup /> -->";
        int hci = IndexOnce(input, htmlCm);
        var cmNode = FindAt(d, "MarkupCommentBlock", hci);
        int aln = IndexOnce(input, "<AlsoNotMarkup");
        r.Expect(P + ".html-comment-is-comment", cmNode is not null && cmNode.Text == htmlCm
            && !ChainHas(d, aln, k => k is "MarkupElement" or "MarkupStartTag" or "MarkupTagHelperElement" or "MarkupTagHelperStartTag"),
            "chain=" + ChainText(d, aln));
        const string razorCm = "@* <NotMarkup /> *@";
        int rci = IndexOnce(input, razorCm);
        int nmi = IndexOnce(input, "<NotMarkup");
        var rcNode = FindAt(d, "RazorComment", rci);
        r.Expect(P + ".razor-comment-is-comment", rcNode is not null && !ChainHas(d, nmi, k => k is "MarkupElement" or "MarkupStartTag" or "MarkupTagHelperElement"),
            "chain=" + ChainText(d, nmi));

        // @code block: C# throughout; the brace inside the raw string does not end the block.
        int ci = IndexOnce(input, "@code {");
        var codeBlock = FindAt(d, "CSharpCodeBlock", ci);
        int rawBrace = IndexOnce(input, "} \"\"\"");
        int finalBrace = input.LastIndexOf('}') + 1;
        r.Expect(P + ".code-block-csharp-raw-string", codeBlock is not null && codeBlock.End >= finalBrace && codeBlock.End > rawBrace + 1,
            $"block=[{codeBlock?.Start},{codeBlock?.End}) rawBraceEnd={rawBrace + 1} finalBraceEnd={finalBrace}");
        int fakeTag = IndexOnce(input, "<FakeTag");
        int fakeAgain = IndexOnce(input, "<FakeAgain");
        r.Expect(P + ".fake-markup-in-code-is-csharp",
            !ChainHas(d, fakeTag, k => IsMarkupContent(k)) && !ChainHas(d, fakeAgain, k => IsMarkupContent(k)),
            "fakeTagChain=" + ChainText(d, fakeTag));
    }

    private static void RunF3(SdkRazorHost h, string inputs, string outDir, Report r)
    {
        string a = File.ReadAllText(Path.Combine(inputs, "f3a-malformed-incomplete-expression.razor"), Encoding.UTF8);
        string b = File.ReadAllText(Path.Combine(inputs, "f3b-valid-control.razor"), Encoding.UTF8);
        string c = File.ReadAllText(Path.Combine(inputs, "f3c-unclosed-component.razor"), Encoding.UTF8);
        var da = h.Parse(a, "Component", "f3a.razor"); Save(outDir, "f3a-malformed-incomplete-expression", da);
        var db = h.Parse(b, "Component", "f3b.razor"); Save(outDir, "f3b-valid-control", db);
        var dc = h.Parse(c, "Component", "f3c.razor"); Save(outDir, "f3c-unclosed-component", dc);

        int missA = da.Nodes.Count(n => n.IsMissing);
        int missB = db.Nodes.Count(n => n.IsMissing);
        r.Expect("F3b.valid-control-clean", db.Diagnostics.Count == 0 && missB == 0 && Fidelity(db).Count == 0,
            $"diagnostics={db.Diagnostics.Count} missing={missB} fidelity={Fidelity(db).Count}");
        r.Expect("F3a.incomplete-expression-distinct", (da.Diagnostics.Count > 0 || missA > 0),
            $"diagnostics={da.Diagnostics.Count} missing={missA} :: " + string.Join(" | ", da.Diagnostics.Select(x => $"[{x.Start},{x.Start + x.Length}) {x.Message}")));
        int at = a.IndexOf("@(", StringComparison.Ordinal);
        r.Expect("F3a.diagnostic-located-in-expression", da.Diagnostics.All(x => x.Start >= at && x.Start <= a.Length),
            $"expressionStart={at}; diagnostic starts=[{string.Join(",", da.Diagnostics.Select(x => x.Start))}]");
        var fa = Fidelity(da);
        r.Expect("F3a.coverage-preserved-or-gap-reported", fa.Count == 0 || da.Diagnostics.Count > 0,
            fa.Count == 0 ? "token coverage exact" : "gap reported with diagnostics: " + string.Join(" | ", fa));
        r.Expect("F3c.unclosed-component-coverage", Fidelity(dc).Count == 0 || dc.Diagnostics.Count > 0,
            $"diagnostics={dc.Diagnostics.Count} fidelityViolations={Fidelity(dc).Count}");
        r.Expect("F3c.unclosed-start-tag-kept", FindAt(dc, "MarkupStartTag", 0) is not null && dc.Nodes.All(n => n.Kind != "MarkupEndTag"),
            "startTagAt0=" + (FindAt(dc, "MarkupStartTag", 0) is null ? "missing" : "present") + "; endTags=" + dc.Nodes.Count(n => n.Kind == "MarkupEndTag"));
    }

    private static void RunDeterminism(SdkRazorHost h, string input, Report r)
    {
        var x = h.Parse(input, "Component", "det-a.razor");
        var y = h.Parse(input, "Component", "det-b.razor");
        string dx = Dump(x), dy = Dump(y);
        r.Expect("F4.deterministic-repeat-parse", dx == dy, $"projectionsEqual={dx == dy} nodes={x.Nodes.Count}/{y.Nodes.Count} diagnosticsEqual={x.Diagnostics.Count == y.Diagnostics.Count}");
    }

    private static void RunLegacyControl(SdkRazorHost h, string input, Report r)
    {
        var legacy = h.Parse(input, "Legacy", "legacy.razor");
        int ti = IndexOnce(input, "@typeparam TItem");
        var comp = h.Parse(input, "Component", "control.razor");
        r.Info("CONTROL legacy-file-kind @typeparam chain=" + ChainText(legacy, ti) + " diagnostics=" + legacy.Diagnostics.Count
               + " | component-file-kind chain=" + ChainText(comp, ti) + " diagnostics=" + comp.Diagnostics.Count);
    }
}
