using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Loads the pinned public Roslyn code-style analyzers shipped with the hygiene tool.</summary>
internal static class RoslynCodeStyleAnalyzers
{
    private const string AssemblyName = "Microsoft.CodeAnalysis.CSharp.CodeStyle.dll";
    private const string CSharpFixAssembly = "Microsoft.CodeAnalysis.CSharp.CodeStyle.Fixes.dll";
    private static readonly ImmutableHashSet<string> SupportedFixDiagnostics =
        [
            "IDE0005",
            "RemoveUnnecessaryImportsFixable",
            "IDE0007",
            "IDE0008",
            "IDE0021",
            "IDE0022",
            "IDE0023",
            "IDE0024",
            "IDE0025",
            "IDE0026",
            "IDE0027",
            "IDE0300",
            "IDE0301",
            "IDE0302",
            "IDE0303",
            "IDE0304",
            "IDE0305",
            "IDE0066",
            "IDE0045",
            "IDE0046",
            "IDE0017",
            "IDE0290",
            "IDE0044",
            "IDE0018"
        ];
    private static readonly (string Assembly, string Type)[] SupportedFixerTypes =
    [
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.RemoveUnnecessaryImports.CSharpRemoveUnnecessaryImportsCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.TypeStyle.UseImplicitTypeCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.TypeStyle.UseExplicitTypeCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseExpressionBody.UseExpressionBodyCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseCollectionExpression.CSharpUseCollectionExpressionForArrayCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseCollectionExpression.CSharpUseCollectionExpressionForEmptyCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseCollectionExpression.CSharpUseCollectionExpressionForBuilderCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseCollectionExpression.CSharpUseCollectionExpressionForCreateCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseCollectionExpression.CSharpUseCollectionExpressionForFluentCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseCollectionExpression.CSharpUseCollectionExpressionForNewCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseCollectionExpression.CSharpUseCollectionExpressionForStackAllocCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UsePrimaryConstructor.CSharpUsePrimaryConstructorCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.ConvertSwitchStatementToExpression.ConvertSwitchStatementToExpressionCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseConditionalExpression.CSharpUseConditionalExpressionForAssignmentCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseConditionalExpression.CSharpUseConditionalExpressionForReturnCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.UseObjectInitializer.CSharpUseObjectInitializerCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.MakeFieldReadonly.CSharpMakeFieldReadonlyCodeFixProvider"),
        (CSharpFixAssembly, "Microsoft.CodeAnalysis.CSharp.InlineDeclaration.CSharpInlineDeclarationCodeFixProvider")
    ];
    private static readonly Lazy<ImmutableArray<DiagnosticAnalyzer>> AllAnalyzers = new(
        LoadAnalyzers,
        LazyThreadSafetyMode.ExecutionAndPublication
    );
    private static readonly Lazy<ImmutableDictionary<string, CodeFixProvider>> CodeFixProviders = new(
        LoadCodeFixProviders,
        LazyThreadSafetyMode.ExecutionAndPublication
    );

    internal static ImmutableArray<DiagnosticAnalyzer> ForDiagnostics(params string[] diagnosticIds)
    {
        HashSet<string> requested = diagnosticIds.ToHashSet(StringComparer.Ordinal);
        ImmutableArray<DiagnosticAnalyzer> analyzers = AllAnalyzers.Value
            .Where(
                analyzer => analyzer.SupportedDiagnostics.Any(descriptor => requested.Contains(descriptor.Id))
            )
            .ToImmutableArray();

        if (analyzers.IsEmpty)
        {
            throw new ProductException(
                $"The pinned Roslyn code-style analyzer package does not expose diagnostics {string.Join(
                    ", ",
                    requested
                )}."
            );
        }

        return analyzers;
    }

    internal static ImmutableArray<Diagnostic> Analyze(
        Compilation compilation,
        AnalyzerOptions analyzerOptions,
        params string[] diagnosticIds
    ) =>
        compilation.WithAnalyzers(ForDiagnostics(diagnosticIds), analyzerOptions)
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();

    private static ImmutableArray<DiagnosticAnalyzer> LoadAnalyzers()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "RoslynAnalyzers", AssemblyName);

        if (!File.Exists(path))
        {
            throw new ProductException(
                $"The Roslyn code-style analyzer assembly is missing at '{path}'. Reinstall the hygiene tool package."
            );
        }

        AnalyzerFileReference reference = new(
            path,
            new RuntimeAnalyzerAssemblyLoader(Path.GetDirectoryName(path)!)
        );
        List<string> loadFailures = [];

        reference.AnalyzerLoadFailed += (_, args) => loadFailures.Add(args.Message);

        ImmutableArray<DiagnosticAnalyzer> analyzers = reference.GetAnalyzers(LanguageNames.CSharp).ToImmutableArray();

        if (analyzers.IsEmpty)
        {
            string detail = loadFailures.Count == 0 ? "No load failure was reported." : string.Join(" ", loadFailures);

            throw new ProductException(
                $"The Roslyn code-style analyzer assembly at '{path}' exposed no C# analyzers. {detail}"
            );
        }

        return analyzers;
    }

    internal static async Task<RoslynCodeFixPreview?> PreviewCodeFixAsync(
        Document document,
        Diagnostic diagnostic,
        CancellationToken cancellationToken
    )
    {
        List<CodeAction> actions = new();
        CodeFixContext context = new(
            document,
            diagnostic,
            (action, _) => actions.Add(action),
            cancellationToken
        );

        if (!CodeFixProviders.Value.TryGetValue(diagnostic.Id, out CodeFixProvider? provider))
        {
            throw new ProductException(
                $"The pinned Roslyn code-style package does not expose a code fix for diagnostic '{diagnostic.Id}'."
            );
        }

        await provider.RegisterCodeFixesAsync(context).ConfigureAwait(false);

        foreach (CodeAction action in actions.OrderBy(action => action.Title, StringComparer.Ordinal))
        {
            ImmutableArray<CodeActionOperation> operations = await action.GetOperationsAsync(cancellationToken).ConfigureAwait(
                false
            );
            ApplyChangesOperation? change = operations.OfType<ApplyChangesOperation>().FirstOrDefault();

            if (change?.ChangedSolution.GetDocument(document.Id) is Document changed)
            {
                string text = changed.GetTextAsync().GetAwaiter().GetResult().ToString();

                return new RoslynCodeFixPreview(action.Title, changed, text);
            }
        }

        return null;
    }

    private static ImmutableDictionary<string, CodeFixProvider> LoadCodeFixProviders()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "RoslynAnalyzers");
        RuntimeAnalyzerAssemblyLoader loader = new(folder);
        Dictionary<string, CodeFixProvider> providers = new(StringComparer.Ordinal);
        Dictionary<string, Assembly> assemblies = new(StringComparer.Ordinal);

        foreach ((string assemblyName, string typeName) in SupportedFixerTypes)
        {
            string path = Path.Combine(folder, assemblyName);

            if (!File.Exists(path))
            {
                throw new ProductException(
                    $"The Roslyn code-style fixer assembly is missing at '{path}'. Reinstall the hygiene tool package."
                );
            }
            if (!assemblies.TryGetValue(assemblyName, out Assembly? assembly))
            {
                assembly = loader.LoadFromPath(path);
                assemblies.Add(assemblyName, assembly);
            }

            Type type = assembly.GetType(typeName, throwOnError: true)!;

            if (type.IsAbstract || type.ContainsGenericParameters || !typeof(CodeFixProvider).IsAssignableFrom(type))
            {
                throw new ProductException($"The pinned Roslyn fixer '{typeName}' is not a concrete code fix provider.");
            }

            CodeFixProvider? provider;

            try
            {
                provider = Activator.CreateInstance(type) as CodeFixProvider;
            }
            catch (Exception exception) when (exception is ArgumentException or TargetInvocationException or MissingMethodException)
            {
                throw new ProductException(
                    $"The pinned Roslyn fixer '{typeName}' could not be initialized: {exception.Message}"
                );
            }
            if (provider is null)
            {
                throw new ProductException(
                    $"The pinned Roslyn fixer '{typeName}' could not be initialized."
                );
            }
            foreach (string diagnosticId in provider.FixableDiagnosticIds.Where(SupportedFixDiagnostics.Contains))
            {
                providers.TryAdd(diagnosticId, provider);
            }
        }
        return providers.ToImmutableDictionary(StringComparer.Ordinal);
    }

    private sealed class RuntimeAnalyzerAssemblyLoader : IAnalyzerAssemblyLoader
    {
        private readonly AssemblyLoadContext context = AssemblyLoadContext.Default;
        private readonly string directory;

        internal RuntimeAnalyzerAssemblyLoader(string directory)
        {
            this.directory = directory;
            context.Resolving += Resolve;
        }

        public void AddDependencyLocation(string fullPath)
        {
        }

        public Assembly LoadFromPath(string fullPath) => context.LoadFromAssemblyPath(Path.GetFullPath(fullPath));

        private Assembly? Resolve(AssemblyLoadContext _, AssemblyName assemblyName)
        {
            string candidate = Path.Combine(directory, assemblyName.Name + ".dll");

            return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
        }
    }
}

internal sealed record RoslynCodeFixPreview(
    string Title,
    Document ChangedDocument,
    string Text
);
