#if WORKBENCH
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace M0045.Probe;

// Workbench dependency graph (Microsoft.CodeAnalysis* 5.0.0 in the default context). The SDK compiler runs in
// its own isolated context (see Host.cs); these checks establish that both graphs operate in one process.
internal static class Coexistence
{
    private static IEnumerable<Assembly> CodeAnalysisAssemblies() =>
        AppDomain.CurrentDomain.GetAssemblies().Where(a => (a.GetName().Name ?? "").StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal));

    private static void Identities(string when, Report r)
    {
        foreach (var a in CodeAnalysisAssemblies().OrderBy(a => a.GetName().Name).ThenBy(a => a.GetName().Version))
        {
            var alc = AssemblyLoadContext.GetLoadContext(a);
            string ctx = alc == AssemblyLoadContext.Default ? "default" : (alc?.Name ?? "unnamed");
            r.Info($"{when} context={ctx} assembly={a.GetName().Name} version={a.GetName().Version} file={Path.GetFileName(a.Location)}");
        }
    }

    private static int RoslynParse()
    {
        var tree = CSharpSyntaxTree.ParseText("class C { void M() { var x = 1; } }");
        return tree.GetRoot().DescendantTokens().Count();
    }

    private static string AdhocWorkspaceRoot()
    {
        var ws = new AdhocWorkspace();
        var proj = ws.AddProject("M0045Probe", LanguageNames.CSharp);
        var doc = proj.AddDocument("C.cs", SourceText.From("class C { }"));
        var root = doc.GetSyntaxRootAsync().GetAwaiter().GetResult();
        return root?.Kind().ToString() ?? "null";
    }

    public static void RoslynBefore(Report r)
    {
        int tokens = RoslynParse();
        string root = AdhocWorkspaceRoot();
        Identities("before-razor", r);
        r.Expect("AC03.roslyn-before-razor", tokens > 0 && root == "CompilationUnit", $"csharpTokens={tokens} adhocWorkspaceRoot={root}");
    }

    public static void RoslynAfter(Report r)
    {
        int tokens = RoslynParse();
        string root = AdhocWorkspaceRoot();
        Identities("after-razor", r);
        r.Expect("AC03.roslyn-after-razor", tokens > 0 && root == "CompilationUnit", $"csharpTokens={tokens} adhocWorkspaceRoot={root}");

        string defaultVer = CodeAnalysisAssemblies().Where(a => a.GetName().Name == "Microsoft.CodeAnalysis" && AssemblyLoadContext.GetLoadContext(a) == AssemblyLoadContext.Default)
            .Select(a => a.GetName().Version!.ToString()).FirstOrDefault() ?? "none";
        string isolatedVer = CodeAnalysisAssemblies().Where(a => a.GetName().Name == "Microsoft.CodeAnalysis" && AssemblyLoadContext.GetLoadContext(a) != AssemblyLoadContext.Default)
            .Select(a => a.GetName().Version!.ToString()).FirstOrDefault() ?? "none";
        r.Expect("AC03.two-roslyn-graphs-coexist", defaultVer == "5.0.0.0" && isolatedVer == "5.12.0.0",
            $"defaultContext={defaultVer} isolatedSdkContext={isolatedVer}");
    }


    // Negative control: the SDK compiler loaded straight into the default context beside the Workbench Roslyn.
    public static void NaiveSameContext(string sdk, Report r)
    {
        RoslynParse();
        string razor = Path.Combine(sdk, "Sdks", "Microsoft.NET.Sdk.Razor", "source-generators", "Microsoft.CodeAnalysis.Razor.Compiler.dll");
        try
        {
            var asm = Assembly.LoadFrom(razor);
            int types = asm.GetTypes().Length;
            r.Info($"naive same-context load succeeded: version={asm.GetName().Version} types={types}");
        }
        catch (Exception e)
        {
            r.Info("naive same-context load failed: " + e.GetType().FullName + ": " + e.Message.Split('\n')[0]);
            if (e is ReflectionTypeLoadException rtle)
            {
                foreach (var le in rtle.LoaderExceptions.Where(x => x is not null).Select(x => x!).DistinctBy(x => x.GetType().FullName + x.Message).Take(3))
                    r.Info("  loader exception: " + le.GetType().FullName + ": " + le.Message.Split('\n')[0]);
            }
        }
        Identities("naive", r);
    }
}
#endif
