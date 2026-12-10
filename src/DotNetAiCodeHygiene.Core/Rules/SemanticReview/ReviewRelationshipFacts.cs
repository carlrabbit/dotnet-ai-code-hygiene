using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Small selected-work Roslyn queries for rule-owned relationship evidence.</summary>
internal static class ReviewRelationshipFacts
{
    internal static ReviewAnchor[] Declarations(
        RuleContext context,
        ISymbol? symbol,
        string relation
    )
    {
        if (symbol is null)
        {
            return [];
        }

        var syntaxAnchors = symbol.DeclaringSyntaxReferences.Select(
            reference =>
            {
                SyntaxNode node = reference.GetSyntax();

                return Anchor(context, reference.SyntaxTree, node.Span, symbol, relation);
            }
        );

        var locationAnchors = symbol.Locations.Where(location => location.IsInSource && location.SourceTree is not null)
            .Select(
                location => Anchor(context, location.SourceTree!, location.SourceSpan, symbol, relation)
            );

        return syntaxAnchors.Concat(locationAnchors).Distinct().ToArray();
    }

    internal static ReviewAnchor Anchor(
        RuleContext context,
        SyntaxTree tree,
        Microsoft.CodeAnalysis.Text.TextSpan span,
        ISymbol? symbol,
        string relation
    )
    {
        string fullPath = tree.FilePath;
        string path = context.Session.Relative(fullPath);
        Document? document = context.DocumentOf(tree);

        string project = document is null
            ? Path.GetDirectoryName(path)?.Replace('\\', '/') ?? ""
            : context.ProjectIdentity(document);

        Microsoft.CodeAnalysis.Text.LinePosition position = tree.GetLineSpan(span).StartLinePosition;

        return new(
            project,
            path,
            position.Line + 1,
            position.Character + 1,
            symbol?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat) ?? "unresolved symbol",
            relation
        );
    }

    // Relationship families are enumerated once per command (first request) and then serve every candidate by symbol key.
    // The key is the owning source project (resolved from the declaring syntax tree, so it follows a ProjectReference to the
    // originating project and never merges independent projects that share an assembly name) plus the documentation-comment ID of
    // the original definition. A symbol with no source in a loaded project is metadata: its full assembly identity is used.
    internal static string KeyOf(RuleContext context, ISymbol symbol)
    {
        ISymbol definition = symbol.OriginalDefinition;
        string id = definition.GetDocumentationCommentId() ?? definition.ToDisplayString();

        return OwnerOf(context, definition) + "|" + id;
    }

    /// <summary>The identity of the loaded source project that declares the symbol (following project references), or null for metadata.</summary>
    internal static string? SourceProjectOf(RuleContext context, ISymbol symbol) =>
        OwnerOf(context, symbol.OriginalDefinition) is string owner
            && owner.StartsWith("project:", StringComparison.Ordinal)
            ? owner["project:".Length..]
            : null;

    private static string OwnerOf(RuleContext context, ISymbol definition)
    {
        Dictionary<SyntaxTree, string> owners = context.Session.GetFact(
            ("tree-owners"),
            () =>
            {
                Dictionary<SyntaxTree, string> map = new();

                foreach (Project project in context.Session.Projects)
                {
                    foreach (SyntaxTree tree in context.Session.GetCompilation(project).SyntaxTrees)
                    {
                        map[tree] = "project:" + context.ProjectIdentity(project);
                    }
                }

                return map;
            }
        );

        for (ISymbol? current = definition; current is not null; current = current.ContainingSymbol)
        {
            foreach (Location location in current.Locations)
            {
                if (location.IsInSource
                    && location.SourceTree is not null
                    && owners.TryGetValue(location.SourceTree, out string? owner))
                {
                    return owner;
                }
            }

            if (current is IAssemblySymbol)
            {
                break;
            }
        }

        return "assembly:" + (definition.ContainingAssembly?.Identity.GetDisplayName() ?? "");
    }

    private sealed class Index(RuleContext context, Dictionary<string, List<ReviewAnchor>> anchors)
    {
        internal IReadOnlyList<ReviewAnchor> Get(ISymbol symbol) =>
            anchors.TryGetValue(KeyOf(context, symbol), out List<ReviewAnchor>? list) ? list : [];
    }

    private static Index Build(
        RuleContext context,
        string family,
        Action<Compilation, SyntaxTree, SemanticModel, Action<ISymbol, ReviewAnchor>> visit
    ) =>
        context.Session.GetFact(
            ("relationship-index", family),
            () =>
            {
                context.CountRelationshipEnumeration(family);

                Dictionary<string, List<ReviewAnchor>> anchors = new(StringComparer.Ordinal);

                void Add(ISymbol key, ReviewAnchor anchor)
                {
                    string id = KeyOf(context, key);

                    if (!anchors.TryGetValue(id, out List<ReviewAnchor>? list))
                    {
                        anchors[id] = list = [];
                    }

                    if (!list.Contains(anchor))
                    {
                        list.Add(anchor);
                    }
                }

                foreach (Project project in context.Session.Projects)
                {
                    Compilation compilation = context.Session.GetCompilation(project);

                    foreach (SyntaxTree tree in compilation.SyntaxTrees)
                    {
                        visit(compilation, tree, compilation.GetSemanticModel(tree), Add);
                    }
                }

                return new Index(context, anchors);
            }
        );

    internal static ReviewAnchor[] InterfaceImplementations(RuleContext context, INamedTypeSymbol abstraction) =>
        Build(
            context,
            "implementations",
            (
                _,
                tree,
                model,
                add
            ) =>
            {
                foreach (BaseTypeDeclarationSyntax declaration in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration) is not INamedTypeSymbol type)
                    {
                        continue;
                    }

                    ReviewAnchor anchor = Anchor(
                        context,
                        tree,
                        declaration.Identifier.Span,
                        type,
                        "compiler-resolved-abstraction-implementation"
                    );

                    foreach (INamedTypeSymbol contract in type.AllInterfaces.Concat(BaseTypes(type)))
                    {
                        add(contract, anchor);
                    }
                }
            }
        ).Get(
            abstraction
        ).ToArray();

    internal static ReviewAnchor[] TypeConsumers(RuleContext context, INamedTypeSymbol abstraction) =>
        Build(
            context,
            "consumers",
            (
                _,
                tree,
                model,
                add
            ) =>
            {
                foreach (TypeSyntax typeSyntax in tree.GetRoot().DescendantNodes().OfType<TypeSyntax>())
                {
                    if (model.GetTypeInfo(typeSyntax).Type is not INamedTypeSymbol type)
                    {
                        continue;
                    }

                    SyntaxNode owner = typeSyntax.Ancestors().FirstOrDefault(
                        node => node is BaseMethodDeclarationSyntax
                            or BaseTypeDeclarationSyntax
                            or PropertyDeclarationSyntax
                            or FieldDeclarationSyntax
                    ) ?? typeSyntax;

                    ISymbol? ownerSymbol = owner switch
                    {
                        BaseMethodDeclarationSyntax method => model.GetDeclaredSymbol(method),
                        BaseTypeDeclarationSyntax declaration => model.GetDeclaredSymbol(declaration),
                        PropertyDeclarationSyntax property => model.GetDeclaredSymbol(property),
                        FieldDeclarationSyntax field => field.Declaration.Variables.Select(
                            variable => model.GetDeclaredSymbol(variable)
                        ).FirstOrDefault(
                            symbol => symbol is not null
                        ),
                        _ => null
                    };

                    add(type, Anchor(context, tree, owner.Span, ownerSymbol, "compiler-resolved-abstraction-consumer"));
                }
            }
        ).Get(
            abstraction
        ).ToArray();

    private static IEnumerable<INamedTypeSymbol> BaseTypes(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    internal static ReviewAnchor[] Callers(RuleContext context, IMethodSymbol target)
    {
        string targetKey = KeyOf(context, target);
        List<ReviewAnchor> anchors = new();

        foreach (Project project in context.Session.Projects)
        {
            Compilation compilation = context.Session.GetCompilation(project);

            foreach (SyntaxTree tree in compilation.SyntaxTrees)
            {
                SemanticModel model = compilation.GetSemanticModel(tree);

                foreach (InvocationExpressionSyntax invocation in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol called
                        || called.Name != target.Name
                        || KeyOf(context, called) != targetKey)
                    {
                        continue;
                    }

                    SyntaxNode owner = invocation.Ancestors().FirstOrDefault(
                        node => node is BaseMethodDeclarationSyntax
                            or LocalFunctionStatementSyntax
                            or AccessorDeclarationSyntax
                    ) ?? invocation;

                    ISymbol? ownerSymbol = owner switch
                    {
                        BaseMethodDeclarationSyntax method => model.GetDeclaredSymbol(method),
                        LocalFunctionStatementSyntax local => model.GetDeclaredSymbol(local),
                        AccessorDeclarationSyntax accessor => model.GetDeclaredSymbol(accessor),
                        _ => null
                    };

                    anchors.Add(
                        Anchor(context, tree, owner.Span, ownerSymbol, "compiler-resolved-caller-of-intermediary")
                    );
                }
            }
        }

        return anchors.Distinct().ToArray();
    }

    internal static ReviewAnchor[] RelatedSymbols(
        RuleContext context,
        IEnumerable<ISymbol?> symbols,
        string relation
    )
=>
    symbols.Where(symbol => symbol is not null).SelectMany(symbol => Declarations(context, symbol, relation)).Distinct().ToArray();
}
