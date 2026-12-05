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
-> C# syntax/readability canonicalizer (normalize only)
-> approved SDK style pass, then whitespace (normalize only)
-> syntax layout stabilization (normalize only)
-> clean Git checkpoint / HEAD and index verification
-> explicit incomplete report on failure; agent-owned recovery
```

The GitHub repository name is historical; the root solution is the workbench monorepo. Autoformat is independently executable and has no reference to Hygiene profile, review, audit or index code. Transitional Hygiene delegates formatting to Autoformat and retains its semantic-review capabilities.

The workbench solution is `DotNetAiWorkbench.slnx`; the historical GitHub repository name remains unchanged. `dotnet autoformat` owns its fixed mechanical policy and source transforms. `dotnet hygiene` delegates formatting to Autoformat and keeps its independent profile/lifecycle and semantic-review host. The Autoformat command session contains only target discovery, SDK project context, source syntax and Git checkpoint operations; it does not construct compilations or semantic-review facts.

`agenttrace` is a separate local event-only CLI with no references to Autoformat or Hygiene and no process execution path. Each recording call appends one caller-keyed event with UTC time, session and optional actor. Session/actor lifecycle labels are annotations, not state. Ordinary command starts preserve exact command text and its SHA-256 fingerprint; sensitive command starts and ends preserve only the unkeyed fingerprint, sensitivity flag, optional caller label and applicable outcome. Sensitive commands have no inferred or supplied command name; `--name` is reserved for declared operations. Read-time pairing matches by session, actor, fingerprint or operation name, and optional caller label; overlapping identical starts pair FIFO with ambiguity disclosed. Under the JSONL writer lock, appends discard a malformed partial final record while preserving prior complete records and emit a stderr warning; syntactically valid unterminated JSON is preserved and separated before the next event. Default per-session JSONL and configured SQLite WAL retain the same raw event schema, while explicitly configured local absolute paths allow repositories to share a store. Reports and exports distinguish stored events from pairing/timing interpretations and label all command activity as agent-reported.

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
RewriteEngine
  resolve eligible SDK project source
  source-only syntax/readability canonicalization (normalize)
  invoke approved dotnet format style/whitespace phases
  reapply syntax layout rules after SDK whitespace (normalize)
  report syntax proposals, SDK changes, paths and notices
```

`dotnet autoformat format` runs SDK whitespace formatting only. The default command and `normalize` apply all nine opinionated modernization families and readability rules, run approved SDK style and whitespace phases in solution/project batches, then reapply final syntax layout and retained-comment stabilization. It does not request target compilations, run builds/tests or require equivalence; the implementing agent repairs build consequences. Autoformat has one direct mutation path and no formatter check-only or changed-files mode. For read-only semantic inspection use `dotnet hygiene check`; for CI verification use a disposable clean checkout and inspect the mutator's Git diff.

Mutating operations use a clean Git checkpoint and leave an inspectable worktree on failure:

```text
resolve eligible targets (one pruned discovery that skips reparse points, one owner index)
-> snapshot HEAD/index and selected sources
-> plan solution/project batches
-> explicit dotnet restore per distinct root (unless --no-restore; failure stops before mutation)
-> verify HEAD/index and selected sources are unchanged by restore
-> run SDK style and whitespace phases with --no-restore
-> single final read/write pass per file
-> verify HEAD/index; report observed edits or incomplete state
```

Restore ownership: Autoformat performs the restore itself, once per root, before any mutation. SDK phases then run with `--no-restore`, so the restore boundary is explicit and observable. If restore edits a selected source or changes HEAD/index, the run stops before any formatter runs and leaves the worktree for inspection; the pre-restore snapshot is never written over such a change. When a HEAD checkpoint exists, failure to read HEAD or the index stops the run; it is never treated as an empty tracked state.

Execution metrics (`--metrics <path>`) are an opt-in local record over this flow. See [specs/EXECUTION-METRICS.md](specs/EXECUTION-METRICS.md). Metrics never change stdout or the exit code. For local deployments, the optional provenance fields come from the same executing-assembly metadata as `--build-info`.

No automatic commit, reset, clean, or rollback occurs. Recovery is explicit and agent-owned.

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

The workbench's normal consumer distribution is local binary deployment, not package installation. The deployment manager is explicitly invoked from a workbench source checkout; the product CLIs are not deployment managers and never discover, install or restart for newer releases.

```text
configured source checkout (clean committed Git revision)
  -> SDK publish (framework-dependent native apphosts; one directory per tool)
  -> private staging under WORKBENCH_HOME
  -> complete immutable deployments/<id>/ (relative-path manifest, compiled provenance)
  -> explicit activation (atomic active.json pointer)
configured bin/ native launchers
  -> validated WORKBENCH_REVISION override, otherwise active.json
  -> absolute selected product apphost
```

The existing common tool registry is the source of product project identities for both deployment and optional release. All tools publish from one source commit; never mix independently resolved tool revisions or overwrite files of a completed deployment. A deployment ID includes full source SHA and a unique suffix, not a semantic version increment. A manifest records ID, source commit, version, schema and relative executable locations. Build-info embeds the same provenance in each product; it is not inferred from PATH or an environment label. Do not include machine-specific paths in the manifest or build-info.

Installation is anchored to the explicitly configured, trusted local root. Basic checks prevent accidental source overlap and reuse of obviously unrelated directories. This is not a security or tamper-resistance boundary; no adversarial manifest or filesystem protection is promised. The installed launcher protocol is identified by the existing ownership marker's schemaVersion (1) and owner, with expected launcher files present. Compatible launchers are reused unchanged across checkout paths and source revisions; publish them only for a fresh installation. An incomplete launcher or unsupported protocol requires explicit repair or a fresh root. The stable native launchers in bin dispatch by executable name and selected product path, inherit cwd, environment and streams, wait in the foreground and return the product exit code. Complete candidate checks are performed on deployment/activation, not every invocation. Missing/invalid selected state produces stderr diagnostics and nonzero exit; no fallback to another binary or source build. Normal execution never writes deployment state.

Activation is an explicit serial operator operation and atomically publishes a pointer only after validating the complete candidate. Simultaneous activation writers are not a supported operating requirement. Running commands retain their chosen revision. Session overrides are process-local and inherited only by children; a pinned session does not follow later activation. No automatic cleanup, restart, polling, fetch or activation on merge. Failure leaves an earlier complete default usable; rollback selects a previous complete revision. A separate hotfix worktree publishes a candidate without mutating the shared default. The operator owns explicit activation; planner owns material semantics.

The release infrastructure below is the fallback and intended public distribution path, not a prerequisite for local deployments. It retains explicit package qualification and publication, with the same no-self-update rule in the resulting binaries.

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
