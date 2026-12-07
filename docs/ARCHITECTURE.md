# Architecture

## System shape

```text
DotNetAiWorkbench.slnx
├── dotnet autoformat -> Autoformat engine -> SDK project/Git services
├── dotnet hygiene (transitional) -> review/profile host -> Autoformat engine
└── agenttrace -> append-only event stores -> deterministic pairing/report projections

legacy check/bootstrap/update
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

The GitHub repository name is historical; the root solution is the workbench monorepo. Autoformat is independently executable and has no reference to Hygiene profile, review, audit or index code. Transitional Hygiene delegates formatting to Autoformat and retains its semantic-review capabilities.

The workbench solution is `DotNetAiWorkbench.slnx`; the historical GitHub repository name remains unchanged. `dotnet autoformat` owns its fixed mechanical policy and source transforms. `dotnet hygiene` delegates formatting to Autoformat and keeps its independent profile/lifecycle and semantic-review host. The Autoformat command session owns target discovery, language-specific SDK/project and native tool context where needed, source syntax, snapshots and Git checkpoint operations; it does not construct compilations or semantic-review facts.

`agenttrace` is a separate local event-only CLI with no references to Autoformat or Hygiene and no process execution path. Each recording call appends one caller-keyed event with UTC time, session and optional actor. Session/actor lifecycle labels are annotations, not state. Ordinary command starts preserve exact command text and its SHA-256 fingerprint; sensitive command starts and ends preserve only the unkeyed fingerprint, sensitivity flag, optional caller label and applicable outcome. Sensitive commands have no inferred or supplied command name; `--name` is reserved for declared operations. Read-time pairing matches by session, actor, fingerprint or operation name, and optional caller label; overlapping identical starts pair FIFO with ambiguity disclosed. Under the JSONL writer lock, appends discard a malformed partial final record while preserving prior complete records and emit a stderr warning; syntactically valid unterminated JSON is preserved and separated before the next event. Default per-session JSONL and configured SQLite WAL retain the same raw event schema, while explicitly configured local absolute paths allow repositories to share a store. Reports and exports distinguish stored events from pairing/timing interpretations and label manual command activity as agent-reported. Native hook registration (M0041) adds one explicit, optional source without a new event family or persistent registry: `agenttrace ingest claude|codex` reads one documented hook payload from stdin, maps it through a small provider-specific parser onto the existing vocabulary, and appends it with `source` and `invocationId` metadata. Hook pairs correlate by exact native invocation within the logical session and never match manual events; compaction pairs first in, first out inside the native session scope. Routing uses the payload working directory's Git root and an adopted-repository check, sessions and actors come from inherited launch keys or the native session, and the default capture policy stores fingerprints only. Ingestion is synchronous, never prints decisions, never exits 2 and never executes or alters recorded activity. `agenttrace hooks install|status|uninstall claude|codex` edits only the exact AgentTrace handler groups in the user's runtime configuration and preserves everything else.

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

Hygiene review commands use their own session substrate. Autoformat maintains a narrower repository session with project/document mapping, source syntax and Git checkpoint operations only.

Hygiene's expensive external operations are explicit command-scoped dependencies (`HygieneDependencies`, M0036): typed repository facts (`RepositoryBoundary`, with the real Git adapter as the only place Git commands are built and decoded and the remote-default base policy in `RepositoryReferences`), an MSBuild evaluation runner decoded into typed evaluations (`MSBuildEvaluationAdapter`), a Roslyn project acquisition, a formatter operation seam keyed by repository root, a `dotnet` process seam for formatter verification and external tool discovery, and a detached-process seam for the external tool replacement helper. The production value binds the real `git`, `dotnet` and MSBuildWorkspace adapters; tests bind scripted repository facts, controlled SDK evaluations, formatter outcomes, recorded process identities or in-memory Roslyn projects while running the same product logic. A `RepositorySession`, `HygieneEngine`, profile manager or audit engine receives these by constructor and never reads a process-global override. The CLI composes them per invocation (`CliInvocation`: output an Controlled Roslyn projects are described explicitly (`ControlledProjectGraph`: identities, real source and analyzer-configuration documents, project references, preprocessor symbols and nullable setting) and compile against a small reference-pack set (`ControlledReferences`) rather than the runtime's whole implementation set, so the compilation a controlled test sees is one the test states.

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

The Hygiene profile owns mandatory analysis infrastructure and StyleCop prohibition. Autoformat independently owns the fixed mechanical `.editorconfig` block and validates its effective settings; Hygiene does not project or adopt mechanical rule settings.

## Rewrite architecture

The SDK supplies whitespace formatting and allowlisted style fixes. Autoformat's syntax canonicalizer directly handles the selected modernization and readability policies.

```text
C# pipeline (inside AutoformatCoordinator.RunPrepared)
  resolve eligible SDK project source (explicit files use their nearest project first)
  validate the effective policy of the selected eligible sources (standalone mutation)
  source-only syntax/readability canonicalization (normalize; one parse shared per file, parallel computation)
  invoke one combined root dotnet format per batch (normalize) or whitespace per batch (format)
  reapply syntax layout rules on fresh post-SDK bytes (normalize; parallel computation, ordered publication)
  report syntax proposals, SDK changes, paths and notices
```

For C#, `dotnet autoformat format` runs SDK whitespace formatting only. The default command and `normalize` apply all nine opinionated modernization families and readability rules, run one combined SDK root invocation per batch (SDK whitespace plus the allowlisted style diagnostics IDE0011, IDE0036, IDE0040, IDE0090, IDE0034 and IDE0037; IDE0004 and IDE0005 are retired), then reapply final syntax layout and retained-comment stabilization. Custom syntax work uses each project's effective parse options. File-local computations run with a bounded worker count and their results are published in stable path order. It does not request target compilations, run builds/tests or require equivalence; the implementing agent repairs build consequences. Autoformat has one direct mutation path and no formatter check-only or changed-files mode. For read-only semantic inspection use `dotnet hygiene check`; for CI verification use a disposable clean checkout and inspect the mutator's Git diff.

M0042 introduced an opt-in Biome pipeline; M0044 adds built-in Razor to the same coordinator. `AutoformatCoordinator` owns the standalone selection: it classifies explicit paths, applies the adoption decision table (canonical root `biome.json` adopted by `init --biome` (root `files.includes` negative exclusions preserved on explicit current-policy adoption/repair and honored by selection, M0046 A1; no legacy migration); nested configuration on a selected target's ancestor path is a conflict; the repository-local Biome 2.6.10 native executable is resolved from `node_modules` only), and performs all preflight before any write. C# selections keep the existing C# phases unchanged, including their restore and SDK contracts, now run by the same coordinator lifecycle. Biome-only and Razor-only selections never acquire C# project context. Mixed selections run C# → Razor → Biome within one shared clean checkpoint; each phase is constrained to its eligible sources, with pending/completed/context byte guards and tracked-change checks. M0046 A1 retains selected-scope excluded Biome context independently of native work, even if only C# or Razor executes; correction verification pending. Biome targets are tracked regular files only, from `git ls-files`, excluding symbolic links, submodule gitlinks and the fixed generated, lockfile, vendor and workbench-control locations. Each native invocation is one `format --write` or `check --write` with an absolute `--config-path`, explicit `./`-prefixed paths and no shell; batches are ordinal and bounded at 24,000 UTF-16 code units. A batch succeeds only when its exit code is zero and its summary reports exactly its file count, because native Biome can silently skip an ignored explicit path with exit code zero.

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

The product may maintain narrowly delimited integration points in repository-standard files such as root `Directory.Build.props` and `.editorconfig`.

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

Each executable owns one canonical `Skill/SKILL.md` in its source tree and embeds it as a resource (`dotnet-autoformat.SKILL.md`, `dotnet-hygiene.SKILL.md`, `agenttrace.SKILL.md`). The shared mechanism lives in `src/DotNetAiWorkbench.AgentSkills/` as an MSBuild shared-source project (`.projitems`) imported by each CLI. It is compiled into every executable, so no separate NuGet package or package identity is introduced.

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

The workbench's local distribution is an explicitly updated default channel and an optional shared development channel. The three product CLIs never discover or install updates. They remain independent of distribution except for compiled build provenance.

```text
clean committed source checkout
  -> SDK publish (one complete immutable directory per deployment)
  -> default deploy: atomically replace active.json
  -> dev deploy:     atomically replace dev.json
bin/ native launchers (protocol 3; root = parent of bin, read from the launcher's own location)
  -> leading --workbench-dev argument (per invocation): dev.json; otherwise active.json
  -> no Workbench environment variable is read (WORKBENCH_HOME, WORKBENCH_DEV, WORKBENCH_SOURCE, WORKBENCH_REVISION)
  -> selected deployment manifest -> absolute product apphost
```

Use the existing common registry, staging/publish and manifest schema 1. Deployment ID (full source SHA + unique suffix) identifies a build, not a public selection input. Both pointers use the same schema-1 JSON shape, each naming one complete deployment. Separate fixed pointer filenames, no arbitrary revision override, no channel catalog. Deploy changes exactly one channel, only after all three apphosts are built and verified; it does not consult the calling process's selection. It never overwrites a completed directory. Keep old directories until an operator elects to remove unused ones; no automatic deletion while commands might run. Recovery is an explicit redeploy of known-good source, not historical revision activation.

Installation protocol 2 uses the existing ownership marker with schemaVersion 2 and owner DotNetAiWorkbench; manifest and pointer schemas remain 1. A protocol-1 launcher is not compatible. Deploy rejects an older root without modifying it; the documented one-time operator migration uses a fresh root and updates local configuration/PATH. Reuse protocol-2 launcher files across checkouts. No self-update, in-place launcher replacement or migration service. Retain basic accidental-overwrite safeguards, trusted local filesystem assumptions, and current foreground argument/cwd/stdio/exit forwarding. Only selected product resolution per invocation, no full verification of all products per command. Invalid selector or absent selected channel fails explicitly on stderr with exit 70; never fall back. The default does not require the dev pointer. The dev channel is shared/mutable: concurrent workbench development coordination is an operator concern, not a new isolation mechanism. Running processes retain the already chosen executable.

Product version, build-info, metrics provenance, profile lifecycle, AgentTrace storage and command contracts, Autoformat policy and NuGet release qualification remain unchanged. No new executable, background service, agent integration or plugin runtime. The provider planning extension is plain Markdown; consumer adoption is explicit and independent of deployment.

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
