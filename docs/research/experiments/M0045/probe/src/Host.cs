using System.Collections;
using System.Reflection;
using System.Runtime.Loader;

namespace M0045.Probe;

// Isolated load context for the SDK-shipped Razor compiler. The compiler requires the SDK's own
// Roslyn (Microsoft.CodeAnalysis 5.12.0.0); that assembly is loaded only into this context so the
// default context (the Workbench's Roslyn graph) is never touched.
internal sealed class SdkRazorLoadContext : AssemblyLoadContext
{
    private readonly string _razorDir;
    private readonly string _roslynDir;

    public SdkRazorLoadContext(string sdkRoot) : base("m0045-sdk-razor", isCollectible: false)
    {
        _razorDir = Path.Combine(sdkRoot, "Sdks", "Microsoft.NET.Sdk.Razor", "source-generators");
        _roslynDir = Path.Combine(sdkRoot, "Roslyn", "bincore");
    }

    public string RazorDir => _razorDir;

    protected override Assembly? Load(AssemblyName name)
    {
        var n = name.Name ?? string.Empty;
        foreach (var dir in new[] { _razorDir, _roslynDir })
        {
            var p = Path.Combine(dir, n + ".dll");
            if (File.Exists(p)) return LoadFromAssemblyPath(p);
        }
        // Shared framework assemblies: resolve through the default context.
        return Default.LoadFromAssemblyName(name);
    }
}

internal sealed record PNode(int Index, int Parent, int Depth, string Kind, int Start, int Width,
    bool IsToken, bool IsMissing, bool HasDiag, string Text)
{
    public int End => Start + Width;
}

internal sealed record PDiag(int Start, int Length, string Message);

internal sealed class ParsedDoc
{
    public required string Input { get; init; }
    public required string FileKind { get; init; }
    public string RootText { get; set; } = string.Empty;
    public string LanguageVersion { get; set; } = string.Empty;
    public bool UseRoslynTokenizer { get; set; }
    public List<string> Directives { get; } = new();
    public List<PNode> Nodes { get; } = new();
    public List<PDiag> Diagnostics { get; } = new();
}

// The only reflection surface over the SDK compiler. Everything returned to the rest of the probe is
// an ordinary value (strings, ints, bools) or the projection records above; no compiler or Roslyn
// object crosses this boundary.
internal sealed class SdkRazorHost
{
    private const BindingFlags Bf = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private readonly SdkRazorLoadContext _alc;
    private readonly Type _engineT, _fsT, _cfgT, _kindT, _srcT, _treeT;
    private readonly object _cfg;

    public SdkRazorHost(string sdkRoot)
    {
        _alc = new SdkRazorLoadContext(sdkRoot);
        Razor = _alc.LoadFromAssemblyPath(Path.Combine(_alc.RazorDir, "Microsoft.CodeAnalysis.Razor.Compiler.dll"));
        _engineT = T("Microsoft.AspNetCore.Razor.Language.RazorProjectEngine");
        _fsT = T("Microsoft.AspNetCore.Razor.Language.RazorProjectFileSystem");
        _cfgT = T("Microsoft.AspNetCore.Razor.Language.RazorConfiguration");
        _kindT = T("Microsoft.AspNetCore.Razor.Language.RazorFileKind");
        _srcT = T("Microsoft.AspNetCore.Razor.Language.RazorSourceDocument");
        _treeT = T("Microsoft.AspNetCore.Razor.Language.RazorSyntaxTree");
        // The public configured default; its extension set is empty, component directives come from the engine features.
        _cfg = _cfgT.GetField("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
    }

    public Assembly Razor { get; }

    public string CompilerPath => Razor.Location;

    public IEnumerable<Assembly> LoadedInContext => _alc.Assemblies;

    private Type T(string name) => Razor.GetType(name) ?? throw new InvalidOperationException("compiler type not found: " + name);

    private static object? Get(object o, string name) => o.GetType().GetProperty(name, Bf)?.GetValue(o);

    private static object Need(object? o, string what) => o ?? throw new InvalidOperationException("missing member: " + what);

    // Component parsing through the compiler's own configured engine (public Create), then the engine's
    // ComputeParserOptions for the requested file kind. In-memory only: no target project, no lowering.
    public ParsedDoc Parse(string input, string fileKind, string fileName = "Probe.razor")
    {
        var fs = _fsT.GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, new object[] { Directory.GetCurrentDirectory() })!;
        var engine = _engineT.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, new[] { _cfgT, _fsT })!
            .Invoke(null, new object[] { _cfg, fs })!;
        var kind = Enum.Parse(_kindT, fileKind);
        var opts = _engineT.GetMethod("ComputeParserOptions", Bf)!.Invoke(engine, new object?[] { kind, null })!;
        var src = _srcT.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, new[] { typeof(string), typeof(string) })!
            .Invoke(null, new object[] { input, fileName })!;
        var tree = _treeT.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, new object[] { src, opts, default(System.Threading.CancellationToken) })!;

        var doc = new ParsedDoc { Input = input, FileKind = fileKind };
        doc.LanguageVersion = Need(Get(opts, "LanguageVersion"), "LanguageVersion").ToString()!;
        doc.UseRoslynTokenizer = (bool)Need(Get(opts, "UseRoslynTokenizer"), "UseRoslynTokenizer");
        foreach (var d in (IEnumerable)Need(Get(opts, "Directives"), "Directives"))
            doc.Directives.Add((string)Need(Get(d, "Directive"), "Directive"));

        foreach (var d in (IEnumerable)Need(Get(tree, "Diagnostics"), "Diagnostics"))
        {
            var span = Need(Get(d, "Span"), "Span");
            var start = (int)Need(Get(span, "AbsoluteIndex"), "AbsoluteIndex");
            var length = (int)Need(Get(span, "Length"), "Length");
            var msg = d.GetType().GetMethod("GetMessage", Type.EmptyTypes)?.Invoke(d, null)?.ToString() ?? d.ToString() ?? string.Empty;
            doc.Diagnostics.Add(new PDiag(start, length, msg));
        }

        var root = Need(Get(tree, "Root"), "Root");
        doc.RootText = root.ToString() ?? string.Empty;
        Visit(root, false, -1, 0, doc.Nodes);
        return doc;
    }

    private static void Visit(object node, bool isTok, int parent, int depth, List<PNode> outList)
    {
        int idx = outList.Count;
        var kind = Need(Get(node, "Kind"), "Kind").ToString()!;
        var start = (int)Need(Get(node, "Position"), "Position");
        var width = (int)Need(Get(node, "Width"), "Width");
        var miss = (bool)Need(Get(node, "IsMissing"), "IsMissing");
        var hasDiag = (bool)Need(Get(node, "ContainsDiagnostics"), "ContainsDiagnostics");
        outList.Add(new PNode(idx, parent, depth, kind, start, width, isTok, miss, hasDiag, node.ToString() ?? string.Empty));
        if (isTok) return;
        var list = Need(node.GetType().GetMethod("ChildNodesAndTokens", Type.EmptyTypes)?.Invoke(node, null), "ChildNodesAndTokens");
        foreach (var item in (IEnumerable)list)
        {
            var childIsTok = (bool)Need(Get(item, "IsToken"), "IsToken");
            var child = Need(item.GetType().GetMethod(childIsTok ? "AsToken" : "AsNode", Type.EmptyTypes)?.Invoke(item, null), "AsNode/AsToken");
            Visit(child, childIsTok, idx, depth + 1, outList);
        }
    }
}
