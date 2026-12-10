using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Reviews changed abstraction decisions with selected-only implementation/consumer context.</summary>
internal sealed class AbstractionNecessityReviewRuleModule : ISemanticReviewRuleModule
{
    internal const string RuleId = "architecture.abstraction.necessity";

    private static readonly Rule RuleDescriptor = new(
        RuleId,
        4,
        "review-candidate",
        "review-candidate",
        "Review changed abstractions against current contracts and variability."
    );

    private static readonly ReviewQuestion[] RuleQuestions = [
        new("Q1", "Does it serve a current contract, boundary, side effect or meaningful variability?")
    ];

    public Rule Descriptor => RuleDescriptor;

    public IReadOnlyList<ReviewQuestion> Questions => RuleQuestions;

    public string EscalationCondition => "Escalate only when a material contract or design decision cannot be resolved from current authority.";

    private const int DeclarationChanged = 0, RelationshipChanged = 1, RelationshipDeleted = 2;

    /// <summary>
    /// One reason an abstraction is in scope. <see cref="Kind"/> says where the change happened: in the abstraction's own contract,
    /// in a participating implementation's base list (<see cref="AnchorDocument"/> and <see cref="AnchorSpan"/> locate that edit), or
    /// in a deleted implementation (nothing current to anchor, so the surviving abstraction is the anchor).
    /// </summary>
    private sealed record Entry(
        Document Document,
        SyntaxNode Node,
        ISymbol Symbol,
        string Reason,
        int Kind,
        Document? AnchorDocument = null,
        TextSpan AnchorSpan = default,
        string? AnchorSymbol = null
    );

    public RuleModuleResult Evaluate(RuleContext context)
    {
        // One group per project-qualified symbol: partial declarations and relationship-triggered entries share it.
        Dictionary<string, List<Entry>> groups = new(StringComparer.Ordinal);
        Dictionary<Document, SemanticModel> models = new();

        SemanticModel ModelOf(Document document) =>
            models.TryGetValue(document, out SemanticModel? model)
                ? model
                : models[document] = context.SemanticModel(document);

        foreach (Document document in context.ScanDocuments)
        {
            if (!RuleContext.IsEligibleSourceDocument(document))
            {
                continue;
            }

            SyntaxNode root = context.Root(document);

            foreach (SyntaxNode node in root.DescendantNodes().Where(IsCandidateShape))
            {
                if (TryAbstraction(context, document, node, ModelOf(document)) is not ISymbol symbol)
                {
                    continue;
                }

                // A contract change (header, base list, type parameters, public member signatures) puts the abstraction in scope; body edits do not.
                string? reason = context.Admit(document, node, "abstraction contract changed", Projections.Contract);

                if (reason is not null)
                {
                    Add(groups, context, new Entry(document, node, symbol, reason, DeclarationChanged));
                }
            }
        }

        if (context.IsDifferential)
        {
            ChangedRelationships(context, groups, ModelOf);
            DeletedRelationships(context, groups, ModelOf);
        }

        List<ReviewSubject> subjects = new();

        foreach ((string key, List<Entry> group) in groups)
        {
            // Prefer the abstraction's own change, then a changed participating implementation, then the surviving abstraction of a deletion.
            Entry primary = group.OrderBy(entry => entry.Kind).ThenBy(
                entry => context.RelativePath(entry.AnchorDocument ?? entry.Document),
                StringComparer.Ordinal
            ).ThenBy(
                entry => entry.AnchorDocument is null ? entry.Node.SpanStart : entry.AnchorSpan.Start
            ).First();

            Document anchorDocument = primary.AnchorDocument ?? primary.Document;
            TextSpan anchorSpan = primary.AnchorDocument is null ? primary.Node.Span : primary.AnchorSpan;
            SyntaxTree tree = context.Tree(anchorDocument);
            var position = tree.GetLineSpan(anchorSpan).StartLinePosition;
            string path = context.RelativePath(anchorDocument);
            string symbolName = primary.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

            string signal = primary.Symbol is INamedTypeSymbol { TypeKind: TypeKind.Interface }
                ? "Declared interface contract"
                :
                primary.Symbol.IsAbstract && primary.Symbol is INamedTypeSymbol { TypeParameters.Length: > 0 }
                    ? "Declared abstract generic type contract"
                    :
                primary.Symbol.IsAbstract
                    ? "Declared abstract contract"
                    : primary.Symbol is IMethodSymbol { TypeParameters.Length: > 0 }
                        ? "Generic factory abstraction method"
                        :
                    "Factory-shaped method with abstract/delegate return contract";

            ReviewItem item = new(
                path,
                position.Line + 1,
                position.Character + 1,
                symbolName,
                "Candidate signal: " + signal + ". Related implementation and consumer resolution is performed for selected work.",
                primary.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
            );

            const string legitimate = "A one-implementation interface may legitimately isolate a persistence, transport, or public contract.";
            ISymbol capturedSymbol = primary.Symbol;

            subjects.Add(
                new ReviewSubject(
                    key,
                    item,
                    string.Join(
                        "; ",
                        group.OrderBy(entry => entry.Kind).Select(entry => entry.Reason).Distinct(
                            StringComparer.Ordinal
                        )
                    ),
                    ObservedSignal: signal,
                    LegitimateCase: legitimate,
                    PrimaryAnchor: new(
                        context.ProjectIdentity(anchorDocument),
                        path,
                        position.Line + 1,
                        position.Character + 1,
                        primary.AnchorSymbol ?? symbolName,
                        primary.Kind switch
                        {
                            DeclarationChanged => "changed-abstraction-contract",
                            RelationshipChanged => "changed-implementation-relationship",
                            _ => "surviving-abstraction-of-removed-relationship"
                        }
                    ),
                    Enrich: (_, selected) => Enrich(selected, capturedSymbol, signal)
                )
            );
        }

        return RuleModuleResult.Subjects(subjects);

        ReviewSubject Enrich(
            ReviewSubject subject,
            ISymbol abstraction,
            string signal
        )
        {
            List<ReviewAnchor> related = new();

            related.AddRange(
                ReviewRelationshipFacts.Declarations(context, abstraction, "compiler-resolved-abstraction-declaration")
            );

            if (abstraction is INamedTypeSymbol named)
            {
                related.AddRange(ReviewRelationshipFacts.InterfaceImplementations(context, named));
                related.AddRange(ReviewRelationshipFacts.TypeConsumers(context, named));
            }
            else if (abstraction is IMethodSymbol contractMethod)
            {
                related.AddRange(ReviewRelationshipFacts.Callers(context, contractMethod));

                if (contractMethod.ReturnType is INamedTypeSymbol factoryContract)
                {
                    related.AddRange(
                        ReviewRelationshipFacts.Declarations(
                            context,
                            factoryContract,
                            "factory-returned-abstraction-contract"
                        )
                    );

                    related.AddRange(ReviewRelationshipFacts.InterfaceImplementations(context, factoryContract));
                    related.AddRange(ReviewRelationshipFacts.TypeConsumers(context, factoryContract));
                }
            }

            return subject with
            {
                RelatedAnchors = related.Distinct().ToArray(),
                ObservedSignal = signal + "; compiler-resolved implementation/consumer relationship anchors: " + related.Count +
                    "; unresolved external/reflection/dynamic users are not inferred.",
                EvidenceLimitation = related.Count == 0
                    ? "No source-backed implementation or consumer was resolved in loaded project context; external, reflection, and dynamic use remains unknown."
                    : null
            };
        }
    }

    private static string Normalized(BaseTypeSyntax entry) =>
        string.Concat(entry.Type.ToString().Where(character => !char.IsWhiteSpace(character)));

    /// <summary>
    /// Compares the individual base-list entries of each changed implementing type with its old counterpart. An added entry admits the
    /// abstraction it resolves to; a removed entry admits the abstraction its old text resolves to in the same declaration context.
    /// The abstraction is anchored by the changed participant, never by an unchanged sibling entry.
    /// </summary>
    private static void ChangedRelationships(
        RuleContext context,
        Dictionary<string, List<Entry>> groups,
        Func<Document, SemanticModel> modelOf
    )
    {
        HashSet<string> movedFromDeletedFiles = DeletedEntryKeys(context);

        foreach (Document document in context.ScanDocuments)
        {
            if (!RuleContext.IsEligibleSourceDocument(document))
            {
                continue;
            }

            foreach (BaseTypeDeclarationSyntax implementation in context.Root(document).DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                SyntaxNode? oldNode = context.Facts!.OldCounterpart(document, implementation);
                BaseTypeSyntax[] current = implementation.BaseList?.Types.ToArray() ?? [];
                BaseTypeSyntax[] previous = (oldNode as BaseTypeDeclarationSyntax)?.BaseList?.Types.ToArray() ?? [];

                if (oldNode is null)
                {
                    // No old counterpart: a new type (all entries are added) unless it only moved out of a deleted file.
                    if (current.Length == 0
                        || context.Admit(document, implementation, "new implementation", Projections.Header) is null)
                    {
                        continue;
                    }

                    previous = [];
                }

                string[] previousText = previous.Select(Normalized).ToArray();
                string[] currentText = current.Select(Normalized).ToArray();
                SemanticModel model = modelOf(document);
                INamedTypeSymbol? type = model.GetDeclaredSymbol(implementation);

                foreach (BaseTypeSyntax entry in current.Where(
                    entry => !previousText.Contains(Normalized(entry), StringComparer.Ordinal)
                ))
                {
                    if (movedFromDeletedFiles.Contains(implementation.Identifier.ValueText + "|" + Normalized(entry))
                        || model.GetTypeInfo(entry.Type).Type is not INamedTypeSymbol abstraction)
                    {
                        continue;
                    }

                    AddAbstraction(
                        context,
                        groups,
                        modelOf,
                        abstraction.OriginalDefinition,
                        "implementation relationship added: " + implementation.Identifier.ValueText + " now lists " + entry.Type,
                        RelationshipChanged,
                        document,
                        entry.Span,
                        type?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                    );
                }

                foreach (BaseTypeSyntax entry in previous.Where(
                    entry => !currentText.Contains(Normalized(entry), StringComparer.Ordinal)
                ))
                {
                    TypeSyntax parsed = SyntaxFactory.ParseTypeName(Normalized(entry));

                    if (model.GetSpeculativeTypeInfo(
                        implementation.SpanStart,
                        parsed,
                        SpeculativeBindingOption.BindAsTypeOrNamespace
                    ).Type is not INamedTypeSymbol abstraction
                        || abstraction.TypeKind == TypeKind.Error
                        || (type is not null && Implements(type, abstraction)))
                    {
                        continue;
                    }

                    TextSpan span = implementation.BaseList?.Span ?? implementation.Identifier.Span;

                    AddAbstraction(
                        context,
                        groups,
                        modelOf,
                        abstraction.OriginalDefinition,
                        "implementation relationship removed: " + implementation.Identifier.ValueText + " no longer lists " + entry.Type,
                        RelationshipChanged,
                        document,
                        span,
                        type?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                    );
                }
            }
        }
    }

    /// <summary>
    /// A deleted C# file has no document, so its removed base lists are resolved by name in the owning project's compilation and its
    /// project references (the project's own declarations first). A name that does not resolve uniquely is disclosed, not guessed.
    /// </summary>
    private static void DeletedRelationships(
        RuleContext context,
        Dictionary<string, List<Entry>> groups,
        Func<Document, SemanticModel> modelOf
    )
    {
        foreach (DeletedSource deleted in context.Facts!.DeletedSources)
        {
            BaseTypeDeclarationSyntax[] types = deleted.Old.Root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(
                type => type.BaseList is not null
            ).ToArray();

            if (types.Length == 0)
            {
                continue;
            }

            Project? owner = context.OwningProject(deleted.Path);

            if (owner is null)
            {
                context.AddNote(
                    $"Deleted C# file '{deleted.Path}' lies outside every loaded project; the relationships of its types could not be attributed."
                );

                continue;
            }

            Compilation compilation = context.Session.GetCompilation(owner);

            INamedTypeSymbol[] references = owner.ProjectReferences.Select(
                reference => context.Session.GetCompilation(owner.Solution.GetProject(reference.ProjectId)!)
            ).SelectMany(
                referenced => referenced.GetSymbolsWithName(_ => true, SymbolFilter.Type).OfType<INamedTypeSymbol>()
            ).ToArray();

            foreach (BaseTypeDeclarationSyntax type in types)
            {
                foreach (BaseTypeSyntax entry in type.BaseList!.Types)
                {
                    TypeSyntax parsed = SyntaxFactory.ParseTypeName(Normalized(entry));

                    string name = parsed switch
                    {
                        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
                        GenericNameSyntax generic => generic.Identifier.ValueText,
                        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
                        _ => ""
                    };

                    int arity = (parsed as GenericNameSyntax ?? (parsed as QualifiedNameSyntax)?.Right as GenericNameSyntax)?.TypeArgumentList.Arguments.Count ?? 0;

                    if (name.Length == 0)
                    {
                        continue;
                    }

                    INamedTypeSymbol[] own = compilation.GetSymbolsWithName(name, SymbolFilter.Type).OfType<INamedTypeSymbol>().Where(
                        symbol => symbol.Arity == arity
                    ).ToArray();

                    INamedTypeSymbol[] found = own.Length > 0
                        ? own
                        : references.Where(symbol => symbol.Name == name && symbol.Arity == arity).ToArray();

                    INamedTypeSymbol[] distinct = found.Select(symbol => symbol.OriginalDefinition).Distinct<INamedTypeSymbol>(
                        SymbolEqualityComparer.Default
                    ).ToArray();

                    if (distinct.Length == 0)
                    {
                        continue; // Not source-backed in this project context (external type): nothing to anchor.
                    }

                    if (distinct.Length > 1)
                    {
                        context.AddNote(
                            $"Deleted C# file '{deleted.Path}' listed '{entry.Type}' of '{type.Identifier.ValueText}', which matches several declarations; the removed relationship could not be attributed to one abstraction."
                        );

                        continue;
                    }

                    INamedTypeSymbol abstraction = distinct[0];

                    // A type of the same name that still implements it means the relationship moved (for example a rename), not ended.
                    if (compilation.GetSymbolsWithName(type.Identifier.ValueText, SymbolFilter.Type).OfType<INamedTypeSymbol>().Any(
                        survivor => Implements(survivor, abstraction)
                    ))
                    {
                        continue;
                    }

                    AddAbstraction(
                        context,
                        groups,
                        modelOf,
                        abstraction,
                        "implementation relationship removed: " + type.Identifier.ValueText + " in deleted file " + deleted.Path + " listed " + entry.Type,
                        RelationshipDeleted,
                        null,
                        default,
                        null
                    );
                }
            }
        }
    }

    private static HashSet<string> DeletedEntryKeys(RuleContext context) =>
        context.Facts!.DeletedSources.SelectMany(
            deleted => deleted.Old.Root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Where(
                type => type.BaseList is not null
            ).SelectMany(
                type => type.BaseList!.Types.Select(entry => type.Identifier.ValueText + "|" + Normalized(entry))
            )
        ).ToHashSet(
            StringComparer.Ordinal
        );

    private static bool Implements(INamedTypeSymbol type, INamedTypeSymbol abstraction)
    {
        INamedTypeSymbol definition = abstraction.OriginalDefinition;

        return type.AllInterfaces.Any(
            contract => SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, definition)
        )
            || BaseTypesOf(type).Any(
                baseType => SymbolEqualityComparer.Default.Equals(baseType.OriginalDefinition, definition)
            );
    }

    private static IEnumerable<INamedTypeSymbol> BaseTypesOf(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    private static void AddAbstraction(
        RuleContext context,
        Dictionary<string, List<Entry>> groups,
        Func<Document, SemanticModel> modelOf,
        INamedTypeSymbol definition,
        string reason,
        int kind,
        Document? anchorDocument,
        TextSpan anchorSpan,
        string? anchorSymbol
    )
    {
        foreach (SyntaxReference reference in definition.DeclaringSyntaxReferences)
        {
            if (context.DocumentOf(reference.SyntaxTree) is not Document declaring
                || !RuleContext.IsEligibleSourceDocument(declaring))
            {
                continue;
            }

            SyntaxNode declaration = reference.GetSyntax();

            if (TryAbstraction(context, declaring, declaration, modelOf(declaring)) is not ISymbol symbol)
            {
                continue;
            }

            Add(
                groups,
                context,
                new Entry(declaring, declaration, symbol, reason, kind, anchorDocument, anchorSpan, anchorSymbol)
            );
        }
    }

    private static bool IsCandidateShape(SyntaxNode node) =>
        node is InterfaceDeclarationSyntax
            or ClassDeclarationSyntax
            or StructDeclarationSyntax
            or RecordDeclarationSyntax
            or MethodDeclarationSyntax;

    private static ISymbol? TryAbstraction(
        RuleContext context,
        Document document,
        SyntaxNode node,
        SemanticModel model
    )
    {
        if (!IsCandidateShape(node))
        {
            return null;
        }

        ISymbol? symbol = node switch
        {
            BaseTypeDeclarationSyntax type => model.GetDeclaredSymbol(type),
            MethodDeclarationSyntax method => model.GetDeclaredSymbol(method),
            _ => null
        };

        if (symbol is null)
        {
            return null;
        }

        bool genericAbstraction = symbol is INamedTypeSymbol { TypeParameters.Length: > 0, IsAbstract: true }
            || symbol is IMethodSymbol
            {
                TypeParameters.Length: > 0, ReturnType: INamedTypeSymbol
                {
                    TypeKind: TypeKind.Interface
                        or TypeKind.Delegate
                }
            };

        bool abstraction = node is InterfaceDeclarationSyntax
            || symbol.IsAbstract
            || genericAbstraction;

        bool factory = node is MethodDeclarationSyntax methodNode
            && model.GetTypeInfo(methodNode.ReturnType).Type is INamedTypeSymbol
            {
                TypeKind: TypeKind.Interface
                    or TypeKind.Delegate
            }
                or { IsAbstract: true };

        return abstraction || factory ? symbol : null;
    }

    private static void Add(
        Dictionary<string, List<Entry>> groups,
        RuleContext context,
        Entry entry
    )
    {
        string key = context.ProjectIdentity(entry.Document) + "\0symbol:" + entry.Symbol.ToDisplayString(
            SymbolDisplayFormat.CSharpErrorMessageFormat
        );

        if (!groups.TryGetValue(key, out List<Entry>? group))
        {
            groups[key] = group = [];
        }

        if (!group.Any(
            existing => existing.Kind == entry.Kind
                && existing.Document.Id == entry.Document.Id
                && existing.Node.Span == entry.Node.Span
                && existing.AnchorSpan == entry.AnchorSpan
                && existing.AnchorDocument?.Id == entry.AnchorDocument?.Id
        ))
        {
            group.Add(entry);
        }
    }
}
