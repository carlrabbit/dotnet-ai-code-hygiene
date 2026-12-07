# Milestone — Razor formatting foundation

**ID:** M0044-razor-formatting-foundation
**State:** ready
**Type:** feature
**Baseline:** main `1ca4f1141c0560f52a57449cc9bb9056ae685082` (M0042, M0043 and M0045 merged), Guide 1.2.0, base + cli-tool, AI-executed on established Windows 11 / PowerShell 7 executor. Implementation continues on this planning branch from the exact accepted handoff commit.
**Coordination:** M0043 / PR #72 merged while M0044 planning was finalized; its setup/deployment, AgentTrace and provider extension changes are baseline authority. M0044 does not modify those contracts. Preserve M0043 and M0045 accepted index entries.

## Goal and target capability

Standalone Autoformat applies a fixed opinionated, source-preserving Razor layout policy to Blazor .razor sources, including imports, alongside existing C# and opt-in Biome. Both format and normalize apply identical Razor layout; default command still means normalize. The reusable syntax/protection foundation is an investment for later organizer work, not an organizer implementation. Owner decisions: no extraction, structural whitespace variant B (possible render-visible differences between ordinary sibling elements deliberately allowed), layout-only embedded C#, same consumer SDK selection as C# CLI processes, one rediscovery on dependency failure, shared lifecycle C# → Razor → Biome, skip malformed files, reject disabled whitespace optimization.

## Architecture and invariants

### Selection and reporting

- Built-in, no init/adoption or per-rule switches. Case-insensitive .razor including _Imports.razor; .cshtml unsupported; companions are separate normal C#/Biome selections, never automatically added. No required .editorconfig for Razor-only; no C# project evaluation, MSBuildLocator registration, restore, dotnet format or Biome tool resolution solely because Razor was selected. Preserve existing behavior for actual C# and adopted Biome work; do not change existing init, no-restore, check/changed exclusions or Hygiene C#-only delegation (dirty-worktree allowance).
- Use tracked regular Git entries (100644/100755) for Razor, including explicit file selection. Reuse the tracked enumeration/select logic in BiomePipeline.Inventory/Select by extracting the shared regular-file inventory and selection mechanics, keeping language-specific eligibility separate; one Git inventory per invocation when either tracked language requires it. Preserve Git spelling, stable ordinal ordering, case-insensitive Windows lookup, whole directory segments and deduplication; case-colliding selected names fail before writes. Explicit untracked/ignored or excluded .razor: notice and no work (ordinary dirty checkpoint still applies if other work exists); missing explicit path and outside-root path retain existing refusal. Implicit/folder skip pruned .git/bin/obj/node_modules segments, symlinks/submodule gitlinks, reparse descendants, generated names ending .g.razor/.generated.razor and files marked auto-generated in leading comments. Explicit reparse paths fail as currently; do not follow links for import context either. Use existing root-relative path semantics. No broadening Biome's fixed exclusions. Case-colliding or unsafe context paths fail closed.
- Distinguish candidates, eligible work, and skipped files. Malformed/unsupported-file skips have a deterministic relative-path notice with reason and line/column if available; unchanged bytes, no count or executed phase claim for skipped files. Valid files with no edits remain eligible/unchanged. A selection of only skipped files has no executed phase, no restore and no source mutation; dependency/parser discovery may have been required to establish eligibility. Result targetCount/selectedPaths and changedCount/changedPaths use the union of eligible sources (not import context or skipped sources); notices disclose all skips. Phase identifier razor-layout, same for both commands, no Razor modernization IDs or fictitious selected rule IDs. Existing CLI success JSON schema and text/exit behavior remain; use existing notices and errors. Policy/adapter/internal errors exit 2 via existing CLI path, stderr actionable, no success JSON. No new public mode or result schema.

### SDK and parser host (binding design)

Use the actual consumer CLI SDK context, not Workbench's source global.json or latest installed SDK. Existing CSharpPipeline.RunPhase/RestoreProcess invoke dotnet from repository root; RoslynWorkspaceRegistration.RegisterDefaults is a separate in-process concern and need not be forced to match. Do not change either.

- If Razor candidate set nonempty, use existing ObservedProcess/ExecutionScope infrastructure to invoke dotnet --info once from repository root, no shell; set DOTNET_CLI_UI_LANGUAGE=en-US and DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false for child process only (avoid first-run PATH pollution). Parse the selected SDK section's Version and Runtime Environment's unique Base Path (trim surrounding whitespace, retain embedded spaces; do not infer from installed SDK listing or PATH directory), require success, absolute existing SDK directory and expected compiler/dependency files. Validate selected version/path agreement where directory uses version name; support the SDK family by capability validation, not arbitrary fallback or unverified promised versions. M0045 environment.txt has the actual English output shape; source-reviewed resolver, not executed in planner. No scratch MSBuild project needed for discovery. If output shape/path or load/API contract fails, discard failed candidate/host and repeat discovery + initialization once with identical context, then error with selected SDK identity and both failure reasons; no loop, alternate SDK, package download/install, persistent settings, PATH changes or host provisioning. Retry only discovery/initialization, not source parsing. No SDK lookup when no Razor candidates.
- SDK path: Sdks/Microsoft.NET.Sdk.Razor/source-generators/Microsoft.CodeAnalysis.Razor.Compiler.dll and required Razor Utilities Shared; SDK Roslyn from Roslyn/bincore. Use one isolated AssemblyLoadContext per successful invocation; permit fresh isolated candidate on retry (collectible/disposable where practicable, never reuse failed state; do not claim synchronous unloading). Resolve SDK private dependencies from these known directories, including Microsoft.CodeAnalysis and Microsoft.CodeAnalysis.CSharp from SDK; never satisfy SDK Roslyn from default context. Share normal framework assemblies only; unknown private dependencies fail with identity. No cross-context Razor/Roslyn types outside adapter; Workbench's existing Roslyn 5.0.0 remains default. No bundling SDK binaries, NuGet compiler or licensing assumption.
- M0045 retained working seed: docs/research/experiments/M0045/probe/src/Host.cs, Checks.cs and Fixtures.cs (reference only; actual execution evidence in docs/research/M0045-razor-parser-feasibility.md). In observed SDK 11.0.100 compiler 11.1.0.0, public RazorProjectEngine.Create(RazorConfiguration.Default, RazorProjectFileSystem.Create(root)), private ComputeParserOptions(RazorFileKind.Component, null), public RazorSourceDocument.Create(text,fileName), RazorSyntaxTree.Parse(source,options,CancellationToken), Root, Kind/Position/Width/IsMissing/ContainsDiagnostics/ChildNodesAndTokens/AsNode/AsToken and token ToString. Cache reflection members by concrete runtime type/signature once, bind engine/parser options once and reuse; no repeated GetMethod/GetProperty per node, no full subtree ToString or copying source at each node, no per-file load context or engine. Initialization sentinel parses representative component directive, nested element and C# transition; independently check directive kinds, parent/child order, token text coverage and span bounds, no diagnostics, actual loaded SDK Roslyn identity. Use configured Component syntax options for layout and directive scanning in _Imports.razor (syntax-only, no semantic import lowering); do not use bare Legacy default. If a necessary API differs, resolve within this same adapter only if equivalent full-fidelity contract can be demonstrated by the real fixture; otherwise fail explicitly, not handwritten grammar. Default observed UseRoslynTokenizer=false is the tested configuration; do not invent a tokenizer migration.
- Projection: immutable document with original UTF-16 text, ordered flat nodes/tokens, parent index/child range or equivalent ordered links, kind, half-open span, missing/diagnostic flags, diagnostics and source identity. One traversal; validate root coverage, monotone leaf token spans, exact actual nonmissing positive-width token text == original source slice and concatenation == input, children contained/ordered; zero-width markers not editable. Unknown node kinds retained, never silently mapped to markup. A known parse diagnostic/missing token is source ineligibility; if projection cannot faithfully represent input for an otherwise clean parse, adapter/internal failure. For malformed source with explicit recovery diagnostics, skip rather than format across recovery boundaries. Reusable parse options/adapter; simple serial processing acceptable initially, bounded parallel only if isolation/thread safety and deterministic output demonstrated. Avoid O(n²) parent scans and subtree strings in product; source spans and indexed relationships suffice. Use existing metrics for discovery/initialization/parse/layout/verification/publication counts and timings; no new performance gate.

### Whitespace policy, eligibility and protection

- Binding policy: any valid parsed @preservewhitespace true in a selected .razor file or its applicable ancestor _Imports.razor files is a blocking policy error before *any* language writes/restores, even if a descendant/component says false. Explicit false and absence allowed. Do not alter/remove the directive. Report relative directive file, 1-based line/column and instruction to remove/change it deliberately, plus affected selected file for inherited cases; deduplicate same offending directive across selections. Parse directive nodes/token text, not regex search of entire source, so comments, strings and escaped text are not false positives. A valid recognized true still blocks even if unrelated source elsewhere is malformed. A malformed directive is handled as malformed source, not guessed; unknown/ambiguous import syntax that prevents reliable directive checking skips dependent selected files with notice, not silently formats them. If applicable import is inaccessible or traverses reparse point, fail preflight rather than assume it absent. Find ancestors from selected file's directory up to Git root, including root, inspect existing _Imports.razor, cache each context once, use case-insensitive Windows path semantics; read unselected context only, no global audit. Do not attempt project-specific linked imports, semantic lowering or CSS analysis. Preserve context bytes across restore/other phases, including Git-hidden changes. Selected imports themselves format only if eligible; if also context, their approved Razor output becomes the expected bytes after Razor phase.
- Skip entire malformed file (parser error diagnostic, missing required syntax token, or clearly incomplete/unmatched paired structure). M0045 proves <DocumentEditor><span> gives no diagnostics: check start/end tag pairing, named component case-sensitive, ordinary HTML lowercase names case-insensitive for matching; lowercase HTML void set area/base/br/col/embed/hr/img/input/link/meta/param/source/track/wbr may omit end tags; self-closing tags are valid. Do not mistake <Input> for lowercase void <input>. Optional HTML end-tag shorthand and unrecognized ambiguous structural cases may be skipped with reason, not repaired or guessed. If a reliable unsupported island can be isolated, leave it unchanged and format independent eligible regions. If not, skip file. Distinguish source ineligibility from internal exceptions, coverage failure in clean source or failed post-edit validation (command failure). Malformed skips never retry SDK discovery.
- Protected spans: all attribute values (including unquoted/minimized/escaped, event expressions and splats) and ordering, literal markup text, comments (Razor, HTML, C#), C# literal tokens and complete interpolated/raw-string regions, unrecognized islands. A markup parent's direct children containing non-whitespace literal text or rendered expression interleaved with elements/comments are mixed content: preserve all original body bytes except safe tag-internal layout (including descendants); do not insert/delete whitespace between children or between delimiters and body. Text-only and expression-only bodies also retain original adjacency. Protect pre/textarea/script/style body verbatim including boundary whitespace; do not pass their contents to Biome or Roslyn. Preserve @: single-line markup and <text> explicit literal islands verbatim unless a proven outside boundary is edited. Comments may acquire indentation outside their span in ordinary structural blocks, never rewrite content or move their relative order. No broad semantic equivalence promise: variant B explicitly permits different whitespace between ordinary structural siblings; no other semantic rewrite authorized.
- Decode losslessly (strict UTF-8 with/without BOM and BOM-marked UTF-16 LE/BE; preserve encoding/BOM; round-trip original bytes before permitting edits; unsupported/invalid encoding skip notice). Preserve existing newline sequences in untouched/protected spans. Insert line breaks using first existing newline sequence (LF if absent), four spaces, no global newline/trim pass. No automatic EOF newline change for text/protected source. Preserve existing paired vs self-closing form and token spelling.

### Fixed markup/directive/control-flow layout

Plan ordered, disjoint source-span replacements; do not regenerate whole document. One edit owner per gap; no overlap between Razor indentation, tag internals and embedded C#. Use a structural walk (explicit stack or equivalent) over projection with parent and sibling context. Calculate depth from markup/control bodies, not existing indentation. For ordinary element-only bodies and top-level structural sibling groups, separate opening/closing and each structural child onto its own line at depth; empty paired tags without content become <div></div>, no conversion. Existing literal whitespace-only bodies may be kept conservatively when ambiguous; protected mixed/opaque content wins. Existing blank lines between independent top-level directives/control blocks may be reduced to one, never insert a blank line within protected content; one blank line between top-level directive group and ordinary structural markup/control flow when both exist. Preserve directive order and contents; canonical single space after recognized directive name before its nonempty argument, only where token boundary is known; no sorting, additions/removals or directive-body semantic changes. Align directives to structural indentation at known line-leading position; preserve unsupported directive bodies.
- Opening tags up to two attributes on one line unless opening tag plus indentation exceeds 120 UTF-16 columns; then multiline. More than two attributes always multiline, one attribute per line indented one extra level, closing > or /> on last attribute line; one space before />, none before >. No attributes: <Component />. Preserve attribute name spelling, order, quoting, value bytes and existing paired/self-closing form; canonical one space between attributes and no whitespace around = only when parser proves the gap belongs to tag syntax, not to values or Razor expression. Multiline indivisible attribute values are opaque, not reflowed; when incompatible with layout, keep value bytes and leave necessary local boundary unchanged. Width soft; no splitting literals. Close tags at opening depth, no internal whitespace before > where eligible. Do not invent tag names/repair syntax.
- Control-flow @if/else if/else, foreach/for/while, switch and try/catch/finally (only trustworthy structural nodes) use Allman braces and four-space indentation. Align associated else/catch/finally with their owning header, no new @ transition; nested markup follows one deeper level. If a boundary is ambiguous, keep that whole control region unchanged, not a guessed brace scanner. Do not move @: or inline @{} render-producing islands across lines without a proven structural boundary. Use source boundaries from actual parser. No general C# layout policy changes.

### Embedded C# layout-only

Use existing Workbench Roslyn (not SDK type objects) in memory, no semantic model, MSBuild or compilation requirement. Preserve non-trivia token kind/text/order and all comment/literal/structured directive trivia content; no modernization/var-style, using changes, brace insertion or extraction. For C#-only @code/@functions member bodies use a synthetic class wrapper, for complete C#-only @{...} statement bodies use synthetic method wrapper, explicit @(...) and fully isolated header expressions use parsed expression or synthetic statement/header (e.g. if (condition) { } with artificial empty body); never pass interleaved Razor markup as C#. Use actual source span anchors from Razor; parse wrapper with Roslyn at supported language version, require no syntax errors/missing tokens in fragment and stable token sequence, format using Roslyn whitespace layout (four spaces, Allman, selected newline), extract only the anchored fragment with wrapper indentation removed and structural base indentation applied. Verify wrapper tokens outside fragment untouched; use token indices/spans rather than searching arbitrary synthetic delimiter text. No wrappers escape into source. Protect entire multiline/raw/interpolated literal region and comments; if Roslyn whitespace changes protected content or wrapper extraction ambiguous, keep fragment unchanged with targeted notice, rather than approximating. Attribute value contents and implicit rendered text expressions remain unchanged; explicit expressions in mixed/opaque protected bodies stay unchanged. For mixed control statements format only isolated complete header/clause and brace gaps; do not assemble fictitious method from arbitrary markup and then copy it back. Implementation may use Formatter.Format with AdhocWorkspace or syntax whitespace APIs; choose by exact fixture outcomes and token/trivia preservation, not aesthetics or semantic rewrites. No separate SDK process for fragments. Bound optional trials to these equivalent mechanisms; if a supported core example cannot be realized, return evidence rather than quietly narrowing scope.

### Concrete independent layout oracles

For the following code fences, input/output are exact LF text including final newline; test CRLF and BOM variants without normalization of protected content. Use real parser; expected outputs are not generated by formatter. Additional cases derive from these contracts, not from recording whatever implementation emits.

**A — structural siblings, attributes, and markup nesting**

Before:
```razor
<div class="editor"><Toolbar><SaveButton/><CancelButton /></Toolbar><DocumentEditor Document="document" IsReadOnly="isReadOnly" OnChanged="HandleChangeAsync"/></div>
```
After:
```razor
<div class="editor">
    <Toolbar>
        <SaveButton />
        <CancelButton />
    </Toolbar>
    <DocumentEditor
        Document="document"
        IsReadOnly="isReadOnly"
        OnChanged="HandleChangeAsync" />
</div>
```

**B — directives, control flow, embedded C# header and generic syntax**

Before:
```razor
@using  System.Collections.Generic
@typeparam TItem
@if (CanDisplay<TItem>()&&showEditor){
<DocumentEditor Item="item" />
}else{
<span>Loading...</span>
}
```
After:
```razor
@using System.Collections.Generic
@typeparam TItem

@if (CanDisplay<TItem>() && showEditor)
{
    <DocumentEditor Item="item" />
}
else
{
    <span>Loading...</span>
}
```

**C — C# members, layout not modernization**

Before:
```razor
@code {
private int Count;
private void Increment(){var value=Count+1;Count=value;}
}
```
After:
```razor
@code
{
    private int Count;
    private void Increment()
    {
        var value = Count + 1;
        Count = value;
    }
}
```

Retain var and method block, no insertion of extra readability blank lines inside members is required. This is Roslyn whitespace-only, not the CSharpCanonicalizer/CSharpLayoutEngine modernization portfolio.

**D — protected contrasts and void/paired forms**

Before:
```razor
<div><input /><Component></Component><First/><Second/></div>
<p>Hello <strong  class="name">@Name</strong>!  @@literal</p>
<pre>first
  second</pre>
```
After:
```razor
<div>
    <input />
    <Component></Component>
    <First />
    <Second />
</div>
<p>Hello <strong class="name">@Name</strong>!  @@literal</p>
<pre>first
  second</pre>
```

**E — policy/skip cases**: root _Imports.razor contains @preservewhitespace true; selected nested component has @preservewhitespace false. Error refers to root import; no C#/Razor/Biome/restore writes, even if import was not selected. Replace root directive with false and put text '@preservewhitespace true' in Razor comment and C# string (not actual directives): allowed. Selected malformed <DocumentEditor><span> and <div>@(GetValue(</div> stay byte-identical with notices; adjacent valid A formats. A sibling directory outside selection containing true is not scanned. Case-sensitive <Input> with no end tag skips, lowercase <input> accepted. Add long two-attribute tag (>120 columns including indentation), @key, @attributes and event lambda; exact expected output wraps attributes without changing contents/order. Include raw-string fake tags/braces, HTML and Razor comment, explicit @: and <text>, script/style/textarea bodies, Unicode surrogate pair and CRLF from M0045 fixtures as protected oracle, independent literal byte slices. Use valid fixtures without true for layout; retain M0045 true fixture for policy detection. 

### Edit planning, verification and publication

Before any formatter writes (after shared snapshot/checkpoint), parse selected Razor and read/parse applicable import snapshots, check strict policy, classify skips and compute all eligible Razor results from original snapshot. No publication while computing. If all malformed/unsupported, no Razor phase or claim; if C#/Biome eligible, continue. May split preflight initialization before snapshot and document analysis after snapshot; do not parse inconsistent versions or reacquire target project. Fail internal computation/verification before restore/mutation where possible. If source changed externally between snapshot/preflight and phase publication, common byte guards reject.
- Build edits in original offsets with explicit owner (structural gap, tag syntax gap, directive, embedded C# fragment). Reject overlap, out-of-bounds, crossing protected spans, unknown ownership, deletion of non-whitespace outside independently Roslyn-verified fragment; apply descending offsets or single forward splice. No edit to attribute content/literal/comment bytes. Verify resulting text independently: lossless reparse with same adapter, no newly introduced diagnostics/missing required tags, same ordered structural events (element/open-close/self-close kind/name, attributes name/value/order, directive/control kind and nonlayout content, protected islands); compare original and new non-whitespace syntax/token content with allowed structural whitespace gaps explicitly accounted for, not a naive all-whitespace-stripped string comparison. Map protected spans through edits and assert exact original substring; C# fragments use independent Roslyn tokens and comment/literal checks. Whitespace-only parser nodes may appear/disappear; don't demand identical raw node counts. Protected mixed text and raw bodies use byte/text equality, not merely successful build. Only authorized structural whitespace differences permitted; no full render-equivalence or fixed-point pipeline gate. Identical original input/options yields deterministic proposed bytes.
- Coordinator owns publication boundary: verified changed bytes written only during razor-layout, in deterministic relative-path order via existing AutoformatGit.WriteSource or equivalent existing write mechanism; no writes for unchanged bytes, no new files, no rollback. If a write/phase fails, stop later phases and leave edits inspectable under existing recovery contract. Precompute at most one result per eligible file, do not repeat formatter to converge. Use source spans, not regex full-document pretty printing.

### Shared coordinator (concrete integration, not wrapper proliferation)

Refactor existing PreparedRun/PrepareStandalone/RunPrepared in AutoformatCoordinator, not a parallel orchestration. Keep explicit concrete pipeline prep and order. The existing C# absolute-path APIs may receive a mapped view; don't change C# algorithms to fit Razor. Replace pairwise csharpBytes/biomeBytes, VerifyPendingBiomeSources and afterCsharp capture/verify duplication with one coordinator-local snapshot ledger keyed by canonical repository-relative path (case-insensitive lookup, ordinal report order). Store original bytes, current expected bytes, owning phase or read-only context; malformed/unsupported skipped sources retain original expectation, not mutable ownership. Dedupe context path selected for Razor. Reuse actual AutoformatGit tracked fingerprint/HEAD/index inspection; no extra framework or compatibility wrappers.

Concrete control-flow seed (pseudocode; not compiled code):
```text
classify explicit/implicit; discover language targets; prepare required tools
snapshot candidate union plus read-only applicable imports
perform shared checkpoint and baseline for actual mutable run
Razor policy + eligibility + plan/verify from snapshot (before restore or writes)
build ordered eligible owner sets [CSharp, Razor, Biome]
if zero eligible: result with notices, no restore/phase
verify original source/context bytes and checkpoint before restore
if CSharp requires restore and not --no-restore:
    existing CSharp.Restore; verify checkpoint, tracked baseline (allowed = empty),
    original bytes of every selected/candidate/context path
for each nonempty concrete phase in CSharp → Razor → Biome order:
    verify all expected bytes before phase (pending/original, completed/output)
    execute only owner sources (Razor publishes verified plans)
    verify HEAD/index and tracked changes against baseline and cumulative eligible owner set
    compare every non-owner candidate/context path to expected (including earlier output)
    capture only owner output as new expected; stop on mismatch before later phase
finalize once from original eligible bytes vs final bytes; report union and ordered phases
```
Checkpoint may occur after read-only Razor analysis when only skipped targets remain, but the snapshots used by analysis must be the same original bytes guarded before mutation; preserve existing dirty checkpoint and fail-closed tracked inspection. Do not permit a skipped path to become allowed tracked changes. Pending/processed checks catch Git-invisible writes (assume-unchanged) even when tracked diff permits earlier phase changes. Check context imports not selected independently remain unchanged; selected eligible imports owned only by Razor. Existing restore checks include all selected bytes; existing per-language failure stops next language, no rollback/commit. No new C# workspace for Razor/Biome-only; no Biome dependency resolution for Razor/C# explicit files. Keep existing metrics workload selectedFiles exactly once for eligible union; count candidates/skips separately, phase elapsed times and process metrics without changing stdout/exit. One shared tracked regular-file enumeration for Razor/Biome when relevant; do not introduce a second C# filesystem inventory or expensive broad rescan. Existing C# selection, rule reporting, Biome adoption and native processed-count contract untouched.

## Scope and exclusions

In scope: full coherent first Razor layout capability, consumer-selected SDK parser host and source representation, strict whitespace policy, source eligibility, shared coordinator and tests/docs. Local disposable repositories only for mutation checks. Existing runtime remains .NET 11, Windows executor; no new dependency distribution, pinning, installations, PATH/config mutation, SDK update, .cshtml, C# or Biome policy change, semantic tag-helper/component binding, Razor modernization, code-behind/style/script extraction, organizer, new files from formatting, HTML/CSS/JS embedded formatting, global architecture cleanup, general plugin IR, CI/release work. Source structural whitespace consequences explicitly accepted; do not claim all rendered whitespace trimmed or all semantics unchanged.

## Acceptance and material obligations

- **AC-01:** Implement built-in tracked .razor selection (including _Imports.razor), explicit/folder/implicit routing, pruning, notices and project-free Razor-only execution; keep C#/Biome/Hygiene behavior.
- **AC-02:** Resolve the consumer-selected installed SDK lazily, initialize a reusable isolated compiler adapter with cached accessors and a compact full-fidelity projection, and implement one bounded rediscovery with fail-closed preflight.
- **AC-03:** Enforce the whitespace-optimization policy on selected files and applicable imports before any source mutation; report offending directive locations, skip malformed sources unchanged, preserve unsupported regions safely.
- **AC-04:** Implement canonical Razor markup/directive/control-flow layout with the specified source-span edit/protection rules and exact expected formatting, including variant B structural whitespace.
- **AC-05:** Implement layout-only formatting of eligible embedded C# regions with Roslyn, preserving tokens, literals/comments and unsupported fragments; verify proposed edits before publication.
- **AC-06:** Integrate Razor into the single C# → Razor → Biome coordinator lifecycle with common snapshot/restore and pending/completed/context byte guards, single result and truthful phase/workload/metrics reporting.
- **DOC-01:** Update directly affected product authority, CLI help, embedded skill and README/engineering guidance for the new capability, limits, diagnostic and unchanged modes; reconcile milestone/index/ledger and completion evidence.

## Execution obligation ledger

**Ledger:** `.execution/M0044-razor-formatting-foundation.md`. Keep each seeded ID current; all effective obligations done before COMPLETE. No separate evidence registry.

## Validation

Use repository scripts only. Focused test classes may be named RazorFormattingTests and RazorIntegrationTests (new), AutoformatLifecycleTests and existing CorrectionContractTests/AutoformatContractTests/CanonicalizerTests; preserve existing tests' guarantees, migrate internal seam/callers cleanly rather than compatibility wrappers. Choose a small focused fixture suite:
- Real SDK host test on established Windows executor with selected consumer SDK (disposable Git root/global.json copied from checkout; also invoke from nested cwd); assert actual selected Base Path/version, two load contexts and default Roslyn before/after, full-fidelity fixture A/B and M0045 contrasts, actual adapter uses component config and one initialization across files. The real parser is mandatory for layout examples; not a fake syntax projection. Confirm English --info extraction with actual process and simulated output path with spaces, missing/ambiguous Base Path, first resolution/init failure then success, double failure exactly two calls and no mutation. Do not test universal SDK grammar. One real built-source CLI Razor-only fixture (no csproj, .editorconfig or Biome; Git commit before each run), invoke format and normalize against reset original identical inputs, expect exact A–D bytes, JSON paths/counts/razor-layout, no restore/project/SDK formatter/Biome, no duplicate discovery; metrics enabled once and disabled parity. Use same real fixture for policy/skip contrasts where cheap; avoid repeated process launches per layout rule. A single real SDK parsing session plus representative composed CLI path sufficient; no installed package qualification.
- In-process layout tests use actual adapter or controlled parser input for individual edit-planner mechanics only, with independent literal expected outputs; assert A–D, additional E contrasts, width threshold, directives, protected spans, valid zero-change, malformed and unsupported cases, invalid encoding, CRLF/BOM/Unicode, no extra tokens. Deliberately inject overlapping edit / invalid output and verify rejection/no publication; test raw string/comment and attribute values exact, not strip-all-whitespace comparison. Verify two fresh same-input plans equal, not a repeated normalization fixed-point requirement.
- Coordinator tests use existing controlled C# and Biome seams and real Git/small disposable sources; use concrete Razor phase seam only to inject faults/observe order, not to establish formatter correctness. Mixed selection changed C# then Razor then Biome, union count once, ordered phases, correct Git spelling and no duplicate selection/snapshots; real Razor-only behavior above. Policy true in unselected ancestor with local false and a C# and adopted Biome selection: no restore or mutation/native call, exit 2/actionable location. Skipped Razor unchanged + valid sibling formatted; skip-only and unsupported .cshtml no work. Resolver fails twice before any writes; C#/Biome-only never discover Razor. Include mutation faults: restore writes pending Razor; C# writes pending Razor even Git-invisible; Razor writes completed C# or pending Biome; Biome writes completed Razor even Git-invisible; context import not owned by current phase changed; outside tracked path, HEAD/index and dirty-checkpoint refusals preserved. Verify later phase not invoked on failure, partial edits inspectable, skipped/context paths not included in allowed mutable set. Reuse existing representative C#/Biome tests, not one real subprocess per permutation.
- Completion: run `pwsh -NoProfile -File eng/autoformat/validate.ps1` for Autoformat aggregate (existing native Biome fixture if available; M0042 evidence reused for unchanged native behavior, controlled tests mandatory, report any native fixture not run; do not install on host). Run `pwsh -NoProfile -File eng/hygiene/validate.ps1 -Category Unit` for C# delegation regression. Focused development via `-Class` on above scripts. Record actual checks/counts, selected SDK identity, elapsed scope and limitations; no hard performance threshold. If no required real Razor integration can run, BLOCKED (not mock replacement). No full root aggregate/release, no mandatory actual consumer repo modifications, no new test category migration. 

**Feasibility:** Checked by accepted M0045 on actual Windows 11 executor: SDK 11.0.100, real compiler/private syntax access, coexistence with existing Roslyn packages, 42/42 and 45/45, dotnet --info English output and MSBuild evaluated path. Checked source/test/CLI entrypoints and established PowerShell scripts on planning revision; M0042 recorded aggregate and Hygiene Unit results. Documented Git, .NET 11, PowerShell and routine restore authority. Planner has no dotnet runtime; new resolver parsing, production accessor caching, wrappers, and exact layout examples are source-reviewed design, not executed. Routine executor preflight: run dotnet --info in checkout and disposable fixture, confirm selected SDK matches or passes sentinel; if incompatible, bounded rediscovery then report blocker with actual identities (no provisioning). No specific stronger implementation model configured; detailed algorithm, working investigation reference, exact oracles and lifecycle seed supplied for disconnected baseline executor. Other SDK versions/OSs and tokenizer variants unproven, not promised. No extra registered planning extension/session operations under pinned profile; M0043 updates the provider extension for consumers, not a registered extension of this repository. The newly merged source changes do not touch Autoformat/Hygiene; existing validation and parser evidence remain relevant. 

**Important risks:** wrong SDK selection in nested cwd, dependency bleed, reflection drift, syntax recovery mistaken for valid markup, invisible whitespace/literal change, policy violation missed by textual scan, skipped/context mutation, pairwise phase duplication or false work/reporting. The checks above discriminate these; no blanket semantic-equivalence or always-build guarantee where structural whitespace difference is intended. 

**Deferred to release:** packaged/installed tool startup and actual distribution/consumer qualification, broader SDK/platform compatibility, real-repo performance and field testing. No SDK binary redistribution; licensing not assumed. No release authorization.

## Documentation and other obligations

Read AGENTS.md, docs/specs/REWRITES.md, docs/ARCHITECTURE.md, docs/ENGINEERING.md and directly affected CLI/skill/source/test code. The milestone governs the explicitly changed target behavior where current documentation describes M0042; preserve other authority. On delivery reconcile the actual product docs (REWRITES, ARCHITECTURE, README Autoformat section, ENGINEERING validation and embedded Autoformat skill/help; no broad doc sync), including phase names, no opt-in, policy errors vs skips, selection, SDK dependency/limitations, no project load for Razor-only, format/normalize identity, permitted ordinary sibling whitespace effects, and unchanged Hygiene. Existing historical milestone/research remains evidence. Preserve merged M0043 setup/deployment and AgentTrace contracts. Run eng/validate-readme.ps1 after updating help/README/skill as appropriate; update docs/MILESTONES.md entry and completion note; no merge/release.

## Completion note

Pending implementation. Report COMPLETE or BLOCKED truthfully, reconcile all seeded obligations and document actual checks and limitations. No formal human gate or additional release qualification.
