using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;

namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>
/// The isolated load context of one selected SDK. The SDK compiler requires that SDK's own Roslyn; those assemblies load only here, so the
/// Workbench's default-context Roslyn graph is never replaced. Only shared framework assemblies resolve through the default context, and any
/// other private dependency fails with its identity.
/// </summary>
internal sealed class RazorSdkLoadContext(string sdkBase) : AssemblyLoadContext("autoformat-razor-" + Guid.NewGuid().ToString("N"), isCollectible: true)
{
    private readonly string razorDirectory = Path.Combine(sdkBase, "Sdks", "Microsoft.NET.Sdk.Razor", "source-generators");
    private readonly string roslynDirectory = Path.Combine(sdkBase, "Roslyn", "bincore");

    protected override Assembly? Load(AssemblyName name)
    {
        string simple = name.Name ?? string.Empty;
        foreach (string directory in new[] { razorDirectory, roslynDirectory })
        {
            string candidate = Path.Combine(directory, simple + ".dll");
            if (File.Exists(candidate)) { return LoadFromAssemblyPath(candidate); }
        }

        // Shared framework assemblies (System.*) are the only ones the default context may satisfy.
        if (simple.StartsWith("System.", StringComparison.Ordinal) || simple is "System" or "mscorlib" or "netstandard")
        {
            return null;
        }

        throw new FileNotFoundException($"Private dependency '{name.FullName}' is not present in the selected SDK's Razor or Roslyn directories.", name.FullName);
    }
}

/// <summary>One node of the compact syntax projection: a flat index with source span, kind and ordered child indices.</summary>
internal sealed class RazorNode(int index, string kind, int start, int width, bool isToken, bool isMissing, bool hasDiagnostics, int parent)
{
    public int Index { get; } = index;
    public string Kind { get; } = kind;
    public int Start { get; } = start;
    public int Width { get; } = width;
    public bool IsToken { get; } = isToken;
    public bool IsMissing { get; } = isMissing;
    public bool HasDiagnostics { get; } = hasDiagnostics;
    public int Parent { get; } = parent;
    public List<int> Children { get; } = [];
    public int End => Start + Width;
}

/// <summary>A source-level parser diagnostic: a span in the original text, the compiler's severity name and message.</summary>
internal sealed record RazorDiagnostic(int Start, int Length, string Severity, string Message)
{
    /// <summary>True for an error diagnostic: the only diagnostic class that makes a source ineligible.</summary>
    public bool IsError => Severity == "Error";
}

/// <summary>
/// The immutable projection of one parsed component: the original text, the flat node list in source order (index 0 is the root), and
/// the parser diagnostics. Every valid projection covers its input exactly and has verified token spans.
/// </summary>
internal sealed record RazorDocument(string Text, IReadOnlyList<RazorNode> Nodes, IReadOnlyList<RazorDiagnostic> Diagnostics)
{
    public RazorNode Root => Nodes[0];
    public bool HasDiagnostics => Diagnostics.Count > 0;
}

/// <summary>An adapter or contract failure: the selected SDK could not provide a faithful syntax tree. Never a source-level ineligibility.</summary>
internal sealed class RazorAdapterException(string message) : Exception(message);

/// <summary>
/// The only reflection surface over the SDK compiler. Reflection members are cached by concrete runtime type and name on first use; the
/// engine and parser options are bound once per host and reused for every file. No compiler object leaves this type: callers receive the
/// projection records above, and Roslyn types of the SDK never cross into the Workbench's default context.
/// </summary>
internal sealed class RazorCompilerHost : IDisposable
{
    private const BindingFlags AnyInstanceOrStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private const string Namespace = "Microsoft.AspNetCore.Razor.Language.";

    private readonly RazorSdkLoadContext context;
    private readonly Assembly compiler;
    private readonly object parserOptions;
    private readonly Type sourceDocumentType;
    private readonly Type syntaxTreeType;
    private readonly MethodInfo parseMethod;
    private readonly MethodInfo createSourceMethod;
    private readonly ConcurrentDictionary<(Type Runtime, string Member), MemberInfo> members = new();

    private RazorCompilerHost(RazorSdkIdentity identity, RazorSdkLoadContext context, Assembly compiler, object parserOptions)
    {
        Identity = identity;
        this.context = context;
        this.compiler = compiler;
        this.parserOptions = parserOptions;
        sourceDocumentType = RequireType(compiler, "RazorSourceDocument");
        syntaxTreeType = RequireType(compiler, "RazorSyntaxTree");
        createSourceMethod = sourceDocumentType.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(string)])
            ?? throw new RazorAdapterException("RazorSourceDocument.Create(string, string) is not available in " + identity);
        parseMethod = syntaxTreeType.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)
            ?? throw new RazorAdapterException("RazorSyntaxTree.Parse is not available in " + identity);
    }

    /// <summary>The SDK this host was created from.</summary>
    public RazorSdkIdentity Identity { get; }

    /// <summary>The Roslyn compiler identity that the SDK's compiler loaded in this context (for example 5.12.0.0), set by the sentinel.</summary>
    public string? RoslynIdentity { get; private set; }

    /// <summary>The effective UseRoslynTokenizer value of the host's component parser options (test assertion fact, read-only).</summary>
    internal bool EffectiveRoslynTokenizer => Read(parserOptions, "UseRoslynTokenizer") is true;

    /// <summary>Creates one isolated host for a selected SDK and runs the initialization sentinel; a failure disposes the candidate.</summary>
    public static RazorCompilerHost Create(RazorSdkIdentity identity, string root)
    {
        var context = new RazorSdkLoadContext(identity.BasePath);
        RazorCompilerHost? host = null;
        try
        {
            Assembly compiler = context.LoadFromAssemblyPath(Path.Combine(identity.BasePath, RazorSdkDiscovery.CompilerRelativePath));
            object parserOptions = BindComponentOptions(compiler, root);
            host = new RazorCompilerHost(identity, context, compiler, parserOptions);
            host.Initialize();
            return host;
        }
        catch (Exception error) when (error is not RazorAdapterException)
        {
            host?.Dispose();
            if (host is null) { context.Unload(); }
            throw new RazorAdapterException($"Razor compiler initialization failed for the selected {identity}: {error.GetType().Name}: {error.Message.Split('\n')[0]}");
        }
        catch (RazorAdapterException)
        {
            host?.Dispose();
            if (host is null) { context.Unload(); }
            throw;
        }
    }

    /// <summary>Parses one component with the configured Component engine options and projects the complete syntax tree.</summary>
    public RazorDocument Parse(string text, string fileName)
    {
        object source = createSourceMethod.Invoke(null, [text, fileName])!;
        object tree = parseMethod.Invoke(null, [source, parserOptions, CancellationToken.None])!;
        IReadOnlyList<RazorDiagnostic> diagnostics = ReadDiagnostics(tree);
        var nodes = new List<RazorNode>();
        object root = Read(tree, "Root") ?? throw new RazorAdapterException("The syntax tree has no root.");
        Build(root, text, -1, nodes);
        var document = new RazorDocument(text, nodes, diagnostics);
        Validate(document);
        return document;
    }

    /// <summary>The kinds of a missing token that make the source ineligible (a required syntax token). Other missing markers are harmless.</summary>
    internal static readonly HashSet<string> RequiredTokenKinds = new(StringComparer.Ordinal)
    {
        "LeftBrace", "RightBrace", "LeftParenthesis", "RightParenthesis", "OpenAngle", "CloseAngle", "Text", "DoubleQuote", "Equals", "Keyword", "Identifier",
    };

    /// <summary>
    /// The independent contract of the adapter: root coverage, ordered and contained children, token spans whose text equals the original
    /// slice, and a concatenation of all positive-width tokens equal to the input. A violation is an adapter failure, not an ineligibility.
    /// </summary>
    internal static void Validate(RazorDocument document)
    {
        string text = document.Text;
        RazorNode root = document.Root;
        if (root.Start != 0 || root.Width != text.Length)
        {
            throw new RazorAdapterException($"The root span [{root.Start},{root.End}) does not cover the {text.Length}-unit input.");
        }

        int cursor = 0;
        foreach (RazorNode node in document.Nodes)
        {
            if (node.Start < 0 || node.Width < 0 || node.End > text.Length)
            {
                throw new RazorAdapterException($"Node {node.Kind} at index {node.Index} has an out-of-bounds span [{node.Start},{node.End}).");
            }

            int previousEnd = node.Start;
            foreach (int childIndex in node.Children)
            {
                RazorNode child = document.Nodes[childIndex];
                if (child.Start < previousEnd || child.End > node.End)
                {
                    throw new RazorAdapterException($"Child {child.Kind} [{child.Start},{child.End}) is not ordered and contained in {node.Kind} [{node.Start},{node.End}).");
                }

                previousEnd = child.End;
            }

            if (!node.IsToken || node.IsMissing || node.Width == 0) { continue; }
            // Positive-width tokens advance one contiguous cursor: each begins exactly where the previous one ended, so the coverage is proven
            // by position rather than by comparing a concatenation that could repeat identical text.
            if (node.Start != cursor)
            {
                throw new RazorAdapterException($"Token {node.Kind} begins at {node.Start} where {cursor} was expected; the token coverage is not contiguous.");
            }

            cursor = node.End;
        }

        if (cursor != text.Length)
        {
            throw new RazorAdapterException($"The positive-width tokens cover [0,{cursor}) of the {text.Length}-unit input.");
        }
    }

    /// <summary>
    /// The initialization sentinel: a representative component parses with no diagnostics, the known directive, element, control and C#
    /// transition kinds appear, the tree covers its input, and the SDK's own Roslyn is the assembly loaded in this context.
    /// </summary>
    private void Initialize()
    {
        // The multi-line raw literal inside @code is the modern-tokenizer probe: it must parse with no diagnostics under the effective options.
        const string sentinel = "@using System.Collections.Generic\n@code {\n    private string Raw = \"\"\"\n<Fake />\n\"\"\";\n}\n<div class=\"a\"><Child Value=\"x\" /></div>\n@if (Ready) {\n    <span>@Name</span>\n}\n";
        if (Read(parserOptions, "UseRoslynTokenizer") is not true)
        {
            throw new RazorAdapterException("The component parser options do not have the modern Roslyn tokenizer effective.");
        }

        if (Read(parserOptions, "ParseLeadingDirectives") is not false)
        {
            throw new RazorAdapterException("The component parser options must not parse leading directives.");
        }

        RazorDocument document = Parse(sentinel, "Sentinel.razor");
        if (document.HasDiagnostics) { throw new RazorAdapterException("The sentinel component produced parser diagnostics."); }
        var kinds = new HashSet<string>(document.Nodes.Select(node => node.Kind), StringComparer.Ordinal);
        foreach (string required in new[] { "RazorDocument", "MarkupElement", "MarkupStartTag", "CSharpCodeBlock", "CSharpTransition" })
        {
            if (!kinds.Contains(required)) { throw new RazorAdapterException($"The sentinel tree lacks the expected '{required}' node."); }
        }

        if (!kinds.Contains("RazorUsingDirective") && !kinds.Contains("RazorDirective"))
        {
            throw new RazorAdapterException("The sentinel tree lacks a recognized Razor directive node.");
        }

        Assembly? roslyn = context.Assemblies.FirstOrDefault(assembly => assembly.GetName().Name == "Microsoft.CodeAnalysis.CSharp");
        if (roslyn is null || !roslyn.Location.StartsWith(Path.Combine(Identity.BasePath, "Roslyn"), StringComparison.OrdinalIgnoreCase))
        {
            throw new RazorAdapterException("The compiler's Roslyn dependency was not loaded from the selected SDK in its isolated context.");
        }

        RoslynIdentity = roslyn.GetName().Version?.ToString();
    }

    private static object BindComponentOptions(Assembly compiler, string root)
    {
        Type engineType = RequireType(compiler, "RazorProjectEngine");
        Type fileSystemType = RequireType(compiler, "RazorProjectFileSystem");
        Type configurationType = RequireType(compiler, "RazorConfiguration");
        Type fileKindType = RequireType(compiler, "RazorFileKind");
        object configuration = configurationType.GetField("Default", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? throw new RazorAdapterException("RazorConfiguration.Default is not available.");
        object fileSystem = fileSystemType.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, [typeof(string)])!.Invoke(null, [root])!;
        object engine = engineType.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, [configurationType, fileSystemType])!.Invoke(null, [configuration, fileSystem])!;
        // The engine's own component parser options carry the directive set of the configured engine; the component kind is required.
        MethodInfo compute = engineType.GetMethod("ComputeParserOptions", AnyInstanceOrStatic)
            ?? throw new RazorAdapterException("RazorProjectEngine.ComputeParserOptions is not available.");
        object component = Enum.Parse(fileKindType, "Component");
        return WithModernTokenizer(compute.Invoke(engine, [component, null])!);
    }

    /// <summary>
    /// Enables the modern Roslyn C# tokenizer through the selected SDK's immutable WithFlags API. Only useRoslynTokenizer is supplied: every
    /// other optional flag stays empty, so the engine's directives, file kind, existing flags and C# parse options are preserved. Bound once per
    /// host by reflection on the SDK's own signature; the effective value is verified before the host is used.
    /// </summary>
    private static object WithModernTokenizer(object options)
    {
        MethodInfo withFlags = options.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .SingleOrDefault(method => method.Name == "WithFlags")
            ?? throw new RazorAdapterException("RazorParserOptions.WithFlags is not available in the selected SDK.");
        ParameterInfo[] parameters = withFlags.GetParameters();
        var arguments = new object?[parameters.Length];
        bool requested = false;
        for (int i = 0; i < parameters.Length; i++)
        {
            Type type = parameters[i].ParameterType;
            if (!type.IsGenericType || type.GetGenericTypeDefinition().Name != "Optional`1")
            {
                throw new RazorAdapterException($"RazorParserOptions.WithFlags parameter '{parameters[i].Name}' is not an optional flag in the selected SDK.");
            }

            if (parameters[i].Name == "useRoslynTokenizer")
            {
                arguments[i] = OptionalBool(type, true);
                requested = true;
            }
            else
            {
                arguments[i] = Activator.CreateInstance(type);
            }
        }

        if (!requested) { throw new RazorAdapterException("The selected SDK's WithFlags has no useRoslynTokenizer parameter."); }
        object result = withFlags.Invoke(options, arguments) ?? throw new RazorAdapterException("WithFlags returned no options.");
        if (result.GetType().GetProperty("UseRoslynTokenizer", BindingFlags.Public | BindingFlags.Instance)?.GetValue(result) is not true)
        {
            throw new RazorAdapterException("The selected SDK did not enable the modern Roslyn tokenizer on the component parser options.");
        }

        return result;
    }

    /// <summary>Creates the SDK's Optional&lt;bool&gt; holding the value, through its constructor or its implicit conversion.</summary>
    private static object OptionalBool(Type optionalType, bool value)
    {
        ConstructorInfo? constructor = optionalType.GetConstructor([typeof(bool)]);
        if (constructor is not null) { return constructor.Invoke([value]); }
        MethodInfo? conversion = optionalType.GetMethod("op_Implicit", BindingFlags.Public | BindingFlags.Static, [typeof(bool)]);
        return conversion?.Invoke(null, [value])
            ?? throw new RazorAdapterException($"The selected SDK's {optionalType.Name} cannot hold a boolean value.");
    }

    private IReadOnlyList<RazorDiagnostic> ReadDiagnostics(object tree)
    {
        var list = new List<RazorDiagnostic>();
        foreach (object diagnostic in (IEnumerable)Need(Read(tree, "Diagnostics"), "Diagnostics"))
        {
            object span = Need(Read(diagnostic, "Span"), "Span");
            int start = (int)Need(Read(span, "AbsoluteIndex"), "AbsoluteIndex");
            int length = (int)Need(Read(span, "Length"), "Length");
            // The severity is the compiler's own enumeration; an unreadable severity is an adapter failure, never a guessed classification.
            string severity = Read(diagnostic, "Severity")?.ToString() ?? throw new RazorAdapterException("A parser diagnostic has no readable severity.");
            MethodInfo? getMessage = diagnostic.GetType().GetMethod("GetMessage", Type.EmptyTypes);
            string message = getMessage?.Invoke(diagnostic, null)?.ToString() ?? diagnostic.ToString() ?? string.Empty;
            list.Add(new RazorDiagnostic(start, length, severity, message));
        }

        return list;
    }

    /// <summary>Iterative structural projection in source order: children are read through cached accessors, one traversal, no subtree text.</summary>
    private void Build(object rootObject, string text, int parent, List<RazorNode> nodes)
    {
        var stack = new Stack<(object Node, bool IsToken, int Parent)>();
        stack.Push((rootObject, false, parent));
        while (stack.Count > 0)
        {
            (object node, bool isToken, int parentIndex) = stack.Pop();
            string kind = Need(Read(node, "Kind"), "Kind").ToString() ?? string.Empty;
            int start = (int)Need(Read(node, "Position"), "Position");
            int width = (int)Need(Read(node, "Width"), "Width");
            bool missing = (bool)Need(Read(node, "IsMissing"), "IsMissing");
            bool diagnostics = (bool)Need(Read(node, "ContainsDiagnostics"), "ContainsDiagnostics");
            int index = nodes.Count;
            var projected = new RazorNode(index, kind, start, width, isToken, missing, diagnostics, parentIndex);
            nodes.Add(projected);
            if (parentIndex >= 0) { nodes[parentIndex].Children.Add(index); }
            if (isToken)
            {
                // Only positive-width, nonmissing tokens carry source text; their compiler text must equal the source slice exactly.
                if (!missing && width > 0)
                {
                    string tokenText = node.ToString() ?? string.Empty;
                    if (start + width > text.Length || !string.Equals(tokenText, text.Substring(start, width), StringComparison.Ordinal))
                    {
                        throw new RazorAdapterException($"Token {kind} at [{start},{start + width}) does not match its source slice.");
                    }
                }

                continue;
            }

            // Children are pushed in reverse so they are popped, and therefore indexed, in source order.
            var children = (IEnumerable)Need(Invoke(node, "ChildNodesAndTokens"), "ChildNodesAndTokens");
            var items = children.Cast<object>().ToArray();
            for (int i = items.Length - 1; i >= 0; i--)
            {
                object item = items[i];
                bool childIsToken = (bool)Need(Read(item, "IsToken"), "IsToken");
                object child = Need(Invoke(item, childIsToken ? "AsToken" : "AsNode"), childIsToken ? "AsToken" : "AsNode");
                stack.Push((child, childIsToken, index));
            }
        }
    }

    private static Type RequireType(Assembly assembly, string simple) => assembly.GetType(Namespace + simple, throwOnError: false)
        ?? throw new RazorAdapterException($"The compiler type '{simple}' is not available in {assembly.GetName().Name}.");

    private static object Need(object? value, string what) => value ?? throw new RazorAdapterException("The compiler member is missing: " + what);

    /// <summary>A cached property read; the member is resolved once per concrete runtime type and name.</summary>
    private object? Read(object target, string name)
    {
        var key = (target.GetType(), name);
        if (!members.TryGetValue(key, out MemberInfo? member))
        {
            member = FindMember(target.GetType(), name);
            members[key] = member;
        }

        return member switch
        {
            PropertyInfo property => property.GetValue(target),
            FieldInfo field => field.GetValue(target),
            _ => throw new RazorAdapterException($"The compiler member '{name}' on {target.GetType().Name} is not a readable property."),
        };
    }

    /// <summary>A cached parameterless method call; the member is resolved once per concrete runtime type and name.</summary>
    private object? Invoke(object target, string name)
    {
        var key = (target.GetType(), name);
        if (!members.TryGetValue(key, out MemberInfo? member))
        {
            member = target.GetType().GetMethod(name, Type.EmptyTypes) ?? FindMember(target.GetType(), name);
            members[key] = member;
        }

        return member switch
        {
            MethodInfo method => method.Invoke(target, null),
            _ => throw new RazorAdapterException($"The compiler member '{name}' on {target.GetType().Name} is not callable."),
        };
    }

    private static MemberInfo FindMember(Type type, string name)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            MemberInfo? found = current.GetProperty(name, AnyInstanceOrStatic | BindingFlags.DeclaredOnly) as MemberInfo
                ?? current.GetField(name, AnyInstanceOrStatic | BindingFlags.DeclaredOnly);
            if (found is not null) { return found; }
        }

        throw new RazorAdapterException($"The compiler member '{name}' is not available on {type.FullName}.");
    }

    public void Dispose()
    {
        // The context is collectible: dropping every reference lets the unload proceed. Unloading is not awaited synchronously.
        context.Unload();
    }
}
