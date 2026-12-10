using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// One in-scope subject a rule found. The rule has already applied its own locality, so every subject carries the reason it is
/// in scope ("full scan" in a full scan). <see cref="Enrich"/> defers expensive relationship evidence until the subject is known to be reported.
/// </summary>
internal sealed record ReviewSubject(
    string Identity,
    ReviewItem Item,
    string LocalityReason,
    IReadOnlyList<ReviewAnchor>? RelatedAnchors = null,
    string? ObservedSignal = null,
    string? LegitimateCase = null,
    ReviewAnchor? PrimaryAnchor = null,
    Func<RuleContext, ReviewSubject, ReviewSubject>? Enrich = null,
    string? EvidenceLimitation = null
);

internal sealed record RuleModuleResult(IReadOnlyList<Finding> Findings, IReadOnlyList<ReviewSubject> ReviewSubjects)
{
    internal static RuleModuleResult FindingsOnly(IEnumerable<Finding> findings) => new(findings.ToArray(), []);

    internal static RuleModuleResult Subjects(IEnumerable<ReviewSubject> subjects) => new([], subjects.ToArray());
}

internal sealed record RuleModuleExecution(Rule Descriptor, RuleModuleResult Result);

/// <summary>
/// Lazy services available to rule modules for one command. <see cref="Changes"/> is null for a full scan (no diff is acquired)
/// and non-null, possibly empty, for a differential scan. Locality is decided by each rule through the small primitives below.
/// </summary>
internal sealed class RuleContext
{
    internal const string FullScanReason = "full scan: every eligible subject";
    private readonly Lazy<IReadOnlyList<Document>> documents;
    private readonly Lazy<IReadOnlyList<Document>> changedDocuments;
    private readonly List<string> incomplete = [];
    private readonly Lock incompleteLock = new();

    internal RuleContext(RepositorySession session, ChangeSet? changes = null)
    {
        Session = session;
        Changes = changes;
        Facts = changes is null ? null : new ChangeFacts(this, changes);

        documents = new Lazy<IReadOnlyList<Document>>(
            () => session.Projects.SelectMany(project => project.Documents).Where(IsEligibleSourceDocument).ToArray(),
            LazyThreadSafetyMode.ExecutionAndPublication
        );

        changedDocuments = new Lazy<IReadOnlyList<Document>>(
            ResolveChangedDocuments,
            LazyThreadSafetyMode.ExecutionAndPublication
        );
    }

    internal RepositorySession Session
    {
        get;
    }

    internal ChangeSet? Changes
    {
        get;
    }

    internal ChangeFacts? Facts
    {
        get;
    }

    internal bool IsDifferential => Changes is not null;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> relationshipEnumerations = new(
        StringComparer.Ordinal
    );

    /// <summary>How many times each relationship family (implementations, consumers, callers, test-references) was enumerated over the loaded projects in this command.</summary>
    internal IReadOnlyDictionary<string, int> RelationshipEnumerations => relationshipEnumerations;

    internal void CountRelationshipEnumeration(string family) =>
        relationshipEnumerations.AddOrUpdate(family, 1, (_, count) => count + 1);

    private readonly List<string> notes = [];

    /// <summary>Rule-disclosed limitations that do not make the analysis incomplete (for example, a deletion whose relationships cannot be attributed).</summary>
    internal IReadOnlyList<string> Notes
    {
        get
        {
            lock (incompleteLock)
            {
                return notes.ToArray();
            }
        }
    }

    internal void AddNote(string note)
    {
        lock (incompleteLock)
        {
            if (!notes.Contains(note))
            {
                notes.Add(note);
            }
        }
    }

    internal IReadOnlyList<string> IncompleteReasons
    {
        get
        {
            lock (incompleteLock)
            {
                return incomplete.ToArray();
            }
        }
    }

    internal void MarkIncomplete(string reason)
    {
        lock (incompleteLock)
        {
            if (!incomplete.Contains(reason))
            {
                incomplete.Add(reason);
            }
        }
    }

    /// <summary>Every eligible source document of the loaded projects.</summary>
    internal IReadOnlyList<Document> Documents => documents.Value;

    /// <summary>Eligible documents whose current content differs textually from the base commit (a differential scan only).</summary>
    internal IReadOnlyList<Document> ChangedDocuments => changedDocuments.Value;

    /// <summary>The documents a rule enumerates its own subjects from: everything for a full scan, changed documents for a differential scan.</summary>
    internal IReadOnlyList<Document> ScanDocuments => IsDifferential ? ChangedDocuments : Documents;

    private IReadOnlyList<Document> ResolveChangedDocuments()
    {
        List<Document> result = new();

        foreach (SourceChange change in Changes!.Files.Where(
            file => file.HasTextualChange && file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
        ))
        {
            IReadOnlyList<Document> loaded = Session.DocumentsAt(change.Path);

            if (loaded.Count == 0)
            {
                if (IsSourcePathEligible(change.Path.Replace('/', Path.DirectorySeparatorChar))
                    && !GeneratedOnDisk(change.Path))
                {
                    MarkIncomplete(
                        $"Changed C# file '{change.Path}' is not included by any discoverable SDK-style project and was not analyzed."
                    );
                }

                continue;
            }

            result.AddRange(loaded.Where(IsEligibleSourceDocument));
        }

        return result.OrderBy(document => RelativePath(document), StringComparer.Ordinal).ThenBy(
            document => ProjectIdentity(document),
            StringComparer.Ordinal
        ).ToArray();
    }

    private bool GeneratedOnDisk(string relative)
    {
        string path = Path.Combine(Session.Root, relative.Replace('/', Path.DirectorySeparatorChar));

        if (!File.Exists(path))
        {
            return false;
        }

        using StreamReader reader = new(path);

        for (int line = 0; line < 5 && reader.ReadLine() is string text; line++)
        {
            if (text.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // ---- Locality primitives -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Decides whether a declaration-level subject is in scope. A full scan always admits. A differential scan admits when the
    /// <paramref name="projection"/> of the declaration differs from the projection of its paired old declaration; without a
    /// confident old counterpart it falls back to a real added or modified line in <paramref name="editSpan"/>
    /// (default: the declaration header and its leading documentation), never to a bare deletion next to it.
    /// </summary>
    internal string? Admit(
        Document document,
        SyntaxNode node,
        string reason,
        Func<SyntaxNode, string> projection,
        Func<SyntaxNode, TextSpan>? editSpan = null
    )
    {
        if (Facts is null)
        {
            return FullScanReason;
        }

        SourceChange? change = Facts.ChangeFor(document);

        if (change is not { HasTextualChange: true })
        {
            return null;
        }

        SourceText text = Text(document);

        if (!Facts.MayAffect(change, text, node.FullSpan))
        {
            return null;
        }

        SyntaxNode? old = Facts.OldCounterpart(document, node);

        if (old is not null)
        {
            return projection(old) != projection(node) ? reason : null;
        }

        if (change.Kind == ChangeKind.Added)
        {
            return reason + " (added file)";
        }

        return Facts.HasEdit(change, text, (editSpan ?? Projections.HeaderSpan)(node)) ? reason : null;
    }

    /// <summary>Admits a subject only by a real added or modified line in its span (no old-syntax comparison).</summary>
    internal string? AdmitEdit(
        Document document,
        TextSpan span,
        string reason
    )
    {
        if (Facts is null)
        {
            return FullScanReason;
        }

        SourceChange? change = Facts.ChangeFor(document);

        return change is { HasTextualChange: true } && Facts.HasEdit(change, Text(document), span) ? reason : null;
    }

    /// <summary>
    /// Admits one signal node (a catch clause, an acquisition, a mechanism call) inside its owning member by occurrence, not by text
    /// membership. Occurrences of the old and current owner are paired: an occurrence whose lines no hunk touched pairs with the old
    /// occurrence at the mapped position; an edited occurrence pairs with the old occurrence it overlaps when only whitespace or comments
    /// changed, or with an otherwise unpaired old occurrence of identical content (a move). An unpaired current occurrence is new or
    /// modified, so an identical second occurrence is admitted exactly where it was written. A removed old occurrence admits a surviving
    /// paired occurrence only when the rule supplies <paramref name="removalAffects"/> and it establishes the relationship; a removal alone
    /// never admits independent siblings.
    /// </summary>
    internal string? AdmitSignal(
        Document document,
        SyntaxNode signal,
        SyntaxNode? owner,
        Func<SyntaxNode, bool> syntacticSignal,
        string changedReason,
        string removedReason,
        Func<SyntaxNode, string>? text = null,
        Func<SyntaxNode, SyntaxNode, bool>? removalAffects = null
    )
    {
        if (Facts is null)
        {
            return FullScanReason;
        }

        SourceChange? change = Facts.ChangeFor(document);

        if (change is not { HasTextualChange: true })
        {
            return null;
        }

        Func<SyntaxNode, string> project = text ?? Projections.Tokens;
        SourceText source = Text(document);

        if (!Facts.MayAffect(change, source, (owner ?? signal).FullSpan))
        {
            return null;
        }

        SyntaxNode? oldOwner = owner is null ? null : Facts.OldCounterpart(document, owner);
        OldFile? old = Facts.Old(document);

        if (oldOwner is null
            || old is null)
        {
            return change.Kind == ChangeKind.Added || Facts.HasEdit(change, source, signal.Span) ? changedReason : null;
        }

        SyntaxNode[] oldSignals = oldOwner.DescendantNodesAndSelf().Where(syntacticSignal).ToArray();
        SyntaxNode[] currentSignals = owner!.DescendantNodesAndSelf().Where(syntacticSignal).ToArray();
        string[] oldText = oldSignals.Select(project).ToArray();
        string[] currentText = currentSignals.Select(project).ToArray();
        int?[] pairOfCurrent = new int?[currentSignals.Length];
        bool[] consumed = new bool[oldSignals.Length];

        (int First, int Last) OldLines(SyntaxNode node)
        {
            int first = old.Text.Lines.GetLineFromPosition(Math.Min(node.SpanStart, Math.Max(0, old.Text.Length - 1))).LineNumber + 1;

            int last = old.Text.Lines.GetLineFromPosition(
                Math.Min(Math.Max(node.Span.End - 1, node.SpanStart), Math.Max(0, old.Text.Length - 1))
            ).LineNumber + 1;

            return (first, last);
        }

        (int First, int Last) NewLines(SyntaxNode node)
        {
            int first = source.Lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;
            int last = source.Lines.GetLineFromPosition(Math.Max(node.Span.End - 1, node.SpanStart)).LineNumber + 1;

            return (first, last);
        }

        bool[] edited = currentSignals.Select(node => Facts.HasEdit(change, source, node.Span)).ToArray();

        // Pass 1: untouched occurrences pair with the old occurrence at the mapped start line.
        for (int i = 0; i < currentSignals.Length; i++)
        {
            if (edited[i])
            {
                continue;
            }

            int line = ChangeFacts.MapNewLineToOld(change, NewLines(currentSignals[i]).First);

            for (int j = 0; j < oldSignals.Length; j++)
            {
                if (!consumed[j]
                    && OldLines(oldSignals[j]).First == line
                    && oldText[j] == currentText[i])
                {
                    consumed[j] = true;
                    pairOfCurrent[i] = j;
                    break;
                }
            }
        }

        // Pass 2: edited occurrences whose content is unchanged (whitespace or comment edits) pair with the overlapped old occurrence.
        for (int i = 0; i < currentSignals.Length; i++)
        {
            if (pairOfCurrent[i] is not null)
            {
                continue;
            }

            (int first, int last) = NewLines(currentSignals[i]);

            int mappedFirst = ChangeFacts.MapNewLineToOld(change, first), mappedLast = Math.Max(
                mappedFirst,
                ChangeFacts.MapNewLineToOld(change, last)
            );

            for (int j = 0; j < oldSignals.Length; j++)
            {
                (int oldFirst, int oldLast) = OldLines(oldSignals[j]);

                if (!consumed[j]
                    && oldText[j] == currentText[i]
                    && oldFirst <= mappedLast
                    && oldLast >= mappedFirst)
                {
                    consumed[j] = true;
                    pairOfCurrent[i] = j;
                    break;
                }
            }
        }

        // Pass 3: an edited occurrence of identical content pairs with an old occurrence whose own lines were removed (a move).
        for (int i = 0; i < currentSignals.Length; i++)
        {
            if (pairOfCurrent[i] is not null)
            {
                continue;
            }

            for (int j = 0; j < oldSignals.Length; j++)
            {
                (int oldFirst, int oldLast) = OldLines(oldSignals[j]);

                if (!consumed[j]
                    && oldText[j] == currentText[i]
                    && change.Hunks.Any(hunk => hunk.Old.Count > 0 && hunk.Old.Overlaps(oldFirst, oldLast)))
                {
                    consumed[j] = true;
                    pairOfCurrent[i] = j;
                    break;
                }
            }
        }

        int index = Array.FindIndex(currentSignals, node => ReferenceEquals(node, signal));

        if (index < 0)
        {
            return null;
        }

        if (pairOfCurrent[index] is null)
        {
            return changedReason;
        }

        if (removalAffects is null)
        {
            return null;
        }

        for (int j = 0; j < oldSignals.Length; j++)
        {
            if (!consumed[j] && removalAffects(oldSignals[j], signal))
            {
                return removedReason;
            }
        }

        return null;
    }

    /// <summary>True when the declaration of a symbol in loaded source has a changed contract (header) relative to its old counterpart.</summary>
    internal bool ContractChanged(ISymbol? symbol)
    {
        if (Facts is null || symbol is null)
        {
            return false;
        }

        foreach (SyntaxReference reference in symbol.DeclaringSyntaxReferences)
        {
            Document? document = DocumentOf(reference.SyntaxTree);

            if (document is null || reference.GetSyntax() is not SyntaxNode node)
            {
                continue;
            }

            if (Admit(document, node, "contract changed", Projections.Header) is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Names of the methods whose contract (header) changed in a changed document, computed once per command. A call is a candidate
    /// for a changed provider contract only when its invoked name is among them; the call is then resolved by the compiler.
    /// </summary>
    internal IReadOnlySet<string> ChangedMethodContractNames() =>
        Session.GetFact(
            "changed-method-contract-names",
            () =>
            {
                HashSet<string> names = new(StringComparer.Ordinal);

                foreach (Document document in ChangedDocuments.Where(IsEligibleSourceDocument))
                {
                    foreach (Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax method in Root(document).DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>())
                    {
                        if (Admit(document, method, "contract changed", Projections.Header) is not null)
                        {
                            names.Add(method.Identifier.ValueText);
                        }
                    }
                }

                return (IReadOnlySet<string>)names;
            }
        );

    /// <summary>
    /// Discloses that a deleted file declared methods whose surviving callers a rule cannot attribute: the deleted provider has no
    /// current symbol to resolve a call against, and a name match alone is not a compiler-resolved relationship.
    /// </summary>
    internal void NoteDeletedMethods(string rule)
    {
        if (Facts is null)
        {
            return;
        }

        foreach (DeletedSource deleted in Facts.DeletedSources)
        {
            string[] names = deleted.Old.Root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>().Select(
                method => method.Identifier.ValueText
            ).Distinct(
                StringComparer.Ordinal
            ).Take(
                5
            ).ToArray();

            if (names.Length > 0)
            {
                AddNote(
                    $"Deleted C# file '{deleted.Path}' declared method(s) {string.Join(", ", names)}; {rule} does not attribute surviving callers of a deleted provider or callee (no current symbol to resolve, and a name match alone is not a relationship)."
                );
            }
        }
    }

    /// <summary>
    /// Binds an old syntax tree transiently in a project's current compilation (replacing <paramref name="replaces"/> when it is the
    /// old version of a current tree, otherwise added), parsed with the project's own options. Returns the semantic model and the
    /// rebound tree; nodes of the old tree are located in it by kind and span.
    /// </summary>
    internal (SemanticModel Model, SyntaxTree Tree) BindOld(
        Compilation compilation,
        SyntaxTree old,
        SyntaxTree? replaces
    )
    {
        SyntaxTree tree = compilation.SyntaxTrees.FirstOrDefault()?.Options is { } options
            ? old.WithRootAndOptions(old.GetRoot(), options)
            : old;

        Compilation bound = replaces is null
            ? compilation.AddSyntaxTrees(tree)
            : compilation.ReplaceSyntaxTree(replaces, tree);

        return (bound.GetSemanticModel(tree), tree);
    }

    internal static T Rebound<T>(SyntaxTree tree, T node) where T : SyntaxNode =>
        tree.GetRoot().DescendantNodesAndSelf().OfType<T>().First(
            candidate => candidate.Span == node.Span && candidate.RawKind == node.RawKind
        );

    /// <summary>The simple name an invocation calls (member, identifier or generic name), or empty.</summary>
    internal static string InvokedName(Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        Microsoft.CodeAnalysis.CSharp.Syntax.GenericNameSyntax generic => generic.Identifier.ValueText,
        _ => ""
    };

    /// <summary>
    /// The inferred owner of a deleted file (which no project loads): a directory heuristic, not historical project membership.
    /// Every loaded project whose directory contains the path is a plausible owner; nearness is not proof. A single plausible
    /// project is returned. No containing project, or several (same directory, or nested/ancestor directories), return null with a
    /// deterministic note that states the deleted path, the plausible projects when ambiguous, and what could not be attributed
    /// (<paramref name="unattributed"/>). The note limits attribution; it does not prove the absence of a relationship.
    /// </summary>
    internal Project? OwningProject(string relativePath, string unattributed)
    {
        string full = Path.GetFullPath(
            Path.Combine(Session.Root, relativePath.Replace('/', Path.DirectorySeparatorChar))
        );

        Project[] plausible = Session.Projects.Where(
            project => project.FilePath is string file
                && full.StartsWith(
                    Path.GetDirectoryName(file)! + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
        ).GroupBy(
            ProjectIdentity,
            StringComparer.Ordinal
        ).OrderBy(
            group => group.Key,
            StringComparer.Ordinal
        ).Select(
            group => group.First()
        ).ToArray();

        if (plausible.Length == 1)
        {
            return plausible[0];
        }

        AddNote(
            plausible.Length == 0
                ? $"Deleted C# file '{relativePath}' lies outside every loaded project; {unattributed} could not be attributed."
                : $"Deleted C# file '{relativePath}' has ambiguous project ownership (directory heuristic; plausible projects: {string.Join(
                    ", ",
                    plausible.Select(ProjectIdentity)
                )}); {unattributed} was not attributed to any of them."
        );

        return null;
    }

    internal Document? DocumentOf(SyntaxTree tree)
    {
        if (tree.FilePath is not { Length: > 0 } path)
        {
            return null;
        }

        IReadOnlyList<Document> candidates = Session.DocumentsAt(Session.Relative(path));

        return candidates.FirstOrDefault(candidate => ReferenceEquals(Tree(candidate), tree)) ?? candidates.FirstOrDefault();
    }

    // ---- Document facts -------------------------------------------------------------------------------------------------------

    internal string RelativePath(Document document) =>
        document.FilePath is string path ? Session.Relative(path) : document.Name;

    internal string ProjectIdentity(Document document) => ProjectIdentity(document.Project);

    internal string ProjectIdentity(Project project) =>
        project.FilePath is string path ? Session.Relative(path) : project.Name;

    internal static bool IsEligibleSourceDocument(Document document)
    {
        if (document.FilePath is not string path || !IsSourcePathEligible(path))
        {
            return false;
        }

        return !HasGeneratedHeader(document.GetTextAsync().GetAwaiter().GetResult().ToString());
    }

    internal static bool IsSourcePathEligible(string path)
    {
        if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (parts.Any(
            x => x is "bin"
                or "obj"
                or ".git"
                or ".hygiene"
        ))
        {
            return false;
        }

        string file = Path.GetFileName(path);

        return !(
            file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
        );
    }

    private static bool HasGeneratedHeader(string text) =>
        string.Join("\n", text.Split('\n').Take(5)).Contains("<auto-generated", StringComparison.OrdinalIgnoreCase);

    internal SourceText Text(Document document) =>
        Session.GetFact(("source-text", document.Id), () => document.GetTextAsync().GetAwaiter().GetResult());

    internal SyntaxTree Tree(Document document) =>
        Session.GetFact(
            ("syntax-tree", document.Id),
            () => document.GetSyntaxTreeAsync().GetAwaiter().GetResult() ?? throw new ProductException(
                $"Roslyn did not provide syntax for '{document.FilePath}'."
            )
        );

    internal SyntaxNode Root(Document document) =>
        Session.GetFact(("syntax-root", document.Id), () => Tree(document).GetRoot());

    internal Compilation Compilation(Document document) => Session.GetCompilation(document.Project);

    internal SemanticModel SemanticModel(Document document) =>
        Session.GetFact(("semantic-model", document.Id), () => Compilation(document).GetSemanticModel(Tree(document)));

    internal DocumentationSubjectFact DocumentationSubjects(Document document) =>
        Session.GetFact(
            ("documentation-subjects", document.Id),
            () => DocumentationSubjectFact.Create(Root(document), SemanticModel(document))
        );

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, EvidenceSource?> evidenceFiles = new(
        StringComparer.Ordinal
    );

    /// <summary>The current text and syntax of a repository-relative source path, from the loaded document when there is one, otherwise from disk.</summary>
    internal EvidenceSource? EvidenceFile(string relativePath) =>
        evidenceFiles.GetOrAdd(
            relativePath,
            _ =>
            {
                Document? document = Session.DocumentsAt(relativePath).FirstOrDefault();
                string? content = null;
                SyntaxTree? tree = null;

                if (document is not null)
                {
                    content = Text(document).ToString();
                    tree = Tree(document);
                }
                else
                {
                    string path = Path.GetFullPath(
                        Path.Combine(Session.Root, relativePath.Replace('/', Path.DirectorySeparatorChar))
                    );

                    if (Session.WithinRoot(path) && File.Exists(path))
                    {
                        content = File.ReadAllText(path);
                        tree = CSharpSyntaxTree.ParseText(content);
                    }
                }

                return content is null || tree is null
                    ? null
                    : new EvidenceSource(
                        tree.GetText(),
                        tree,
                        Convert.ToHexString(
                            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content))
                        )
                    );
            }
        );
}

internal sealed record EvidenceSource(
    SourceText Text,
    SyntaxTree Tree,
    string Sha256
);

internal interface IRuleModule
{
    public Rule Descriptor
    {
        get;
    }

    public RuleModuleResult Evaluate(RuleContext context);
}

internal interface ISemanticReviewRuleModule : IRuleModule
{
    public IReadOnlyList<ReviewQuestion> Questions
    {
        get;
    }

    public string EscalationCondition
    {
        get;
    }
}

/// <summary>The retained rule portfolio in stable catalog order: three deterministic documentation rules, then the semantic review rules.</summary>
internal static class RuleCatalog
{
    internal static IReadOnlyList<IRuleModule> Modules
    {
        get;
    } =
    [
        new DocumentationSummaryRequiredRuleModule(),
        new DocumentationXmlConsistencyRuleModule(),
        new DocumentationSentenceRuleModule(),
        new AbstractionNecessityReviewRuleModule(),
        new IndirectionValueReviewRuleModule(),
        new ResponsibilityCohesionReviewRuleModule(),
        new BoundaryOwnershipReviewRuleModule(),
        new AuthorityUniquenessReviewRuleModule(),
        new LifecycleBindingReviewRuleModule(),
        new MechanismExplicitnessReviewRuleModule(),
        new BehaviorErrorContractReviewRuleModule(),
        new BehaviorValidationBoundaryReviewRuleModule(),
        new BehaviorStateConsistencyReviewRuleModule(),
        new BehaviorResourceOwnershipReviewRuleModule(),
        new TestAssertionEffectivenessReviewRuleModule(),
        new TestChangeContractCoverageReviewRuleModule(),
        new TestIsolationCouplingReviewRuleModule(),
        new DocumentationSummaryQualityReviewRuleModule(),
        new DocumentationSummaryGermanReviewRuleModule(),
        new CommentIntentQualityReviewRuleModule()
    ];

    internal static Rule[] All { get; } = Modules.Select(module => module.Descriptor).ToArray();
}
