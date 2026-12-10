# Milestone — Hygiene scanner redesign and performance simplification

**ID:** M0052-hygiene-scanner-redesign
**State:** corrections required — C3 ready (2026-12-10)
**Type:** migration
**Planning baseline:** main 425f4c3c3a8d69b9270cee47b2542f9c90f98a95; pinned Guide 1.3.0, base + cli-tool; Windows 11 executor.

**Effective corrections:** [C1 — Correct differential locality and relationship analysis](M0052-hygiene-scanner-redesign-C1.md) and [C2 — Close residual locality and relationship identity defects](M0052-hygiene-scanner-redesign-C2.md). Read with this milestone and [C3 — Caller-index reuse and conservative deleted-file ownership](M0052-hygiene-scanner-redesign-C3.md). C3 defines the final outstanding work and the owner-accepted analytical limitations.

## Implementation responsibility

You own delivery of this milestone as the detached implementer. This document contains the owner-approved intent and planning context; no live planner or guide reading is needed. Investigate, experiment and adapt technical recommendations where evidence supports better approaches. Do not independently expand product policy, rule portfolio or operational scope. Continue useful work if one part is blocked; report actual material decisions requiring owner input. Maintain the seeded ledger. Do not merge, publish, deploy or alter persistent host configuration.

## Goal and target capability

The owner approved full and exact-commit differential scanning, per-rule locality, statelessness, no sampling, read-only operation and portfolio reassessment on 2026-12-10. Hygiene becomes a focused C# scanner rather than a review workflow manager. Preserve the carefully bounded context of agentic implementation; unchanged unrelated code is not an implementation obligation. Reduce total scanner and test feedback cost by deleting redundant machinery before optimizing what remains. Hygiene remains outside active distribution and routine aggregate validation.

## Architecture and invariants

Read the [technical implementation seeds](M0052-hygiene-scanner-redesign-technical-seeds.md) before implementing. They supply source-grounded component mapping, concrete Git acquisition/parsing, old/current syntax attribution, three representative rule adaptations, in-memory Roslyn fixture construction, retirement inventory and measurement procedure. These are recommended technical approaches, not additional product restrictions. Adapt or replace them with evidence; the acceptance obligations below remain authoritative.

### Product surface

Recommended canonical CLI: `dotnet hygiene check [--base <commit>] [--rule <id> ...] [--output json]`; bare check is full, base compares exact resolved commit to current working source (including staged, unstaged and untracked eligible files). Resolve a local commit once; no merge-base inference, network access, historical scan lookup or fallback to full for invalid refs. A clean differential returns no candidates/findings; validate options and rule selection first. Rule selection is explicit, intersects configured enabled rules; unknown IDs and invalid combinations fail clearly. Keep discoverable `rules`, help, agent-facing skill/help and existing useful read-only metrics/output mechanisms where applicable. Keep whole-rule enable/disable via manually edited optional config; default all retained rules enabled except optional German policy (off by default for English and other repositories; explicit opt-in via config or explicit rule selection). Explicit German selection may opt in when not explicitly disabled. Document actual simple schema; no automatic migration or config writes. No source edits, baseline/profile bootstrap, formatter delegation, review acceptance, tickets, gate inference, sampling, audit workflows, persisted findings/ignore state or review history. Old files remain untouched and obsolete fields/files are not prerequisites; no compatibility facade. Remove corresponding dead code and tests. Existing output destinations explicitly requested by caller remain allowed under existing safe output policy; ordinary scans do not write consumer state. Report successful analysis separately from findings; errors/noncomplete project acquisition must not masquerade as clean success. No AI provider or automated verdict for semantic candidates.

### Shared acquisition and locality

Current RepositoryBoundary.ReadHunks runs one git diff per file; RepositorySession separately resolves changed paths, status and merge-base. Acquire one command-scoped change model, preferably one repository-wide zero-context patch plus raw metadata, untracked inventory and exact ref resolution. Include both old/new ranges, deletions (including zero-width hunks), additions, renames (delete/add treatment is acceptable and documented), staged+unstaged net changes and paths containing spaces/non-ASCII. No per-file or per-rule git diff launches. Full scan does not acquire a diff. Do not require old compilation or checkout; when necessary use old hunk/declaration information to associate removed syntax with surviving owners. A deletion alone has no current subject unless a surviving relevant owner/relationship is affected. No heuristic unrelated fallback. Do not treat generated, excluded or non-C# files as ordinary C# candidates; preserve existing source eligibility and project-aware semantics. Project/config changes can be relevant evidence where a rule explicitly covers them, not an automatic invitation to scan an entire project. Document known coverage limits, including indirect effects not mechanically attributable.

Retain command-scoped lazy workspace, compilation, semantic model and fact reuse in RepositorySession/RuleContext where useful. No persistent cache or index. Rule modules decide applicability using shared change facts and semantic context; avoid a universal locality DSL and centrally imposed changed-line filter. Full scan returns every eligible finding/candidate; differential returns every rule-applicable finding/candidate without budgets or background refill. Results stable for unchanged inputs; deterministic diagnostics separate from questions needing agent judgment. Related unchanged code may supply evidence, not an independent obligation. Changed participant anchors preferred; a surviving affected owner may anchor a deletion with explicit reason. No whole-file/class fallback merely because something changed. Full and differential share rule semantics except admission; existing findings in a genuinely affected rule subject may be reported, no requirement to prove novelty by running entire scanner twice. Preserve project-qualified identities, partial types, source paths and bounded truthful evidence (existing excerpt limits may remain, not candidate count limits); disclose incomplete evidence. No artificial model verdict tests.

### Portfolio decisions and locality contract

RuleCatalog currently registers two profile modules, three deterministic documentation modules, a modernization source-exception module, nine modernization review families and 17 general semantic modules. Remove both profile modules and their infrastructure: native project settings are consumer-owned, not Hygiene prerequisites. Remove all nine modernization families (var, expression body, collection expression, primary constructor, switch, conditional, object initializer, readonly field, inline declaration) and the associated modernization exception rule. Autoformat owns mechanical modernization and retained exceptions; no custom analyzer/code-fix host solely for redundant previews. Do not alter Autoformat or its exception behavior. Remove Hygiene-only dynamic CodeStyle analyzer/code-fix loader and unused dependencies, including tactical dependency workaround if no remaining usage. The M0049 hosting incident is a reason to eliminate the obsolete host, not build a replacement. Preserve supported Roslyn compiler/workspace APIs needed by retained rules.

Retain the following 20 rules; keep existing deterministic predicates, questions, legitimate cases and exclusions except necessary scope/output changes. These are planner-selected differential admission contracts, not algorithms. Full mode admits all eligible subjects. Where a detector cannot establish a relationship, report only direct relevant subjects and disclose missing context, not speculative unrelated candidates.

| Rule | Differential locality |
|---|---|
| docs.summary.required | Added declaration or changed API signature/accessibility/summary carrier; removed carrier on surviving subject. Body-only edits do not admit unrelated missing summary. Positional record property carrier is independent. |
| docs.xml.consistent | Changed XML documentation or declaration contract affecting referenced names/types/return shape; no unrelated body-only recheck. |
| docs.text.sentence | Added/modified explicit prose element, not unrelated declaration/body changes. |
| architecture.abstraction.necessity | Changed abstraction declaration/contract or concrete implementation relationship affecting that abstraction; changed side anchors evidence. |
| architecture.indirection.value | Changed forwarding/adapter/delegation behavior or directly changed relationship establishing that chain. |
| architecture.responsibility.cohesion | Changed type responsibility structure (members/state/ownership or responsibility-relevant behavior); aggregate partial parts within project, not unrelated types. |
| architecture.boundary.ownership | Changed cross-component call/reference or boundary contract directly affecting the relationship. |
| architecture.authority.uniqueness | Changed authority-bearing configuration/state/derivation or concrete source-of-truth relationship. |
| architecture.lifecycle.binding | Changed construction/registration/factory/lifetime or directly relevant resource/state binding. |
| architecture.mechanism.explicitness | Added/changed implicit mechanism or its directly affected dispatch/discovery contract. |
| behavior.error.contract | Changed failure-handling/conversion/fallback/retry path or relevant owning member behavior. |
| behavior.validation.boundary | Changed input entry/DTO/binding/nullability/validation contract or directly related enforcement. |
| behavior.state.consistency | Changed state transition, async/callback or mutable-state operation affecting that state owner. |
| behavior.resource.ownership | Changed acquisition/use/release/ownership or cancellation relationship. |
| tests.assertion.effectiveness | Changed test method's setup/action/assertions or observable outcome contract, not unrelated tests. |
| tests.change-contract.coverage | Changed production behavior/signature or changed test contract; related tests are evidence, not independent obligations. Missing mapping is partial evidence, not failure verdict. |
| tests.isolation.coupling | Changed test doubles/setup/seams or implementation-coupled assertions. |
| docs.summary.quality.review | Added/changed explicit summary prose or changed documented API contract affecting its accuracy. |
| docs.summary.language.german.review | Added/changed explicit summary prose only, when opted in. |
| comments.intent.review | Added/changed ordinary comment or directly associated code whose change can affect its meaning; no unrelated comment population. |

Preserve documentation rules' existing covered subjects and exclusions (including positional record semantics and direct inheritdoc), no new documentation completeness policy. Rule predicates may be simplified without changing intended candidate meaning. If concrete evidence suggests a retained rule is redundant or impractical, record it for planner review rather than silently dropping it. No new rules.

### Test economics and performance

M0047 accepted 152 Hygiene Unit tests, 92.2s wrapper (historical comparison, not controlled benchmark); repeated profile setup identified. Architecture tests call GetPopulation seven times, each creates a RepositorySession and workspace. Existing ControlledProjectGraph/ScriptedRepository and shared immutable SdkInterop fixture are useful starting points. Test rule predicates/locality with real Roslyn in-memory source/compilations/project graphs and explicit changes; reuse immutable references/fixtures and command-scoped contexts where valid. Real files only where contract requires them. Do not recreate Git/SDK/project files for ordinary rule behavior or duplicate setup per rule on same snapshot. Keep representative actual Git and SDK boundaries and a small composed CLI gate; retain distinct meaningful prior guarantees, delete tests exclusively for removed contracts. Avoid building a new generic test framework. No subjective AI labels.

Use existing execution metrics and temporary lightweight measurements rather than permanent profiling infrastructure. Before changes, capture one comparable Hygiene Unit baseline on actual executor and representative full/differential scans if existing CLI can run without disproportionate setup (record actual limitations; existing historical measurements available). After changes, measure same machine/configuration and representative inputs where comparable, noting changed rule/test portfolio. Separate build/discovery/runner costs, fixture setup/teardown, workspace/compilation, rules and Git invocation counts where practical. Compare focused rule feedback and full Unit wall; count external processes. No fixed wall-time target or repeated benchmarking campaign. Explain major residual costs and any regressions. Do not optimize unrelated shared runner or active tools; propose follow-up if needed.

## Scope and exclusions

In scope: Hygiene Core/CLI and tests, product-specific validation/docs, removal of obsolete dependencies, local disposable experiments. Out: release/install/publish, root solution or active tool registry reactivation, consumer migration, compatibility adapters, new rule families, broad documentation sync, persistent host changes, CI or shared tooling redesign. Preserve old user data and unrelated repository changes. No real consumer mutation.

## Acceptance and material obligations

- **AC-01:** Read-only full and exact-commit differential CLI with explicit rule selection, optional configuration, clear output/help and correct scope/error reporting; no baseline prerequisite.
- **AC-02:** Shared consolidated change acquisition with bounded Git process count independent of changed file count; correct real Git cases including deletion/rename and net staged/unstaged changes.
- **AC-03:** All 20 retained rules implement documented locality; all eligible results returned, unchanged unrelated subjects excluded; no sampling or persisted review lifecycle.
- **AC-04:** Remove obsolete profile, workflow, audit and modernization hosting code/dependencies, without altering Autoformat or deleting old consumer files.
- **AC-05:** Simplified rule test surface, focused deterministic locality coverage and minimal representative Git/SDK/CLI boundary tests; preserve distinct retained guarantees.
- **AC-06:** Baseline and final performance evidence with meaningful breakdown, process counts and explanation of remaining costs/limitations.
- **DOC-01:** Reconcile operative Hygiene specs, project guidance, architecture, engineering, dormant README/reference and agent help/skill with new contracts; retire contradictory sampling/profile/workflow docs or clearly mark historical; preserve historical research and milestone records. No broad sync.

## Execution obligation ledger

Ledger: .execution/M0052-hygiene-scanner-redesign.md. Update outstanding rows as work proceeds; evidence is not authority.

## Validation

Use eng/hygiene/validate.ps1 -Category Unit, Interop and Gate for final scoped validation, focused -Project/-Class/-Method during development. Run each final category once unless correction requires repetition. No Stress or root aggregate by default. Verify real Git fixture with divergent history (exact supplied commit not merge-base), staged/unstaged cancellation, untracked, delete-only, rename, path spaces/non-ASCII, invalid ref, clean delta and growing changed-file counts; assert observed process counts not just mocked expectations. Full scan no diff. For retained rules cover relevant changed vs unrelated old candidate; use shared compact fixtures where practical, distinguish member/body vs declaration/carrier and changed relationship vs unrelated same-file subject, deletion surviving owner, partial types/projects, generated exclusions. Cross-mode compare candidate IDs/anchors on same current snapshot; more than ten applicable semantic candidates must not be sampled. Verify deterministic vs candidate distinction, no state writes/formatting on real disposable CLI gate, old state ignored/preserved, fresh no-profile repo works, malformed inputs/noncomplete analysis not clean. Real SDK fixture verifies actual project references and semantic resolution without dynamic CodeStyle host. Use independent expected source/anchor assertions, not detector-derived oracle. Run existing README/whitespace checks if relevant.

Feasibility: configured AI implementer Windows 11, PowerShell, existing .NET 11 SDK/TUnit/Roslyn/Git and repository wrappers documented and used in M0047/M0049; planner checked source and wrapper, not current host execution. Routine preflight check existing SDK/tools and build; dependency restore allowed. If historical CLI cannot baseline due to obsolete host/profile, retain historical evidence and explain limitation; proceed with new scanner. No provisioning or package qualification. Supported compiler/workspace path already exists; removed CodeStyle preview host not needed. Risks: false locality from path-only admission, silent dropped candidates, exact-ref semantics, hidden project load failures, deleting tests of surviving contracts, misleading comparisons. Deferred release: fresh packaged consumer, cross-platform qualification, deployment; Hygiene stays dormant.

## Operational instructions

Use existing hook-first AgentTrace recording where installed/trusted; do not manually start/stop or duplicate hook events. Inspect actual session report before completion if available; disclose gaps/uncertain attribution, no new hooks or integration. If recorder unavailable report once and continue. Normalize changed C# only with installed Autoformat after clean committed checkpoint on authorized branch, inspect and repair in-scope diff before final affected validation. No whole-repository normalization or reinitialization. Report formatter blockers rather than altering host/config or unrelated work. Commit and push implementation to this planning PR branch; do not merge. No deployment.

## Completion note

Implemented on PR #81. Hygiene remains dormant (not reactivated, released or deployed).

**Result.** `dotnet hygiene check [--base <commit>] [--rule <id> ...] [--output json|text]`, `rules`, `help --agent` and the skill form a read-only scanner: bare check is a full scan; `--base` compares the exact commit with the working tree. Acquisition uses exactly four Git processes for any changed-file count (none for full scans). All 20 rules decide admission by comparing syntax projections with the old counterpart reconstructed from the hunks; candidates are unsampled and uncapped, with evidence bounded per candidate. The profile, baseline, review, audit, formatter-delegation, modernization and CodeStyle-host machinery was removed.

**Validation (final, once each).** Unit 43/43 (Core 36, CLI 7), Interop 6/6, Gate 1/1; `eng/validate-readme.ps1` and `eng/check-diff-whitespace.ps1` passed. No Stress or root aggregate.

**Performance (Windows 11, Release, same disposable fixture: 2 projects, 50 C# files).** Baseline commit 62de92a: Unit wrapper 85.8 s wall including build, 147 tests (Core runner about 22.2 s, CLI 10.9 s); old CLI full 14.0 s, `--changed` 1 file 13.8 s (10 processes), 20 files 16.0 s (29 processes). After: Unit wrapper about 15 s wall with warm build, 43 tests (runner 4.1 s plus 2.8 s); new CLI full 15.2 s (unsampled, 762 candidates), no-C# delta 4.1 s (no project load), 1 file 6.1 s, 20 files 6.1 s, each with 4 Git processes. The rule and test portfolios changed and the Unit after-time excludes a cold build, so comparison is descriptive. Residual cost: full scans pay the MSBuild project load and semantic analysis (about 12 s here); differential scans pay runtime startup plus one project load (about 5 s).

**Decisions.** Symbol identities use `CSharpErrorMessageFormat` (the fully qualified format collided on bare method names). A delta without added or modified C# loads no project. Removed commands fail as invalid invocations (exit 2). Config is read-only with `enabledRules` for the German rule.

**Deviations and limitations.** Renames are delete plus add; project/config-only changes do not select C#; deletion effects on other files are not attributed; only changed documents are scanned (an unchanged forwarder whose callee changed elsewhere is not reached); old-side signals are syntactic approximations; project load is all-or-nothing; the metrics report has one span plus Git launch spans (no finer project-load/rule breakdown). Historical research and milestone records were left as written. Qualification script `eng/release/qualify-hygiene.ps1` is historical and was not run.

### C1 correction completion (supersedes the locality and relationship claims above; the sections above stay as historical evidence)

Implemented on PR #81 on top of reviewed head d59c5bf; Hygiene remains dormant.

**Corrections.**
- C1-01: a deletion-only C# delta no longer returns complete and empty; deleted files load projects and rules attribute them (`ChangeFacts.DeletedSources`). Indirection enumerates every eligible document syntactically and resolves only calls named like a changed contract, so an unchanged forwarder is admitted by a changed callee header (not a callee body edit); the item stays at the forwarder, the primary anchor is the changed callee. The other direct rules were audited and stay on changed documents, with relationship evidence as evidence only.
- C1-02: abstraction (v4) compares individual base-list entries (added, removed, deleted with the file), anchors at the changed implementation or, for a deletion, at the surviving abstraction with the deleted file in the reason; identity is project qualified; a rename that keeps the relationship admits nothing; ambiguous or out-of-project deleted names are disclosed in the result notes.
- C1-03: `AdmitSignal` pairs occurrences (mapped position, equal content after whitespace or comment edits, moves) instead of testing text membership; a removed occurrence admits a survivor only through a rule predicate (broader catch after a removed one; removal of the release of the same resource); duplicate ordinals are assigned to every confirmed signal so identities match between full and differential scans. Error contract, abstraction, indirection and resource rules moved to version 4.
- C1-04: implementations, consumers, callers and test-reference facts are enumerated once per command in a lazy index keyed by owning assembly and documentation-comment ID (no display-name keys), including the enrichment in the test-coverage rule.
- C1-05: 15 tests added to `LocalityTests` (partial file; two obsolete ones replaced) and one real-Git deletion-only test in `SdkInteropTests`; the RemovedSibling test was replaced by contrasting tests.
- C1-06: PROJECT-GUIDANCE, DOCUMENTATION, HYGIENE, AGENT-HELP, ENGINEERING, skill, help text and dormant reference reconciled.

**Validation (final, once each, after Autoformat).** Unit 56/56 (Core 49, CLI 7), Interop 7/7, Gate 1/1; `eng/validate-readme.ps1` passed. `eng/check-diff-whitespace.ps1` reports only two trailing-whitespace lines in the planner-authored C1 milestone file (markdown hard line breaks), left unchanged. No Stress, root aggregate, package or deployment. Git acquisition is unchanged (four processes), so the earlier process-count evidence stands.

**Measurements (same disposable 2-project, 50-file fixture, Release, one run each; descriptive, noisy).**

| Scenario | d59c5bf | C1 |
|---|---|---|
| Full scan | 15.5 s, 350 findings, 1100 candidates | 11.7 s, 350 findings, 1100 candidates |
| Delta, 20 files edited | 6.5 s | 6.9 s, 20 candidates |
| Delta, delete Type2.cs | 4.2 s, complete and empty (the defect) | 6.3 s, 1 candidate, complete |

Candidate counts are equal in the full scan, so the work is comparable. The earlier 762-candidate figure in the first completion note predated the symbol-identity fix and understates the full scan; 1100 is the figure for both commits. The deterministic reuse evidence is the enumeration counter: one enumeration each of implementations and consumers for three abstractions, and one test-reference enumeration for three production candidates, each candidate keeping its own anchors. Residual costs: a full scan still pays the project load and semantic analysis, a delta that touches C# pays the project load (about 5 s) and the first request of each relationship family walks all compilations once; an unchanged-forwarder check adds a cheap syntactic walk of every eligible document.

**Remaining limitations.** Only the abstraction and indirection rules attribute relationships beyond changed documents; a deleted test file's effect on production coverage, and a deleted callee or boundary provider, are not attributed (the result says so only where a deleted name cannot be resolved). Old base-list names are resolved in the current context by name; renames of the abstraction itself are not tracked. Removal predicates are syntactic and deliberately narrow (catch ordering, same-resource release). The deleted-file project is the nearest enclosing project directory.

### C2 correction completion (supersedes the C1 claims it narrows; C1 evidence and measurements above are retained unchanged)

Implemented on PR #81 on top of reviewed head 6387d58; Hygiene remains dormant. No new performance experiment was run; the C1 measurements stand because acquisition, scanner entry and relationship enumeration counts are unchanged.

- **C2-01 boundary:** `architecture.boundary.ownership` (v3) enumerates every eligible document in a differential scan and resolves only calls whose invoked name matches a changed method contract (shared `ChangedMethodContractNames`, also used by indirection). The provider project comes from the provider's declaring syntax, so a ProjectReference resolves to the originating project. An unchanged consumer is admitted by a changed provider header, anchored at the provider; body-only provider edits and unrelated calls admit nothing. The existing real-MSBuild test now shows the consumer admitted through a real reference.
- **C2-02 abstraction identity:** (v5) removed base entries and deleted types are bound by rebinding the old syntax in the owning project's compilation (project parse options, old usings and aliases kept). A move is recognized only with equal project, declaration key and resolved abstraction; same-named types elsewhere do not hide a removal or an addition. Ambiguous or unbound deleted names are disclosed in the notes.
- **C2-03 identity isolation:** `ReviewRelationshipFacts.KeyOf` is the owning source project (from the declaring tree map) plus documentation-comment ID, or full assembly identity for metadata symbols. `Callers` compares keys instead of retargeting-sensitive symbols. Controlled projects accept an explicit assembly name; independent same-name projects keep separate evidence and a real project reference keeps its provider's evidence.
- **C2-04 residual cases:** deleted test files now select the surviving source production contracts their tests referenced (test-coverage v5, compiler-resolved through a transient binding). Surviving callers of a deleted provider or callee remain unattributed by design and are disclosed in the notes by the boundary and indirection rules. A provider symbol reachable only through a deleted file, generalized propagation and historical reconstruction stay out of scope; no residual blocker needs planner policy.

**Validation (after scoped Autoformat on the 10 changed C# files).** Unit 66/66 (Core 59, CLI 7), Interop 7/7 (the real-MSBuild boundary test changed); `eng/check-diff-whitespace.ps1` and `eng/validate-readme.ps1` passed. Gate was not rerun: the scanner entry, CLI behavior and acquisition are unchanged, so C1's Gate 1/1 stands. No Stress, aggregate, package or deployment. Development runs: LocalityTests 37/37 and all Core tests 70/70 before normalization.

**Limitations.** Old-side binding rebinds the old file in the current project, so a type that no longer exists elsewhere resolves as unbound (disclosed). Deleted-file ownership is the nearest enclosing project directory. Deleted-test attribution covers direct source references of recognized test methods only. Callers of a deleted provider are not attributed. The AgentTrace session report was not inspected after this correction.
