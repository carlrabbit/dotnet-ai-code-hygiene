# M0052 — Technical implementation seeds

Planning-owned companion to the primary milestone. Product acceptance and permissions are in the primary milestone. The architecture and code below are recommended technical starting points, not additional product requirements or production source. Adapt them when evidence warrants. These snippets have been source-reviewed against the current repository, not compiled or executed on the Windows host. Do not copy all of them mechanically.

## 1. Target architecture and implementation order

Recommended sequence:
1. Capture the old baseline evidence; inventory existing test guarantees and dependency references.
2. Replace CLI dispatch and engine orchestration with a read-only scan pipeline, retain existing command output/metrics helpers where useful. Remove profile, bootstrap, normalization, acceptance and audit branches rather than simulate them.
3. Build Git change acquisition and the Roslyn change facts; exercise real Git before wiring rules. Keep acquisition independent from rule policy.
4. Adapt the three representative rules below first, then the remaining portfolio using the locality table. Remove obsolete rule machinery and test fixtures as each boundary is retired.
5. Simplify test setup, run the focused final categories, measure and reconcile docs.

Suggested production responsibilities (names are illustrative):
- CLI Program/CliInvocation: parse mode, resolve rule selection/config, invoke scan, render text/JSON, propagate errors. No persistent workflow.
- HygieneEngine: orchestrate one scan and own session lifetime; select eligible rules before expensive acquisition. Full scan has no ChangeSet; differential has a non-null ChangeSet, even if empty.
- GitRepositoryAdapter/RepositoryBoundary: resolve commit and return a typed repository delta. Keep existing ExternalCommandAdapters and observed execution scopes. Do not introduce LibGit2 or a Git service.
- RepositorySession: root, project loading and command-scoped lazy compiler resources. Preserve current project-aware source filtering, compiler references and error visibility. Remove gate-specific target selection, inferred base and checkpoint logic. Keep real project acquisition separate from in-memory rule tests.
- RuleContext: expose documents, cached compiler facts and optional delta. Provide small reusable queries for spans, declaration comparison and related semantic facts. No central rule admission policy, no rule DSL.
- Rule modules: discover actual eligible subjects, apply their own locality before expensive evidence expansion, then emit deterministic findings or review candidates. Result materializer sorts and renders; no acceptance state.

Conceptual flow:
```csharp
using var session = new RepositorySession(root, dependencies);
ChangeSet? changes = options.Base is null
    ? null
    : repository.ReadChanges(options.Base);
if (changes is { IsEmpty: true })
{
    return ScanResult.Empty(changes.BaseCommit);
}
var context = new RuleContext(session, changes);
return Materialize(selectedRules.Select(rule => rule.Evaluate(context)));
```
Names intentionally not existing API. Resolve and validate options/config first even on an empty delta. If project/config-only changes are present, do not classify them as empty before applicable rules can consider them. An error is not an empty result. Avoid loading all compilations when no relevant source or rule requires them.

## 2. Concrete Git acquisition

Use ProcessStartInfo.ArgumentList via current observed runner (not shell interpolation). Candidate commands, run from repository root:

```text
git rev-parse --verify --end-of-options <ref>^{commit}
git diff --no-ext-diff --no-textconv --no-color --no-renames --raw -z <resolved-sha> --
git -c core.quotePath=true diff --no-ext-diff --no-textconv --no-color --no-renames --unified=0 --src-prefix=a/ --dst-prefix=b/ <resolved-sha> --
git ls-files --others --exclude-standard -z
```

This is one patch acquisition, plus one raw metadata inventory, one ref lookup and one untracked inventory, independent of file count. Root discovery or metrics may add constant overhead. No per-file subprocess. Disable rename detection deliberately in this seed: deletion+addition gives reliable conservative path attribution, including pure renames (new path treated as added). Do not require rename similarity or identity preservation; report this treatment in help. If choosing native rename detection instead, handle both paths and pure renames explicitly. The exact commit is compared to the working tree, not HEAD or the index separately. Raw metadata identifies mode-only and binary changes even when no hunks; don't treat these as textual C# modifications. Untracked paths must be deduplicated against tracked change destinations, e.g. staged deletion with recreated working file. Check the actual final working content against base where necessary, not the union of staged and unstaged changed paths.

Recommended representation:
```csharp
internal readonly record struct LineRange(int Start, int Count)
{
    internal int EndExclusive => Start + Count;
    internal bool Overlaps(int first, int lastInclusive) =>
        Count > 0 && Start <= lastInclusive && first < EndExclusive;
}

internal sealed record ChangeHunk(
    LineRange Old, LineRange New,
    IReadOnlyList<string> RemovedLines,
    IReadOnlyList<string> AddedLines);

internal enum ChangeKind { Added, Modified, Deleted, Renamed, Other }

internal sealed record SourceChange(
    string? OldPath, string? NewPath, ChangeKind Kind,
    IReadOnlyList<ChangeHunk> Hunks);

internal sealed record ChangeSet(
    string BaseCommit, IReadOnlyList<SourceChange> Files)
{
    internal bool IsEmpty => Files.Count == 0;
}
```

Git line numbers are one-based; zero-count start is a boundary after line Start (0 before first line), not an included line. Parse hunk header with both old/new counts, omitted count = 1. Preserve removed/added lines exactly except patch marker, including empty lines and no-final-newline metadata. Parse file boundaries only outside hunks; track remaining old/new counts to avoid interpreting a source line beginning with diff markers as metadata. Raw -z supplies unambiguous path metadata; patch paths can be Git C-quoted, including octal UTF-8 bytes; decode quoted bytes before interpreting UTF-8, not as individual Unicode code points. Match sections by decoded old/new paths; don't split diff headers on spaces or trust ordinal pairing without verification. Use ---/+++ file markers for textual hunks, handle /dev/null, and raw metadata for sections without hunks. Malformed/unmatched output fails with diagnostic rather than silently dropping changes. Normalize repository-relative separators without changing case on case-sensitive filesystems. No silent path traversal. Real tests cover whitespace, non-ASCII, leading dash, binary/mode-only, empty added file, deletion-only and no final newline.

If old text is needed, prefer reconstructing old lines from current text and patch hunks (reverse replacement from bottom to top), with exact line/count checks; no historical compilation. For deleted files, the complete removed text is in an ordinary textual deletion patch. Alternatively use one batched git cat-file --batch input for all needed base blobs, if reconstruction proves fragile. A single batch is acceptable; never fetch per candidate. Do not claim a consistent snapshot if concurrent edits make patch/current content incompatible; return an incomplete/error diagnostic. Normalize line endings for semantic comparison, not for modifying files. Keep no on-disk snapshot. Avoid new general snapshot/recovery infrastructure.

### Locality facts: current and old syntax

A line overlap is only a coarse candidate filter. The rule's affected semantic part is the admission unit. Use current Roslyn syntax and, lazily for changed C# files, parse old text with equivalent parse options. Compare relevant syntax projections of corresponding declarations/operations, not entire class ToFullString. Match by project + declaration kind + containing declaration path + name/signature where available; use hunk overlap and mapped position to pair changed signatures. Ambiguous matches must not pull arbitrary siblings into scope. An old parse tree is sufficient for many deletions; resolve surviving owner or named relationship against current compilation where possible. If old relationship cannot be resolved, report limitation; no guessed full graph.

Useful primitive queries (not a fixed interface): HasCurrentEdit(document, span), HasOldEdit(path, span), TryGetOldDeclaration(current declaration), HasRelevantSyntaxChange(old/current selected syntax), ChangedDocuments and changed member/type facts. Map spans via SourceText.Lines, using last included character rather than exclusive end when computing overlap. For old-only hunk, identify deleted declaration/element using old syntax, then locate actual surviving owner; never mark arbitrary neighboring new line as changed. Syntax equivalence ignores ordinary trivia when comparing code; explicitly compare documentation/comment trivia for those rules. Do not admit indentation-only changes unless they materially alter the actual rule subject. Do not add a generic semantic differencing engine: implement the small shared primitives and rule-specific projections where needed.

## 3. Reference adaptations

### A. DocumentationSummaryRequiredRuleModule

Existing DocumentationSubjectFact.Create resolves covered declarations and positional property carriers using real semantic model, and DocumentationSummarySubject provides Declaration, Symbol, CarrierContent, ParameterName, HasSummary and HasDirectInheritdoc. Retain these. In Evaluate, apply a rule-owned predicate before creating a missing-summary finding. Example sketch:
```csharp
foreach (DocumentationSummarySubject subject in context.DocumentationSubjects(document).SummarySubjects)
{
    if (subject.HasSummary || subject.HasDirectInheritdoc)
        continue;
    if (context.Changes is not null &&
        !SummaryLocality.IsAffected(context, document, subject))
        continue;
    // Existing Make/finding construction, without persistence identity.
}
```
Implement SummaryLocality as a small function (not framework). For ordinary declaration compare the header (modifiers/accessibility, identifier, parameters, type parameters, return/type, explicit contract clauses) without body, nested members or unrelated trivia; also compare only this subject's summary/direct inheritdoc carrier. For type declarations, do not include the entire member list. For positional properties compare matching parameter declaration and matching param XML; do not make a change to another record parameter's prose affect every property. For added declarations or changed signature with no confidently matching old node, use actual hunk/declaration evidence, not absence of a match alone. Deleted carrier: old declaration has it, current matching declaration lacks it, old changed span intersects it. Use existing documentation extraction rather than invent XML parser. docs.xml.consistent additionally compares documented declaration contract and relevant XML, while docs.text.sentence only compares changed prose elements. Summary quality uses contract + carrier; German uses carrier only.

Concrete oracle:
```csharp
// Before
public class C
{
    public int Old() => 1;
    public int Work() => 2;
}
// After (body-only edit)
public class C
{
    public int Old() => 1;
    public int Work() => 3;
}
```
Full reports C, Old, Work as missing summaries; differential reports none. Replace Work signature with public long Work() => 3; differential reports Work only. Add a new method: report that method only. Delete existing summary on Work: report Work only. Change record parameter B's summary: do not report A's missing summary. Same-line declarations require syntax comparison rather than line overlap alone.

### B. BehaviorErrorContractReviewRuleModule

Existing IsFailureOutcomeSignal detects catches, throw expressions, filters, fallback and recognized conversion/retry invocations. Keep this predicate and BehaviorReviewSupport.DeclaredOwner/Create. In full, enumerate all eligible current signals. In differential, initially restrict enumeration to changed source and explicitly affected owner relationships, then for each signal test changed failure path or relevant owner behavior before creating subject. For a catch, its filter/block plus the associated try path may matter; for conversion/retry, invocation and relevant arguments/owner data flow matter. Compare old/current relevant operation syntax; no generic whole-class admission. Do not treat every signal in an unrelated method as relevant. For a method with multiple independent signals, changed unrelated statement does not automatically admit every signal; where changed owner behavior actually affects the failure path, document the reason. Example: change catch body from throw to return default => report that catch; edit another method => no candidate for catch; remove catch entirely => no current catch candidate, but a surviving relevant fallback signal can be admitted if affected. Use current Roslyn semantic model to resolve invocation, not name-only heuristics beyond existing detector. Preserve legitimate-case and escalation text; candidate is not a finding of defect.

### C. AbstractionNecessityReviewRuleModule

Existing Evaluate groups declared abstraction/factory symbols by project-qualified identity and Enrich queries implementations/consumers. Current changed check uses whole declaration span; Enrich is selected-work-only and ReviewRelationshipFacts scans all projects per subject. Replace that admission flow.

Recommended concrete approach:
- Build direct candidates from changed interface/abstract/factory contract nodes, including partial declarations. Header/member contract changes matter; unrelated implementation body changes do not.
- Independently inspect changed base-list entries / interface implementation relationship declarations. Resolve current INamedTypeSymbol.AllInterfaces and BaseType chain for affected types; derive actual added/changed relationship from old base-list syntax and current semantic symbol. For removal, inspect old base-list and resolve its name in surviving project context if unambiguous. Do not assume every unchanged interface implemented by a changed class is affected.
- Union direct abstraction identities and affected relationship identities, scoped to project/symbol, then materialize candidates from current declarations. Anchor changed implementation/base-list when relationship drives admission; abstraction declaration is related evidence.
- Build shared lazy facts only when requested, e.g. enumerate current base types/interfaces and resolved consumers once per relevant project/compilation, index by original definition plus project/assembly identity. Cross-compilation symbols cannot safely be compared by display name alone; use compiler-resolved project/assembly and symbol identity, or resolve into owning compilation. Avoid repeated whole-solution traversal per candidate. Reuse ReviewRelationshipFacts where it supplies correct facts; its existing path-first lookup and broad owner spans require care with linked files/partial types.
- For full scan collect all eligible abstractions; shared relationship facts amortize evidence cost. No new persistent index or universal dependency graph.

Oracle: unchanged IWork and IUnrelated in Provider, Consumer adds class Worker : IWork. Differential returns IWork candidate anchored at Worker base-list, not IUnrelated. Editing Worker method body without changing relationship does not automatically admit IWork. Removing IWork from base-list may admit surviving IWork if the relationship can be resolved; mark deletion cause. Two projects declaring same display name must not conflate. An unresolved external/dynamic relationship is partial evidence, not speculative admission.

## 4. Concrete retirement inventory

Source-confirmed starting points; inspect references before deletion. Remove AuditEngine.cs and its CLI commands/models; GateLocalReview.cs, SharedModernizationBudget.cs, modernization population files, ModernizationReviewRuleModules.cs, ModernizationSourceExceptions.cs, RoslynCodeStyleAnalyzers.cs, ProfileManager.cs, MSBuildEvaluation.cs and profile rule modules when unused. Remove HygieneFormatting.cs and Autoformat.Core project reference if only obsolete delegation remains. Remove repository default-base/merge-base/staged-identity APIs and CLI workflow/checkpoint/baseline branches no longer used. HygieneEngine.cs currently mixes records, scan orchestration, state and helpers: keep only useful finding/candidate creation and render-neutral records; extract small result types if simpler. Remove RunSnapshot, acceptance/expand/handoff revalidation, ticket/fingerprint persistence and sampling branches from RuleExecution/SemanticReviewMechanics; retain candidate construction, useful evidence and rule questions. Inspect source before deleting RewriteResult.cs/SdkProjectDetection.cs or Features package; keep any surviving actual dependency. Core csproj explicitly copies CodeStyle analyzer DLLs and references Microsoft.Bcl.AsyncInterfaces 9.0.0 solely for host workaround; remove if no surviving use. Keep Workspaces/MSBuild/Build.Locator and ExecutionMetrics as needed. Do not touch active-tool project files or shared implementations merely because Hygiene used them.

Tests: delete obsolete lifecycle/profile/audit/modernization assertions, not entire mixed classes without checking retained guarantees. M0005EvidenceTests contains documentation semantics worth migrating; M0025 architecture/behavior/test/documentation tests cover retained predicates, partials and evidence; preserve their useful cases. GitInteropTests and SdkInteropTests supply boundary fixtures; ScriptedRepository can shrink to typed delta input. Remove gate-ticket tests except meaningful replacement composed scan assertions. Explicit old exhaustive-audit stress test no longer tests a supported contract; delete or replace only if useful scale evidence, not mandatory permanent stress.

## 5. In-memory Roslyn testing seed

Use real compiler reference assemblies already cached in ControlledReferences; existing ControlledProjectGraph builds AdhocWorkspace with real files. Refactor its input so source text can be supplied directly, without writing project/source files. Keep actual file paths as logical paths for path-based rules; only filesystem boundary tests write them. Example complete workspace construction pattern (adapt project options to existing fixture):
```csharp
using var workspace = new AdhocWorkspace();
ProjectId projectId = ProjectId.CreateNewId();
Solution solution = workspace.CurrentSolution
    .AddProject(projectId, "Fixture", "Fixture", LanguageNames.CSharp)
    .WithProjectCompilationOptions(projectId,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
    .WithProjectParseOptions(projectId,
        new CSharpParseOptions(LanguageVersion.Preview))
    .AddMetadataReferences(projectId, references);
DocumentId documentId = DocumentId.CreateNewId(projectId);
solution = solution.AddDocument(documentId, "Fixture.cs",
    SourceText.From(source), filePath: Path.Combine(logicalRoot, "Fixture.cs"));
if (!workspace.TryApplyChanges(solution))
    throw new InvalidOperationException("Fixture workspace rejected solution.");
Project project = workspace.CurrentSolution.GetProject(projectId)!;
Document document = project.GetDocument(documentId)!;
Compilation compilation = (await project.GetCompilationAsync())!;
```
references is the existing immutable reference list, source/logicalRoot supplied by fixture. For related projects add explicit ProjectReference; for before text parse with same options, not a second compilation unless a specific test requires it. Feed the actual production RuleContext/IRuleModule (adapt existing ProjectAcquisition seam), not a duplicate implementation. One owning session/context for seven architecture rules over the same immutable snapshot; separate context when change facts or mutable state differ. Use independent expected rule ID + symbol/path/anchor assertions, not expected counts alone. Example test pattern: full check on fixture above expects exactly three symbol names; differential with independently supplied one-line old/new hunk expects no summary findings; signature variant expects only Work. Run both against same current workspace where possible. The seed shows construction, not a compiled drop-in test API; actual fixture wiring is implementation work.

## 6. Output and performance procedure

Recommended JSON shape (field names adaptable):
```json
{
  "mode": "differential",
  "baseCommit": "resolved-commit-id",
  "complete": true,
  "findings": [{"ruleId":"docs.summary.required","path":"src/C.cs","line":12,"symbol":"C.Work","message":"Missing summary"}],
  "candidates": [{"ruleId":"behavior.error.contract","path":"src/C.cs","line":30,"symbol":"C.Run","question":"Can a failure be misrepresented?","signal":"catch","localityReason":"changed failure path","relatedAnchors":[],"contextStatus":"complete"}]
}
```
No run ticket, historical acceptance or hidden remainder. Text output concise, evidence bounded per candidate; distinguish incomplete analysis from partial contextual evidence.

Measurements: on actual Windows executor, before edits record commit, SDK, configuration, selected tests, concurrency default and elapsed wrapper time for one eng/hygiene/validate.ps1 -Category Unit run. Retain runner totals and elapsed outputs, use Stopwatch around wrapper for build-inclusive duration. Use existing --metrics option after checking actual CLI help; inspect existing ExecutionMetrics spans for external process count and elapsed. Build once for representative scan measurements; invoke built CLI directly (not raw test commands), against disposable repository with valid old prerequisites if feasible. Capture full and differential over same fixture, and differential with 1 versus many changed files for Git counts. No giant benchmark or repeated cold/warm campaign. If old scanner cannot run, record error and historical evidence, not invented baseline. For final code use same machine/configuration and comparable inputs, record mode/rule counts and candidate counts; old full semantics differ (sampling/profile), so wall-time comparison is descriptive, not speedup of identical work. For a representative rule test compare setup, evaluation, disposal with lightweight temporary Stopwatch probes; remove probes unless existing metrics naturally support them. Do not sum overlapping parallel test durations as wall time. Record results in completion note or one concise research evidence file. Use final Unit/Interop/Gate wrapper runs as acceptance; don't rerun identical successful validation just for timing.

## 7. Review focus

The most likely incorrect implementations are path-only filtering, central changed-line filtering, union of index/worktree diffs rather than exact net state, zero-width deletion attributed to adjacent member, global relationship traversal per candidate, cross-project same-name collisions, silent unprojected source omissions, and tests asserting only counts. Use the contrasting oracles above and existing retained predicate tests. Technical seeds are replaceable; the primary milestone's seven obligation IDs remain unchanged.
