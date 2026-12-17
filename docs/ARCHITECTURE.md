# Architecture

## System shape

```text
DotNetAiWorkbench.slnx
├── dotnet autoformat -> Autoformat engine -> SDK project/Git services
└── agenttrace -> append-only event stores -> deterministic pairing/report projections

Dormant Hygiene source (not in active solution): read-only check/rules
-> explicit RuleCatalog
-> independent in-process rule modules
-> host result materialization
-> ignore/filter/order/persistence

Autoformat format/normalize
-> selection and language-specific read-only preparation
-> one source snapshot / clean Git checkpoint / pre-mutation verification
-> C# restore when required, unless --no-restore
-> C# syntax canonicalization (normalize only), SDK formatting, final layout (normalize only)
-> Razor verified layout (both commands)
-> adopted Biome formatting or check/write
-> per-language byte and Git boundary proofs; one finalization
-> explicit incomplete report on failure; agent-owned recovery
```

Standalone mixed runs use one shared lifecycle owned by `AutoformatCoordinator`: a single snapshot, one checkpoint with a tracked baseline, the restore guard, the C# phases, then `razor-layout`, then the Biome phases (`biome-format` or `biome-check` batches), each on its eligible owner set, with a per-language boundary proof after each and one finalization over the union. There are exactly two operational modes over that lifecycle: standalone multi-language runs (`AutoformatCoordinator.Run`, clean checkpoint required, built-in Razor and adopted Biome allowed) and Hygiene's C#-only delegation (`AutoformatCoordinator.RunCSharpForHygiene`, no clean checkpoint, normal restore, pre-existing dirty worktree permitted, no Razor or Biome). No compatibility facade exists; Hygiene reaches the coordinator through the `HygieneFormatting` domain translation only.

The GitHub repository name is historical; the root solution is the workbench monorepo. Autoformat is independently executable and has no reference to Hygiene profile, review, audit or index code. Dormant Hygiene source delegates C# formatting to Autoformat and retains its semantic-review capabilities; it is not built or distributed by default.

The workbench solution is `DotNetAiWorkbench.slnx`; the historical GitHub repository name remains unchanged. `dotnet autoformat` owns fixed custom transforms and delegates native settings to project-owned configuration. Dormant Hygiene delegates C# formatting and keeps independent profile/lifecycle and semantic-review code. The Autoformat command session owns target discovery, language-specific SDK/project and native tool context where needed, source syntax, snapshots and Git checkpoint operations; it does not construct compilations or semantic-review facts. Local deployment publishes managed Autoformat beside a single-file Native AOT win-x64 AgentTrace binary; managed NuGet tool publishing remains separate.

`agenttrace` is a separate local event-only CLI with no references to Autoformat or Hygiene and no process execution path. Each recording call appends one caller-keyed event with UTC time, session and optional actor. Session/actor lifecycle labels are annotations, not state. Repository config schema 2 selects default/root-relative JSONL or a named operator-local SQLite mapping and source-local command capture. Fingerprints are the default; full command text is opt-in and stored only on command starts. Manual and native events use that same policy; `--sensitive` only reduces manual capture. Sensitive commands retain only the unkeyed fingerprint, sensitivity flag, optional label and outcome. One resolved destination serves recording, reads, SQL and metrics protection. Admin set/list/remove is atomic and never deletes trace files; show is read-only. Native hook registration adds an explicit optional source: `agenttrace ingest claude|codex` reads one hook payload from stdin and maps it through a provider-specific adapter. A supported `SessionStart` binds native identity to the adopted Git root and destination in a durable, hashed route record. Later callbacks reuse that route across process restarts and cwd changes. Route records carry an explicit schema version and exact provider/session key; corrupt or unsupported records fail closed. Route-lock waits stop after three seconds with a retry diagnostic. Unknown sessions and unattributable starts quietly skip; a valid different root is represented by a true-only mismatch flag without retaining the path. A changed destination mapping is refused for the existing session. Existing SQLite identity/schema is validated on the same connection used for a read or append, without the first-use lock or recurring DDL on existing stores; new/empty stores retain serialized, transactional WAL initialization. Hook pairs correlate by exact native invocation within the logical session and never match manual events; compaction pairs inside the native session scope. Reports and exports distinguish stored events from pairing/timing interpretations and label manual command activity as agent-reported. Analytical reporting reads the configured store once per invocation into an immutable `TraceSnapshot` and derives per-selection views from it. Predefined reports and ad hoc `sql` run against the same transient in-memory SQLite database, with a schema defined once in `AnalyticalSchema`; persistent stores are never attached to a query connection. Ingestion is synchronous, never prints decisions for valid events, never exits 2 and never executes or alters recorded activity. `agenttrace hooks install|status|uninstall claude|codex` edits only the exact AgentTrace handler groups in the user's runtime configuration and preserves everything else.

### Provider-native token accounting (M0053)

The optional native recorder reads only the transcript named by an eligible lifecycle callback: `SessionStart` establishes or baselines a stream, and `Stop`, `SubagentStop`, compaction callbacks and `SessionEnd` reconcile its appended records. `Stop` is a usage trigger, not a lifecycle event. Pre/post tool callbacks never open transcripts. Claude subagent stops use `agent_transcript_path`; the parent `transcript_path` is not credited to the child. Codex uses the corresponding subagent transcript when supplied. Cursor files contain offsets, source counters, versions and a file generation, never transcript text or paths; a hashed store key places them in local application data. A cross-process stream lock serializes readers; event append precedes atomic cursor advancement, and stable identities make a retry harmless. Complete newline records only are processed. A truncated/replaced file establishes a new generation and records a gap. Existing/resumed content is baselined; late attachment is disclosed. A provider that flushes after a callback is picked up on a later eligible callback.

Stored token events preserve provider-native numeric fields and metadata. Claude request/message identities resolve repeated snapshots to one effective request row; later valid fields supplement an earlier incomplete revision, while known values survive a malformed later revision. Codex additive usage comes only from `token_usage_record.payload.usage`, deduplicated by native thread and response identity; cumulative response totals and legacy `token_count` events do not contribute consumption. Optional Codex `cache_write_input_tokens` is retained when observed; cache and reasoning values remain provider-native subsets. No cross-provider totals, costs or command allocation are produced. Claude source timestamps and model/version are retained; Codex CLI version comes from `session_meta`, model from each response record, and context capacity from `token_count` remains a gauge. Unproven cross-thread ownership is not charged to trusted totals. `claude_usage` contains one effective row per request identity, while `codex_usage` contains additive response facts; these are the safe SQL relations to sum. `token_captures` counts usage observations and sanitized diagnostics, not requests. Raw `events`, raw reports and exports retain recorded facts, including Claude snapshot revisions; SQL never modifies the persistent store.

`agenttrace report tokens` applies session, actor, provider and half-open time selections after identity reconciliation. Claude and Codex render separately; known values in partial rows remain visible alongside capture status. Missing values are `NULL`, not zero. A missing provider timestamp uses capture time only when labeled as fallback. Capture quality describes parser/accounting coverage, not upstream billing completeness. Transcript prompts, responses, tool output and paths are never retained. A dead runtime that cannot run a final callback, unavailable/untrusted hooks and upstream omissions remain unobservable; late flushes can be reconciled by subsequent callbacks. Existing registrations remain partial until the operator explicitly installs the new Stop group and reviews/trusts it in the runtime.

## Repository session

`RepositorySession` is the command-scoped owner of expensive and reusable repository context.

The Hygiene session owns or coordinates:

```text
repository root
selected reporting targets
repository/Git change context
SDK project discovery
MSBuildWorkspace lifetime
project/document mapping
source text / syntax trees
compilations / semantic models
lazy shared facts
```

Hygiene (M0052) uses a command-scoped read-only `RepositorySession` over an exact-commit `ChangeSet` (four Git processes per differential scan, none for a full scan) and per-rule locality via `RuleContext`; it has no profile, baseline, audit or formatter delegation. Autoformat maintains a narrower repository session with project/document mapping, source syntax and Git checkpoint operations only.

Hygiene's expensive external operations are explicit command-scoped dependencies (`HygieneDependencies`, M0036): typed repository facts (historically `RepositoryBoundary`, now the four-command `GitCommandBoundary` change reader, with the real Git adapter as the only place Git commands are built and decoded and the remote-default base policy in `RepositoryReferences`), an MSBuild evaluation runner decoded into typed evaluations (`MSBuildEvaluationAdapter`), a Roslyn project acquisition, a formatter operation seam keyed by repository root, a `dotnet` process seam for formatter verification and external tool discovery, and a detached-process seam for the external tool replacement helper. The production value binds the real `git`, `dotnet` and MSBuildWorkspace adapters; tests bind scripted repository facts, controlled SDK evaluations, formatter outcomes, recorded process identities or in-memory Roslyn projects while running the same product logic. A `RepositorySession`, `HygieneEngine`, profile manager or audit engine receives these by constructor and never reads a process-global override. The CLI composes them per invocation (`CliInvocation`: output an Controlled Roslyn projects are described explicitly (`ControlledProjectGraph`: identities, real source and analyzer-configuration documents, project references, preprocessor symbols and nullable setting) and compile against a small reference-pack set (`ControlledReferences`) rather than the runtime's whole implementation set, so the compilation a controlled test sees is one the test states.

Hygiene review context is lazy and cached only for the lifetime of its command session. Autoformat does not request compilations, semantic models, review facts or relationship analysis. Neither product uses a durable analysis cache.

Gate-local semantic selection is a separate lazy `RuleContext` service. Rule modules discover mechanically eligible subjects and minimum stable selection data first. The shared selector receives deterministic Git gate context, ranks each rule's eligible population, and attaches private tickets to selected items. Selected subjects then resolve cross-file relationships and assemble detailed source evidence; ordinary closed or zero-work gates do not run unrelated relationship analysis. Expansion and authorized exhaustive audit use the same rule-owned enrichment path within their declared scopes. `GateLocalReviewStore` records only explicit accepted observations.

Relationship-based subjects keep a project-qualified identity and the changed reporting declaration as their primary anchor. Compiler-resolved related declarations remain separate anchors with their relationship basis stated explicitly; unresolved dynamic or external paths remain limitations. Acceptance fingerprints cover the relevant primary and selected related source declarations, together with the rule question/version, rather than a small line window or an arbitrary repository-wide digest.

Evidence is assembled per selected judgment obligation. The complete serialized work item is limited to eight source excerpts and 24,000 UTF-8 bytes; anchor summaries and truncation metadata are included in that same bound. If necessary source is absent, unresolved, omitted by the bound, or truncated, the item reports partial or unavailable context with the reason.

## Reporting scope versus readable context

The architecture distinguishes:

```text
reporting scope
from
context analysis is allowed to read
```

A changed-file or explicitly targeted run may read unchanged project/repository context required for correct analysis while emitting source findings/review work only for the selected reporting scope, except where an existing repository/profile rule contract deliberately has repository-level subjects.

Targeting semantics remain product behavior and are not delegated independently to each rule.

## Rule model

A rule ID denotes one fixed semantic contract as specified elsewhere.

Implementation architecture is conceptually:

```text
RuleDescriptor
  identity/version/output metadata/order/participation
  optional diagnosis/remediation/projection capabilities

RuleModule
  evaluate immutable RuleContext
  perform domain-specific traversal/querying
  emit rule-domain occurrences or review work

RuleRunner
  execute the explicitly selected catalog
```

The architecture requires:

- every product rule has a dedicated module/evaluator rather than rule-specific branches embedded in central orchestration;
- production rule registration is explicit and static;
- canonical rule order is deterministic catalog order;
- the host selects mandatory/enabled rules before execution;
- rule modules may traverse syntax/documents independently when that is the simplest implementation;
- there is no central syntax/symbol callback framework, rule dependency DAG, declarative required-context DSL, or reflection-based plugin discovery.

Repeated cheap syntax traversal is acceptable. Optimize shared work only when it is semantically important or materially expensive.

## Rule locality

Logical modularity is reflected in physical source layout.

Production rule code lives under:

```text
Rules/
  <shared rule execution/catalog types>
  Documentation/
  SemanticReview/
  Readability/
  Architecture/
  Profile/
```

Each production rule module has one obvious source file in its family. Do not collect several unrelated production rules into category bucket files such as `DocumentRuleModules.cs`.

A rule file owns the fixed presentation contract that is specific to that rule, including as applicable:

```text
descriptor identity/version/output/classification/purpose/configurability
finding message/suggestion/observation/reason/constraint templates
semantic-review questions/rubric text
rule-specific reviewer/escalation text
```

Dynamic values may be interpolated at evaluation time. Shared evaluators/helpers may consume rule-owned text, but rule-specific fixed text must not be scattered through central engine code or unrelated shared helpers.

The catalog is primarily ordered explicit registration. It must not become a second manually synchronized copy of rule descriptors when descriptors are already owned by the registered modules.

Generic host text remains host-owned when it is genuinely generic, for example persistence errors, unavailable source context, invalid command state, or concurrent source/state changes.

This locality rule does **not** justify a resource system, localization framework, generated rule metadata, generic message registry, rule-definition DSL, attribute discovery, or new dependency. Plain C# constants/static data colocated with the owning rule are preferred.

## Shared session facts

Reusable derived analysis is represented as lazy immutable **session facts**, not pipeline stages.

Conceptually:

```text
session facts
  DocumentationSubjects
  future DeclaredTypes
  future ProjectGraph
  future structural summaries
```

A fact is computed at most once per command session for the applicable key/scope and then shared read-only by consumers.

Documentation rules and summary semantic-review rules consume one coherent documentation subject/carrier model rather than separately reimplementing positional-record, direct-inheritdoc, and ordinary-summary semantics.

Fact extraction remains demand-driven. There is no universal repository index merely because future rules may need one.

## Result materialization

Product result mechanics belong to the host rather than individual rules.

The host owns stable mechanics for:

```text
run/finding/batch handles
canonical result ordering
finding ID assignment
ignore matching/application
latest-run persistence
review-batch persistence/handoff integration
```

Rules provide the stable domain information required to materialize occurrences/review work. Refactoring must preserve existing fingerprints/discriminators and stale-ignore behavior.

## Semantic review modules

Semantic-review rules remain ordinary fixed rules whose output is review work rather than deterministic findings.

Generic deterministic mechanics for population fingerprinting, ranking, bounded selection, batch construction, expansion, and handoff are shared infrastructure where rules use the same mechanism.

Rule-specific population semantics, rubric/questions, reviewer policy, and escalation condition remain owned by each rule contract. Shared mechanics must not merge independently toggleable rules into one configurable rule.

The CLI performs no model/provider invocation.

## Profile rules and remediation

Mandatory profile rules follow the same modularity and locality principles for diagnosis.

A rule may additionally expose fixed deterministic remediation where already authorized. Remediation is an optional capability separate from diagnosis; command policy decides whether it may execute:

```text
check
  diagnosis only

bootstrap/update
  diagnosis
  -> authorized fixed remediation
  -> re-evaluation
```

Profile lifecycle/remediation infrastructure may remain shared. Rule-specific diagnostic text remains owned by the corresponding profile rule even when shared inspection code emits the underlying condition.

The dormant Hygiene profile owns analysis infrastructure and StyleCop prohibition. Existing `.editorconfig` is project-owned; initialize only when absent. Autoformat normalize validates explicit effective conflicts with custom C# transforms; Hygiene profile analysis does not repeat those checks.

## Rewrite architecture

The SDK supplies whitespace formatting and allowlisted style fixes. Autoformat's syntax canonicalizer directly handles the selected modernization and readability policies.

```text
C# pipeline (inside AutoformatCoordinator.RunPrepared)
  resolve eligible SDK project source (explicit files use their nearest project first)
  validate explicit effective custom-rule conflicts (normalize only, shared with Hygiene delegation)
  source-only syntax/readability canonicalization (normalize; one parse shared per file, parallel computation)
  invoke one combined root dotnet format per batch (normalize) or whitespace per batch (format)
  reapply syntax layout rules on fresh post-SDK bytes (normalize; parallel computation, ordered publication)
  report actual changed paths and meaningful notices
```

For C#, `dotnet autoformat format` runs SDK whitespace formatting only. The default command and `normalize` apply all nine opinionated modernization families and readability rules, run one combined SDK root invocation per batch (SDK whitespace plus the allowlisted style diagnostics IDE0011, IDE0036, IDE0040, IDE0090, IDE0034 and IDE0037; IDE0004 and IDE0005 are retired), then reapply final syntax layout and retained-comment stabilization. Custom syntax work uses each project's effective parse options. File-local computations run with a bounded worker count and their results are published in stable path order. It does not request target compilations, run builds/tests or require equivalence; the implementing agent repairs build consequences. Autoformat has one direct mutation path and no formatter check-only or changed-files mode. For read-only semantic inspection use `dotnet hygiene check`; for CI verification use a disposable clean checkout and inspect the mutator's Git diff.

M0049 routes C#, Razor and opted-in Biome candidates through the existing coordinator. One root biome.json or biome.jsonc opts in; both fail, neither skips implicit Biome work or rejects an explicit candidate request. Existing configs are preserved; native discovery controls nesting, overrides, ignore handling and size. Git-tracked regular source candidates are bounded by authorized scope and fixed Workbench exclusions. Batches pass explicit ./ paths, --no-errors-on-unmatched and no forced config path, without a shell. Native zero is success; genuine nonzero is failure. Pending Biome candidates, even native-ignored ones, remain byte-guarded against earlier languages. The native phase is trusted to determine eligibility within its authorized candidates. Snapshot, HEAD/index and cross-language guards remain. C# and Razor known-eligible workload is distinct from Biome candidate workload.

Mutating operations use a clean Git checkpoint and leave an inspectable worktree on failure:

```text
resolve eligible targets (one pruned discovery that skips reparse points, one owner index)
-> snapshot HEAD/index and selected sources
-> plan solution/project batches
-> explicit dotnet restore per distinct root (unless --no-restore; failure stops before mutation)
-> verify HEAD/index and selected sources are unchanged by restore
-> run the combined SDK phase (normalize) or whitespace phase (format) with --no-restore
-> single final read/write pass per file (layout computed in parallel, published in path order)
-> verify HEAD/index; report observed edits or incomplete state
```

Restore ownership: Autoformat performs the restore itself, once per root, before any mutation. SDK phases then run with `--no-restore`, so the restore boundary is explicit and observable. If restore edits a selected source or changes HEAD/index, the run stops before any formatter runs and leaves the worktree for inspection; the pre-restore snapshot is never written over such a change. When a HEAD checkpoint exists, failure to read HEAD or the index stops the run; it is never treated as an empty tracked state.

Execution metrics (`--metrics <path>`) are an opt-in local record over this flow. See [specs/EXECUTION-METRICS.md](specs/EXECUTION-METRICS.md). Metrics never change stdout or the exit code. For local deployments, the optional provenance fields come from the same executing-assembly metadata as `--build-info`.

No automatic commit, reset, clean, or rollback occurs. Recovery is explicit and agent-owned.

## Razor layout architecture (M0044)

Razor is a third language phase in the shared coordinator, not a parallel runner. `AutoformatCoordinator` prepares a `RazorPreparation` from the same tracked inventory and single snapshot ledger, and its `razor-layout` phase runs after the C# phases and before Biome, each with a boundary proof. Owner constants in `SourceLedger` attribute every pending and completed source to exactly one language, and `_Imports.razor` context files are tracked as non-owned entries.

`RazorHostProvider` owns the invocation-local host. Discovery (`RazorSdkDiscovery`) reads `dotnet --info` in a child process with English output, requires exactly one runtime base path and version-consistent SDK files, and the compiler host (`RazorCompilerHost`) loads the SDK's Razor compiler and Roslyn in a dedicated `AssemblyLoadContext`. The host is created on first use and reused for every file; a failure is retried once and the second failure is a product error. A6 requires immutable component options with UseRoslynTokenizer=true and verifies the effective flag and modern literal parsing during initialization, with no legacy fallback. No consumer project symbol or TFM evaluation is introduced; conditional C# regions remain protected. A6 runtime verification passed (full aggregate: 216 total, 0 failed, 3 native Biome skips). The adapter reads diagnostics with their severity and validates token coverage with an advancing cursor.

The layout planner (`RazorLayoutPlanner`) computes ordered, disjoint source-span edits only at parser-proven separator positions and records protected spans with start and end mapping. `RazorLayoutVerifier` rejects a plan whose output differs from the independent reparse of the input in protected content, structural signature (element, control, directive and opaque boundaries, tag kind and name, attribute names and values in order, owning parent and child relation), required tokens or error diagnostics. The C# fragments inside code blocks are formatted syntax-only by the Workbench's own Roslyn formatter under the fixed options and verified by token and trivia equality. Encodings are decoded strictly (UTF-8 with or without BOM, UTF-16 LE/BE with BOM) and proven to round-trip before any edit.

Policy is a read-only preflight: a valid `@preservewhitespace true` in a selected source or an applicable `_Imports.razor` up to the Git root stops the run before any write. A dependent source with a malformed or undecodable applicable import is skipped when its policy cannot be checked reliably. An inaccessible or reparse-point context fails preflight; an internal adapter failure is a command failure, not a malformed-source skip.

## Gate-local review boundary

The 17 focused general semantic-review rules use deterministic, finite gate-local selection under one shared ceiling of ten distinct rule-subject obligations. Changed primary subjects rank first; at most two context-affected obligations may be admitted when a concrete related anchor changed. Deterministic rotating rule order prevents permanent first-rule priority. The nine modernization rules use a separate shared ceiling of five packages across all families, with individually judged occurrences inside each package. Bare full checks schedule no semantic work. Explicit paths authorize bounded manual inspection.

Selection is potentially biased selective inspection, not a calibrated defect-rate estimate or a population-quality certificate. Tickets bind the gate, rule/algorithm versions, eligible population, subject identity, and content fingerprint. Only explicit review acceptance persists an observation.

## Profile ownership

Committed profile state remains:

```text
.hygiene/profile.json
```

Namespaced profile artifact remains:

```text
.hygiene/profile/Hygiene.props
```

Dormant Hygiene maintains its profile-owned `Directory.Build.props` import and namespaced artifacts. It only seeds `.editorconfig` when absent; existing bytes are project-owned.

Ownership remains explicit and bounded; unrelated user content is preserved.

## Documentation subject model

Documentation rules operate on API documentation subjects rather than raw tag names:

```text
API subject
-> source declaration representation
-> resolved summary carrier
```

For positional records, the synthesized property is the subject while the matching record `<param>` is its source summary carrier. Direct `<inheritdoc/>` may satisfy the missing-summary contract without providing local semantic-review prose.

## Agent skill distribution

Each executable owns one canonical `Skill/SKILL.md` in its source tree and embeds it as a resource (`dotnet-autoformat.SKILL.md`, `dotnet-hygiene.SKILL.md`, `agenttrace.SKILL.md`). The shared mechanism lives in `src/DotNetAiWorkbench.AgentSkills/` as an MSBuild shared-source project (`.projitems`) imported by each CLI. It is compiled into the active executables (and retained in dormant Hygiene source), so no separate NuGet package or package identity is introduced.

```text
<tool>.SKILL.md (embedded, canonical bytes)
-> skill show: write those bytes to stdout only
-> skill sync --target <root>: validate frontmatter, classify <root>/<name>
   via SKILL.md + .workbench-skill.json SHA-256 ownership
   -> create / adopt / update / unchanged, or conflict (exit 3) unless --force
   -> stage SKILL.md and the manifest beside their destinations, then replace
```

Ownership is local conflict detection, not authorization. `--force` is scoped to one skill directory and rewrites only `SKILL.md` and the manifest. Sync refuses redirected managed paths, never deletes unrelated content, and never reads product configuration. The `skill` command group is dispatched before any product action, so Autoformat's positional source default, Hygiene's autonomous lifecycle and AgentTrace's event store are not reached.

## Local workbench deployment architecture

M0049 A3 removes the runtime dispatcher. Two real command-named framework-dependent apphosts, their managed files and dependencies are installed directly into each fixed directory.

```text
clean committed source
  -> publish active Autoformat + AgentTrace into owned staging
  -> compose flat channel output (identical shared dependencies only)
  -> execute both staged apphosts to verify build-info
  -> replace <root>/default or <root>/dev, not both
default commands -> PATH -> real apphost
development commands -> explicit full path -> real apphost
```

One saved root, optional invocation override, one explicit deployment selection `-Dev`. No launcher, pointer, manifest lookup, runtime protocol, revision selection or immutable archive. Common version and embedded deploymentId/sourceRevision remain diagnostic metadata. Replacement is a quiescent operator operation: move the old selected directory aside, move verified staged output into its place, restore on a caught replacement failure and remove the temporary old directory after success. No runtime resolution check, automatic migration or persistent PATH edit. Historical launcher files are left untouched; operator replaces PATH entry. See README for the procedure.

Hygiene is excluded from active solution, deployment and registry. Release candidates still use their separate exact-artifact manifest; that is not runtime dispatch. No automatic self-update or package publication.

## Workbench release architecture

```text
Directory.Build.props (WorkbenchVersion, channel and sequence rules; SDK Version/InformationalVersion)
-> registry.psd1 (tool project, focused tests, qualification script; discovery of PackAsTool projects)
-> MSBuild evaluation (PackageId, Version, ToolCommandName) for one channel
-> prepare (clean checkout, fresh solution build, focused tests, pack to staging, exact-package qualification)
-> manifest.json (complete, immutable candidate inventory; written last)
-> publish (verify everything before any push; per-package durable outcome record; one explicit feed)
```

The numeric version is authored once in source and every distributable project inherits it; no tool declares its own release version. A candidate's identity is the evaluated `Version`, which the release script cross-checks against its own channel expectation, so the packed nuspec, the CLI's `--version`, and the manifest agree. The default channel is prerelease; the stable channel is a separate explicit switch on both preparation and publication, and a manifest's mode must match that switch.

Release mechanics are common and declarative. A registered tool contributes data (its project, its tests and its qualification script) and nothing else; the orchestrator never branches on tool names. Shared source (`AgentSkills`) is compiled into each tool and its focused suite is part of every candidate, so changing shared source requires rebuilding and requalifying every tool, which the all-tools preparation always does.

Qualification is exact-artifact: each tool is installed from a feed containing only its candidate package, into an isolated tool path with an isolated NuGet cache, and invoked by its installed shim. The installed version, help text and embedded skill bytes are compared with independent expectations from the candidate commit. Each result is bound to the exact package SHA-256, package identity and candidate source commit, and preparation and publication both refuse any result whose bindings differ. Publication consumes the qualified bytes and never rebuilds, so a later rebuild cannot change what was qualified.

Publication is non-atomic by nature and is therefore modeled as resumable state. Each package outcome is stored durably under the candidate, bound to the manifest hash, source commit and feed identity. Only confirmed outcomes are skipped on resume; an interrupted remote attempt is treated as ambiguous rather than re-pushed blindly. Remote reconciliation requires evidence that names the exact package bytes, feed and manifest. A conflicting or ambiguous outcome stops publication until an operator reconciles it; the tooling never overwrites a package, never skips duplicates silently, and never bumps the version to resolve a conflict. Credentials are supplied through the environment for the duration of one push and are not recorded anywhere.

Tags and GitHub releases are deliberately outside the tooling. They are an operator-authorized finalization after complete publication, so no release preparation or validation step mutates remote state.

## Model boundary

Repository/session/rule modularization introduces no model call.

Semantic review continues to use the external caller/frontier escalation contract.
