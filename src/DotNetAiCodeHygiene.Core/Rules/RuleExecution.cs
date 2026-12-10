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
    /// Admits one signal node (a catch clause, an acquisition, a mechanism call) inside its owning member. The signal is in scope
    /// when it is new or modified relative to the old owner, or when the owner lost a comparable signal that the old owner had
    /// (the surviving signals of an owner whose comparable path was removed are affected, with an explicit reason).
    /// </summary>
    internal string? AdmitSignal(
        Document document,
        SyntaxNode signal,
        SyntaxNode? owner,
        Func<SyntaxNode, bool> syntacticSignal,
        string changedReason,
        string removedReason,
        Func<SyntaxNode, string>? text = null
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

        if (oldOwner is null)
        {
            return change.Kind == ChangeKind.Added || Facts.HasEdit(change, source, signal.Span) ? changedReason : null;
        }

        string[] oldSignals = oldOwner.DescendantNodesAndSelf().Where(syntacticSignal).Select(project).ToArray();
        string[] currentSignals = owner!.DescendantNodesAndSelf().Where(syntacticSignal).Select(project).ToArray();

        if (!oldSignals.Contains(project(signal), StringComparer.Ordinal))
        {
            return changedReason;
        }

        var remaining = currentSignals.GroupBy(value => value, StringComparer.Ordinal).ToDictionary(
            group => group.Key,
            group => group.Count(),
            StringComparer.Ordinal
        );

        foreach (string old in oldSignals)
        {
            if (remaining.TryGetValue(old, out int left) && left > 0)
            {
                remaining[old] = left - 1;
            }
            else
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

    private static bool IsSourcePathEligible(string path)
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
