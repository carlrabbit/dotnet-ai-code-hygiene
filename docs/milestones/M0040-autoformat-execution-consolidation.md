# Milestone — Autoformat execution consolidation and processing architecture

**ID:** M0040-autoformat-execution-consolidation
**State:** ready
**Type:** migration
**Mode:** AI-executed; ordinary independent PR review, no additional formal human gate.
**Planning baseline:** main at `692fcf018a25e9acb0711c8119e8cc59cf86dd2f` (source audit at 38ed029; M0039 integrated during planning); pinned Agentic Project Guides 1.2.0, base + cli-tool. M0039 is integrated; preserve its default/dev channels and opt-in provider extension. M0034 raw-output PR #63 remains historical experiment, not an implementation target.

## Goal and target capability

Make Autoformat a purpose-built normalization pipeline with a single policy-derived invocation of delegated tooling per necessary execution scope, removing low-value semantic cleanup and redundant project/parse processing. Retain Roslyn and existing custom canonicalization/layout. Prepare a clear internal boundary for future Biome and Razor work without implementing either. Product is pre-1.0; no byte equivalence with the old formatter or compatibility with obsolete rule/phase identifiers is required. Canonical output must be stable on repeat execution and satisfy current retained rule policies.

## Architecture and invariants

### Policy and SDK execution (binding)
Remove IDE0004 (unnecessary casts) and IDE0005 (unused imports) from the workbench-owned Autoformat portfolio, managed settings and selection/reporting. Do not implement substitutes, including via Hygiene delegation. Preserve import sorting and existing grouping preference; do not promote global usings or delete user-authored unused usings/casts as a cleanup operation. Independent user analyzers/build diagnostics are not controlled by this rule retirement.

Retain SDK ownership of IDE0011, IDE0036, IDE0040, IDE0090, IDE0034 and IDE0037, and general whitespace. The fixed portfolio is the single source for IDs, execution mechanism, information requirements and report selection; use a small concrete descriptor/plan or equivalent simple representation, not a generic rule DSL, plugin system, DAG or new semantic engine. Custom families remain existing syntax-only modernizations and layout. SDK rules need evaluated project context; no custom compilation or semantic model acquisition is introduced. Rule metadata must actually drive selection and scheduling, not merely document hardcoded duplicate lists. The formatter uses the root command without a category subcommand for normalize, e.g. `dotnet format <workspace> --no-restore --diagnostics IDE0011 IDE0036 IDE0040 IDE0090 IDE0034 IDE0037 --severity info --include <selected paths> --report <owned temp directory>` (argument tokens, not shell concatenation; severity info explicitly admits the six allowed IDs at info or higher; managed severities remain fixed). Preserve the SDK's documented root-command syntax and diagnostic allowlist; whitespace and import organization are enabled as SDK mechanical formatting, not arbitrary analyzer fixes. Format mode remains `dotnet format <workspace> whitespace --no-restore --include ... --report ...` without style diagnostics. Root command runs whitespace before style internally; the old style-then-whitespace output is not the oracle. Final custom readability layout still runs exactly once after all SDK work in normalize; format has no custom modernization/layout, except existing retained-comment stabilization. Preserve no preliminary full layout and no second SDK pass. If actual root command cannot isolate fixes or meet canonical layout/idempotence, stop at the SDK boundary checkpoint, report exact reproducible input/output and command, do not silently restore two passes or expand scope. Local corrections to our layout/order integration within this contract are allowed.

Keep greedy covering solution/project batching and one explicit restore per distinct required root before mutation unless --no-restore. One formatter process per batch, not one per rule/category/file. No synthetic solution, no mandatory runtime build, no restore for zero targets. Root solution coverage and independent project fallback remain; no forced collapse of unrelated projects. No new in-process formatter or custom replacements of retained SDK rules now: these can be future decisions based on measurements. SDK combined support is documented (https://learn.microsoft.com/dotnet/core/tools/dotnet-format); actual pinned runtime behavior is to be established by the focused real integration below.

### Managed policy
Recognize the two previous exact managed key/value sets (original revision and current M0034 expanded revision, order independent as currently supported) and new current set. Upgrade either historical set on explicit init by removing ONLY the two owned severity lines and adding the three existing layout keys if missing; preserve other owned lines/order and bytes outside markers, encoding/newline conventions, unknown-content rejection, atomic/concurrent edit guard and prospective effective-conflict validation before publication. No global removal of user config, no changes to independent user settings outside the block. New initialization emits only the new set. Current block is a no-op; unknown/duplicate/malformed shapes refuse without writes. Standalone format/normalize never upgrade implicitly and give actionable init instruction; Hygiene lifecycle's existing explicit initialization/reconciliation route uses the same policy and preserves review/approval semantics, not bypassing safety. Check actual independent Hygiene policy identifiers before modifying anything: retire only Autoformat-owned behavior, preserve independent read-only review and analyzer infrastructure. Do not force reapproval solely for a formatter implementation revision; honor actual existing material policy/snapshot rules.

### Project and document processing
Current RewriteEngine starts full-repository project-backed policy validation before target selection; this defeats RepositorySession's nearest-project fast path. For explicitly named single source files, discover and assign requested files first using existing nearest SDK project path; validate effective mechanical options for selected eligible files, including inherited/nested config, and acquire full ownership index only if nearest ownership cannot be established or selection genuinely requires it. For directory/repository selections retain existing SDK membership resolution and one shared inventory/index, validate every selected eligible source; explicit init continues repository-wide prospective validation. Deliberate scope change: standalone mutation no longer rejects unrelated unselected sources' policy conflicts. Selected conflicts still fail before restore/mutation; a nested root boundary missing required keys fails. Do not replace evaluated membership with filesystem guesses: Compile Remove, linked files, nearest explicit owner, unsupported projects, generated files, reparse exclusion and repository boundaries retain current behavior. No alternative acquisition spike; M0037 established why raw MSBuild getItem/getProperty is insufficient. Keep MSBuildWorkspace command-scoped and lazy; actual SDK-backed commands still need evaluated projects. Separate pure local operations (source+parse options in, result out) from project acquisition and external execution. No promise of zero project evaluations for an ordinary command with SDK rules; zero eligible work must not launch formatter/restore. Do not change project membership semantics or add a new public local-only mode.

For each eligible source use owning project's effective CSharpParseOptions (language version, preprocessor symbols, documentation mode etc.) for all custom syntax operations, including retain capture/restoration and final layout. Use immutable tree/root and decoded text together for unchanged snapshot; parse initial source once for capture + modernization (format capture only); keep existing two modernization traversals where needed, do not remove blindly. After SDK mutations read actual bytes, parse once for final layout/retain restoration on that snapshot, operate on resulting root or reparse only when an actual text edit invalidates it. No stale semantic or syntax cache across SDK calls. Preserve source text/trivia protections, CRLF/BOM/encoding, language-version eligibility and disabled text, retain annotation ownership and validation, soft line limits and exact layout boundaries per current READABILITY/REWRITES rules except deliberate SDK ordering change. No wholesale layout replacement. Keep planner/walker/boundary structure.

Bounded file-local parallelism: per phase use a bounded worker count no greater than Environment.ProcessorCount (minimum one), each worker owns one file's snapshot/result; no concurrent SDK phases or shared workspace mutation. Collect results/notices by stable relative path and publish source changes in deterministic order on coordinator; do not write from workers, mutate shared dictionaries or share mutable metrics spans. Complete phase computation before writes; on computation failure stop without publishing that phase, earlier phase edits remain inspectable. File write failure stops and reports partial paths. Keep original-byte snapshots and existing source/HEAD/index checks; no automatic commit or rollback, no shadow-copy pipeline. Keep metrics using existing ExecutionScope/ObservedProcess API, phase spans at coordinator, aggregate workload counts (including parses if useful) and actual SDK process counts; no new metrics framework, schema or unsupported process-tree claims.

### Existing safety and interfaces
Preserve clean known Git checkpoint for standalone mutations, existing authorized Hygiene dirty state contract, restore-before-mutation checks of selected sources and all changed tracked files, fail-closed HEAD/index inspection when checkpoint exists, selected-target boundary, direct writes, truthful partial-failure paths and output/exit behavior. Preserve no check-only or changed-only formatter. Preserve Hygiene's separate read-only review, no review/profile coupling from Autoformat, and direct same-engine delegation. Update actual phase identifiers consistently in text/JSON/help/metrics/tests/consumers: normalize csharp-canonicalization, sdk-combined, final-csharp-layout; format sdk-whitespace; no fabricated style or second whitespace phase. Preserve existing metrics record schema and honest outcomes. Existing release/deployment behavior unaffected.

## Scope and exclusions

In scope: fixed C# portfolio, managed policy migration, combined SDK command, selected-target acquisition and policy scope, document context and bounded parallel processing, direct affected docs/tests/metrics and bounded representative measurements. Not in scope: Biome, Razor, new rule families, alternative C# parsers, new layout engine, custom SDK rule fixes, SDK elimination, persistent caches/services, test architecture migration of unrelated tools, broad documentation sync, M0034 regeneration or public target PRs, guide upgrade, deployment/activation, releases or publication.

## Acceptance and material obligations

- **AC-01:** Remove IDE0004 and IDE0005 from Autoformat rule selection, owned policy and all active execution paths; preserve explicit casts and unused imports except unrelated intentional transformations.
- **AC-02:** Migrate recognized exact historical managed blocks to the new policy, preserving user content and failing safely for unknown shapes or effective conflicts; support standalone init and Hygiene lifecycle.
- **AC-03:** Derive concrete execution plan and reported selected rules from one fixed portfolio; normalize uses one combined root dotnet format invocation per necessary workspace, format remains whitespace-only.
- **AC-04:** Separate local document processing from project-dependent acquisition; reuse one inventory, relevant project facts and ownership index, and avoid whole-repository project evaluation for a supported explicit-file run except necessary fallback.
- **AC-05:** Use consistent effective parse options throughout custom processing, share syntax snapshots within unchanged phases and preserve all current modernization, layout, retained-comment and encoding contracts.
- **AC-06:** Process independent file-local transformations with bounded parallelism and deterministic reporting; preserve direct mutation, failure, restore and Git checkpoint contracts.
- **AC-07:** Keep Hygiene delegation, CLI modes, metrics and reports truthful for actual combined execution and preserve unrelated semantic-review behavior.
- **AC-08:** Deliver focused regression and actual SDK integration evidence, plus bounded comparative execution measurements on representative disposable targets.
- **DOC-01:** Reconcile active specs, architecture, engineering, README, help, canonical skills and relevant release checks with the new policy and execution contract; retain historical records.

## Execution obligation ledger

**Ledger:** `.execution/M0040-autoformat-execution-consolidation.md`. All IDs seeded before ready; update status as work proceeds. Do not redefine scope through the ledger.

## Validation

Use repository scripts only for tests. Focused development: eng/autoformat/validate.ps1 -Class AutoformatPolicyTests, CanonicalizerTests, CorrectionContractTests, AutoformatContractTests as applicable; targeted Hygiene forwarding/lifecycle classes via eng/hygiene/validate.ps1 -Project Cli|Core -Class <actual class>. Final affected Autoformat suite: eng/autoformat/validate.ps1 once after completed changes; targeted Hygiene integration/forwarding rather than full workbench aggregate. Retain existing tests for source safety, owner assignment, restore failure, zero-target and metrics; change assertions for intentional retired behavior and new combined phases, not blanket delete. Source-only deterministic tests for transformations; controlled SDK boundary for plan/arguments, real SDK for interoperability. No per-rule real subprocess suite.

Discriminating checks:
- Policy: original and M0034 block (including reordered keys), current block, unrelated content and nested selected conflicts/missing root-inherited keys; assert exact owned-key migration, unchanged unrelated content, no write on malformed/ambiguous/concurrent conflict. Include retired settings outside owned block to show they are preserved, not reintroduced as mandatory. Exercise Hygiene initialization/forwarding and report truth.
- Controlled orchestration: multi-project covered and uncovered batches, explicit selected file with unrelated conflicting project, nearest owner vs Compile Remove/linked fallback, format vs normalize and no-restore/zero-target paths. Assert one root command per batch for normalize, exact six diagnostic IDs, correct targets, no style/whitespace subcommands for normalize, whitespace-only format; no unexpected launches or writes. Confirm selected conflict still blocks before restore. Reuse existing restore mutation, HEAD/index, partial SDK failure, reparse and ownership tests. Test metrics actual process counts/phase names and failed outcomes, not elapsed thresholds.
- Document processing: conditional compilation with active/inactive branches and nondefault parse options, retained comment indentation, BOM/CRLF, nested argument/logical/initializer wrapping, protected trivia, stable output; test identical bytes/notices/selected path order with bounded parallel processing versus serial for multiple independent files, including one computation failure. Use actual Roslyn, not mocked parsing. Verify capture and modernization share initial parse and final processing uses fresh post-SDK content; count custom parses only where a stable seam is useful.
- One representative real SDK fixture in existing CorrectionContractTests (extend SdkFixtureFormatAndNormalizeShareACleanInputAndNormalizeReachesAFixedPoint instead of a new parallel suite). Small committed SDK project with enabled six fixes (braces, modifier order, accessibility, target-typed new, default, inferred names) and whitespace; include an unused using, unnecessary cast that remains meaningful syntactically, and an unrelated enabled SDK diagnostic with available fix (e.g. IDE0049 with explicit severity and preference); assert retained cast/import and unrelated fix not applied, approved transformations apply, whitespace/layout expected, second normalization of committed first output byte-identical; use actual root invocation and same source baseline for format-only where already covered. The protected examples should not be consumed by unrelated custom modernization. If using separate third-party analyzer is costly, the unrelated built-in style diagnostic is sufficient negative for allowlist, plus a controlled argument test; no third-party package provisioning required. Existing real Hygiene forwarding coverage may reuse fixture evidence rather than launch duplicated full runs.
- Comparative measurement, outside ordinary tests: on disposable clones/worktrees of carlrabbit/yadg revision c3701b40c8c937f3136fb946dd92fa0fc46e31b7 (scope src tests; submodules as existing M0037) and Workbench revision d10f24acd2177212848a8c58259734ee8aa76dd3 (full scope), build baseline Autoformat at 38ed029 and candidate from committed implementation, run init for each tool on same input then commit policy checkpoint locally, normalize once per target/tool under same machine/SDK/restore choice and comparable warmed dependency cache; use source CLI and existing --metrics path outside worktrees, record revisions, SDK/runtime, selected/changed counts, wall, acquisition and SDK/restore spans, process counts and known differences. No byte-equivalence claim or hard timing threshold; intentional rule removals/order can change output. Compare source diffs for unintended edits and report diagnostic build once on candidate per target if routine prerequisites available; failures from intended modernization are reportable, not blanket milestone failure. No remote pushes, no M0034 PR regeneration. Bound each run to 10 minutes foreground, no repeated attempts except one correction for a simple environmental failure. If target access/SDK cannot be resolved with existing credentials/tools, record unavailable measurement and use small disposable fixture metrics plus available target; measurements are informative, not release gates. Do not block unrelated implementation on an unavailable historical target.

Execution feasibility: configured AI-executed Windows 11 / PowerShell 7 / Git / .NET 11 SDK workstation (documented, prior M0037/M0038 execution evidence); no fixed model named in profile. Repository scripts and source contracts checked by planner via GitHub; live SDK execution not available to planner. Actual installed SDK version, Git target access and source CLI build are routine first preflight; use existing configured environment and dependency restore only. If required real SDK fixture cannot run, stop with actual blocker; no install/provisioning or CI change. The contract supplies concrete command, ownership/migration/parallel design and discriminating fixtures so executor can implement without planning conversation. No registered planning extensions in current profile; M0039 provider extension is available for explicit consumer adoption, not registered in this repository; no tracing or formatter completion operation is imposed by it.

Stopping points: (1) after policy/combined SDK boundary and focused actual integration check, stop only for material failure of combined diagnostic isolation/canonical stability that cannot be corrected within stated contract; preserve committed progress and report reproducible evidence; (2) after acquisition/document context and focused safety checks, continue remaining independent obligations even if optional performance observations unavailable; (3) after final affected validation and bounded measurements, reconcile ledger and report complete or blocked. No routine pauses for approval, no detached jobs. Deferred to release: packaged/installed consumers, full workbench aggregate where release requires it, broader platform qualification. No formal human gate beyond ordinary PR review.

## Documentation and other obligations

Reconcile current docs/specs/REWRITES.md, PROFILE.md, docs/ARCHITECTURE.md, docs/ENGINEERING.md, README, AGENT-HELP, CLI help and embedded skills, and directly affected release qualification assertions with binding contract. User-facing instructions: existing initialized repositories run dotnet autoformat init explicitly to migrate, commit policy changes before standalone mutation; normalize uses one combined SDK invocation per required workspace, format remains whitespace-only; --no-restore skips explicit restore, no implicit build; unused imports and unnecessary casts not removed. Preserve historical milestone/research observations; planning has corrected research and project guidance on this branch. Do not alter unrelated Hygiene rules or deployment commands.

## Completion note

**Milestone status: BLOCKED.** Eight of nine ledger IDs are done. AC-08 is blocked by repeat-run instability on real targets, which the milestone's own stopping rule names (canonical output must be stable on repeat execution). The decision belongs to planning; see "Blocker" below.

**Implementation revision:** `e7073509ea4a7b61f2ad08b7f7fab2fa3efe3086` (correction commit on PR #69 over the reviewed revision `48f10bbf8a179bdfbd3b57179d97ede736dfff2d`).

### Corrections in this pass

- **F01 (AC-03):** one portfolio table (`AutoformatPortfolio.Rules`, execution order) carries rule identity, kind, analysis requirement, applicable modes and SDK diagnostic. `ExecutionPlan.For(command)` derives the ordered phases, the SDK allowlist, the reported rule identifiers and whether evaluated projects are required. `RewriteEngine` executes the plan phase by phase, and the CLI reports from it. The umbrella identifier `canonicalize.csharp` was retired (it was not a rule). The duplicate `CSharpCanonicalizer.Rules` list was removed.
- **F02 (AC-05):** the readability layout yields a syntax root (`CSharpCanonicalizer.LayoutTree`). Retained-comment restoration continues from that root, and reparses only when its own edit changed the text. Unchanged snapshots are not reparsed. Format with no retained comments performs no final parse.
- **F03 (AC-06):** internal per-instance seams `ComputeWorkers` and `ComputationFault` wrap the production computation. New tests: serial (1 worker) and bounded parallel (4 workers) runs produce identical bytes, notices and selected/changed order; a canonicalization computation failure publishes no source for that phase; a final-pass computation failure leaves the canonicalization and SDK publications inspectable, with no final-pass output published.
- **F04 (AC-08):** the IDE0049 negative control is now `Scale(System.Int32 value)` under `dotnet_style_predefined_type_for_locals_parameters_members = true`. Eligibility was probed on a scratch copy outside the repository: with IDE0049 alone, the SDK rewrites it to `int`. The real fixture keeps it unchanged, applies the six approved diagnostics, keeps the unused using and the identity cast, and remains byte-idempotent on the committed first output. No third-party analyzer was added.
- **F05 (DOC-01):** `docs/ENGINEERING.md` gained an M0040 section (combined execution, retirement, selected-source validation scope, explicit migration, test seams, validation scope). `REWRITES.md` now describes plan-derived phases, final-pass reuse and the verification guarantees. Hygiene's two JSON policy strings described the old order (style then whitespace); they now describe one combined invocation. Historical records are unchanged.
- **F06 (AC-08):** comparative measurements were run (below).

### Checks run

- `eng/autoformat/validate.ps1`: 98 passed, 0 failed, 0 skipped, exit 0 (run once after the corrections).
- `eng/hygiene/validate.ps1 -Project Core -Class M0010CapabilityTests`: 2 passed, exit 0 (re-run after the Hygiene text change).
- `eng/hygiene/validate.ps1 -Project Cli -Category Unit`: 44 passed, exit 0 (re-run after the Hygiene text change).
- Output equivalence of the correction: the corrected candidate's normalized output is byte-identical (same patch) to the reviewed revision `48f10bb` on yadg and on the Workbench.

### Comparative measurements (F06)

Method: disposable clones of yadg at `c3701b40c8c937f3136fb946dd92fa0fc46e31b7` and of this repository at `d10f24acd2177212848a8c58259734ee8aa76dd3`. Each tool is built from a clean archive (`38ed029` baseline, `e707350` candidate; `48f10bb` included as the reviewed revision). Per run: `init` (json), commit of the policy checkpoint, then one `normalize --output json --metrics <file outside the repository>` with default restore, under a 10-minute bound. No run reached the bound. Environment: Windows 11, 8 logical processors, CLI runtime .NET 11.0.0; SDK from `dotnet --version` in the target: 10.0.404 (yadg), 11.0.100 (Workbench). One run per configuration. Metrics come from the existing ExecutionScope/ObservedProcess report.

**yadg** (43 selected files, 7 projects, 39 changed):

| Measure | Baseline 38ed029 | Candidate e707350 | Reviewed 48f10bb |
|---|---|---|---|
| normalize wall (metrics root span) | 42.2 s (41.9 s) | 34.2 s (33.9 s) | 31.8 s (31.8 s) |
| init | 7.9 s | 8.2 s | n/a |
| processes launched (dotnet + git) | 13 | 12 | 12 |
| SDK formatting | style 10.6 s + whitespace 9.0 s (2 launches) | sdk-combined 14.0 s (1 launch) | not extracted |
| project acquisition | 7.6 s (policy.validate, 7 projects) | 7.7 s (assignment, 7 projects) | not extracted |
| restore | 2.9 s (1 root) | 2.7 s (1 root) | not extracted |
| modernize | 3.3 s | 1.6 s | not extracted |
| final pass | 6.9 s | 5.9 s | not extracted |
| in-process CPU (`currentProcess.cpuMs`) | 18.3 s | 33.9 s | 33.1 s |
| output | 39 files, patch 1,451,745 bytes | identical patch to baseline | identical patch to candidate |
| second normalize of its own output | 29 files changed | 29 files changed | not measured |

**Workbench** (126 selected files, 13 projects, 4 batches, 122 changed):

| Measure | Baseline 38ed029 | Candidate e707350 | Reviewed 48f10bb |
|---|---|---|---|
| normalize wall (metrics root span; reviewed revision by stopwatch) | 130.3 s (130.0 s) | 109.4 s (109.2 s) | 128.9 s |
| init | 18.2 s | 18.3 s | n/a |
| processes launched (dotnet + git) | 22 (13 dotnet) | 18 (9 dotnet) | not extracted |
| SDK formatting (all batches) | style 74.7 s (4 launches) + whitespace 21.7 s (4 launches) = 96.4 s | sdk-combined 79.0 s (4 launches) | not extracted |
| project acquisition | 17.8 s (policy.validate, 13 projects) | 17.7 s (assignment, 13 projects) | not extracted |
| restore | 5.5 s (4 roots) | 5.4 s (4 roots) | not extracted |
| modernize | 3.7 s | 1.2 s | not extracted |
| final pass | 5.5 s | 6.1 s | not extracted |
| output | 122 files changed | identical patch to 48f10bb | identical patch to candidate |
| second normalize of its own output | 36 files changed | 45 files changed | not measured |

Baseline and candidate Workbench outputs differ in 54 of 122 files. 31 of those differ only in `using` lines: the baseline removed unused usings (IDE0005), which is the intended retirement. The other 23 differ in layout; the sampled cases are object-initializer braces that the baseline expanded and the candidate keeps inline. I attribute these to the changed SDK ordering (whitespace before style within one invocation), but I did not classify every case.

Observations: the candidate removes one dotnet process per batch on the Workbench (the separate style and whitespace invocations became one), and cuts about 17 s of SDK time there. Project acquisition is not reduced: the same projects are evaluated, moved from `policy.validate` to `assignment`. The yadg in-process CPU rose from 18 s to 34 s while wall time fell; I did not analyse this. The reviewed-revision Workbench run took 128.9 s against 109.4 s for the candidate on identical output, so single-run timing varies by at least about 15%. No timing claim is made beyond these single runs.

### Blocker: repeat-run stability on real targets (AC-08)

The milestone requires canonical output to be stable on repeat execution. It is not:

- Workbench: a second `normalize` of the candidate's own committed output changes 45 of 126 files. The baseline changes 36.
- yadg: a second `normalize` changes 29 files, for both the baseline and the candidate.
- Example (Workbench candidate): `src/DotNetAiCodeHygiene.Core/GitCommandBoundary.cs` keeps `ProcessStartInfo start = new("powershell.exe") {` after the first run; the second run moves the brace onto its own line.
- A minimal repro (a file with the same same-line initializer shape, outside the repository, `init` then two candidate `normalize` runs) is stable after the first pass. The trigger inside the Workbench has not been isolated.
- This instability predates the consolidation: the reviewed revision and the baseline both show it. The consolidation did not introduce it and did not fix it. The candidate's count is higher on the Workbench (45 against 36).

Options for planning (not decided here): (a) accept repeat-run instability as a documented pre-existing limitation and amend the criterion; (b) investigate the interaction between the SDK whitespace rules and the readability layout's object-initializer output, which requires changing the layout or the phase order, both out of scope under this milestone's contract (retain existing layout algorithms; no second SDK pass). I did not attempt either.

### Remaining limitations

- Single run per configuration for every measurement above; no repeats for timing.
- Explicit-file runs (the AC-04 target scenario) were not measured on targets; the nearest-project behaviour is covered by tests only.
- Format mode was not measured on the targets.
- Raw metric reports and patches are kept in the session scratch directory, not in the repository.
- The Workbench aggregate, installed-consumer qualification and release preparation were not run, per the milestone's scope.
- No PR was merged and no remote experiment PR or package was created.
