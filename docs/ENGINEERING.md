# Engineering

## Repository self-hosting policy

The repository is English. Existing `.hygiene/` profile/configuration and ordinary SDK analyzer settings remain; Hygiene self-host execution is dormant. Autoformat owns its custom formatting and does not read Hygiene review configuration.

## Workbench monorepo

The root solution `DotNetAiWorkbench.slnx` builds the two active products, Autoformat and AgentTrace, their shared code and three active test projects. Hygiene Core/CLI and its two test projects remain in source but are outside active builds, routine validation and distribution. Autoformat is independent of Hygiene. Ordinary development uses affected authoritative validation scripts; packaging and installed-consumer qualification belong to an explicitly authorized release.

AgentTrace is a separate independent executable and focused TUnit test project. Its implementation does not reference Autoformat or Hygiene. For focused source validation, use `eng/agenttrace/validate.ps1` and its `-Class`/`-Method` selectors; tests run the CLI against disposable local repositories. Repository config schema 2 selects JSONL or a named operator-local SQLite mapping and controls command capture. Manual and native capture share the policy; manual `--sensitive` only reduces it. SessionStart binds a durable provider-native route to the adopted repository and destination; subsequent callbacks use that route despite cwd changes. Unknown sessions skip quietly, while a known callback can be recorded without usable cwd. Mismatch evidence is true-only and contains no path. SQLite checks mapped database identity, and only first-use performs schema initialization. Native AOT JSON uses generated metadata for persisted events, routes, token cursors, exports, build info and shared execution metrics; dynamic report/SQL rows use explicit JSON values. Analytical reporting (M0051) remains covered by the focused report families. Installed NuGet tool packaging and consumer qualification remain separate release work through `./eng/release.ps1` (see M0035 below).

Provider-native token accounting (M0053) extends the same hook and analytical path. `TokenUsageTests` exercises Claude request snapshot replacement, Codex response-level `token_usage_record` accounting, replay/retry, partial-line completion, concurrent callbacks and SQLite persistence. `NativeHookTests` covers Stop registration alongside preservation of unrelated groups and existing hook behavior. Provider readers run only on session, stop, subagent-stop, compaction and session-end boundaries; ordinary tool callbacks never open transcripts. State is incremental and stored under local application data using a hashed configured-store key. Stored event data contains only allowlisted counters, bounded provider metadata, capture quality and sanitized reason codes. `claude_usage` resolves snapshots before report selections, `codex_usage` stores additive `payload.usage` per native response identity, and `token_captures` records observation/diagnostic quality; cumulative Codex fields and legacy `token_count` values do not add consumption. Raw event/export history retains recorded observations. `report tokens` queries these tables through `AnalyticalDatabase` like ad hoc SQL. Focused checks during implementation use `eng/agenttrace/validate.ps1 -Class <actual class>`; the milestone's final gate is one complete affected AgentTrace validation after scoped Autoformat normalization.

Agent Skill support is shared across the CLI sources through the shared `src/DotNetAiWorkbench.AgentSkills/` source project. Its focused TUnit project `tests/DotNetAiWorkbench.AgentSkills.Tests` compiles the mechanism directly for deterministic ownership, conflict, force, redirection and staging tests, and it runs each active built CLI as a child process for exact `skill show` bytes, relative and absolute `skill sync` roots, idempotence, coexistence, Git non-mutation and command routing. Run it with `.\eng\agentskills\validate.ps1` (or a selection with `-Class`/`-Method`); its project references build the two active CLIs that the suite runs as child processes. Local packaging is a manual disposable check (`dotnet pack` a CLI and `dotnet tool install --tool-path` from a scratch feed); it is not a release gate.

## Baseline

```text
Windows 11
.NET 11 SDK line
SDK-default C#
PowerShell
System.CommandLine
TUnit
Roslyn/MSBuild project-aware loading
```

No GitHub Actions/workflows.

## Agent entrypoint

`AGENTS.md` is stable repository-level routing. It must not point at one current/completed milestone or duplicate a milestone execution contract.

Milestone-specific scope, constraints, evidence requirements, and completion instructions belong in the active milestone, its `.execution/` ledger, and the execution prompt.

## Rule source layout

Production rules live below `src/DotNetAiCodeHygiene.Core/Rules/`.

Use family folders:

```text
Rules/
  Documentation/
  SemanticReview/
  Readability/
  Architecture/
  Profile/
```

Shared rule execution/catalog types may live directly under `Rules/`.

Use one production rule module per source file. Shared family facts/helpers may use separate files in that family. Do not create category bucket files containing several unrelated production rule implementations.

When adding or modifying a rule, the normal locality path is:

```text
open the rule file
-> see its descriptor and fixed interface text
-> see or follow its evaluator
-> follow only clearly named shared facts/helpers when needed
```

Rule-specific fixed presentation text belongs to the rule file as plain C# constants/static data where practical. This includes descriptor purpose, finding templates, review questions/rubric text, and rule-specific reviewer/escalation wording.

Do not introduce `.resx`, localization infrastructure, generated metadata, a generic message registry, attributes/reflection, or a rule-definition DSL merely to centralize strings.

Truly generic product/host text remains with the shared mechanism that owns it.

## Architecture test seams

Architecture tests should prove behavior through small internal seams rather than implementation-shape assertions alone.

Useful focused seams include:

- a test rule supplied to the rule runner without editing production orchestration;
- a test rewrite supplied to the rewrite runner without editing a command switch;
- observable session factories/counters proving expensive project/compilation/fact creation is lazy and reused within one command session;
- a test fact provider proving one computation is shared by multiple consumers;
- targeted fixture runs proving reporting scope remains narrower than readable project context.

Do not introduce production plugin discovery or a DI framework solely to obtain these seams.

Physical source-layout requirements are validated by repository/source review plus normal compilation/tests; do not build a runtime architecture framework merely to enforce folders.

## Semantic-review software validation

For semantic rules, separate **deterministic candidate/review-work correctness** from **external agent judgment**. The first is tested as software; the second is not an automated acceptance oracle. This boundary is binding when planning milestone evidence and implementing tests. See [Project Guidance](PROJECT-GUIDANCE.md) and the supporting [Verifiable Review Work](research/VERIFIABLE-REVIEW-WORK.md) research.

Required software evidence, as applicable to the rule and milestone, includes:

- Roslyn eligibility, exclusions, exact mechanical predicates, source spans, semantic-symbol identities and stable population/fingerprints;
- accurate surrounding source and cross-project context, truthful questions, escalation metadata and correct isolation of independent rule findings;
- changed/explicit/full/zero-work gate behavior; deterministic bounded allocation; rechecks and stale/invalidated acceptance; no unwanted change to unrelated populations;
- installed-tool behavior when the milestone requires consumer-surface acceptance.

Small controlled C# snippets or isolated fixture repositories **are appropriate** for these deterministic properties. A compiler fixture proving that a candidate exists is not proof that its design is defective.

Do **not** add synthetic `good code`/`bad code` corpora whose asserted outcome is an LLM's subjective semantic verdict. Do not repeatedly run model judgments as deterministic regression tests; such verdicts depend on real project context and vary across models, prompts and runs. Do not require precision/recall, model consensus, a fixed 'gold' label or a semantic benchmark score to close software acceptance.

Optional real-repository semantic assessments are **investigative**, not ordinary Core/CLI tests or milestone gates unless specifically planned to answer a material policy question. Record real changes, scope, provenance, observed actionable versus legitimate/no-change outcomes, review effort, overlap, uncertainty and evidence limitations; do not claim repeatable model truth or population-wide accuracy. A concrete detector defect discovered during exploration should produce a deterministic regression for that defect, not a frozen LLM judgment.

During broad parallel rule implementation, use focused tests while editing and the milestone-declared checks at completion. Use focused selections while editing, and run the complete tool validation only when the active milestone or release boundary calls for it, without re-running unrelated full validation after every rule. Reconcile planner-seeded material obligations for completeness; focused checks should credibly verify behavior without requiring a separate evidence case for each obligation.

## Profile fixtures

Use isolated SDK-style Git repositories covering:

- no profile marker/artifacts;
- clean bootstrap;
- existing root `.editorconfig`;
- existing root `Directory.Build.props`;
- project-level override of profile props;
- nested EditorConfig override of required IDE rule;
- `TreatWarningsAsErrors=true`;
- non-empty `WarningsAsErrors`;
- direct StyleCop package reference;
- central package-management StyleCop reference;
- effective StyleCop analyzer input;
- profile-owned artifact drift;
- malformed/conflicting managed-section/import state;
- bootstrap/update idempotence;
- fault/cancellation before commit.

Tests must prove unrelated existing `.editorconfig`/MSBuild content is preserved.

## Documentation fixtures

Use Roslyn/project-aware C# fixtures for:

- ordinary type/member summaries;
- direct `<inheritdoc/>`;
- inheritdoc plus explicit invalid prose;
- record and record-struct positional properties;
- normal method parameters with zero/some/all `<param>` tags;
- parameter/type-parameter mismatch and duplicates;
- `paramref`/`typeparamref` mismatch;
- optional returns/value/exception structures;
- inline `<see/>` before sentence punctuation;
- excluded elements such as `<example>`;
- semantic review population for ordinary and record-property summary carriers;
- independent quality and German-language review batches when both are enabled.

The documentation-subject/carrier fixture set is the primary shared-fact regression surface.

## Effective configuration

Profile validation must exercise effective MSBuild/analyzer configuration, not merely string-match generated files.

The dormant Hygiene v3 profile governs analysis infrastructure (`AnalysisLevel=11`, built-in analyzer enablement, build-time code-style enforcement and StyleCop policy). It no longer enforces structural or mechanical EditorConfig conformity. Autoformat's C# normalize preflight checks explicit effective incompatible preferences using Roslyn; see `docs/specs/REWRITES.md`. SDK-only formatting honors native preferences.

Do not introduce `latest` AnalysisLevel in the supported profile.

## Severity testing

Prove:

```text
required IDE rules -> effective error
profile emits no unrelated severity overrides
TreatWarningsAsErrors=true -> finding
WarningsAsErrors non-empty -> finding
```

User per-rule severity configuration for unrelated diagnostics is not a profile violation unless it weakens one of the fixed v3 profile diagnostics.

## Mutation validation

Bootstrap/update retain atomic per-file metadata replacement. SDK source formatting uses a clean Git checkpoint and index/HEAD stability checks. Failure leaves any completed edits inspectable; recovery is agent-owned and no rollback is claimed.

Profile mutation and source rewrite semantics remain independently regression-covered.

## Validation topology

| Depth | Target | Locus |
|---|---|---|
| Tier 1 | rule runner/catalog/session/facts/result materialization + Core behavior | Windows 11 + .NET 11 |
| Tier 1 | built CLI process | Windows 11 + .NET 11 |
| Tier 3 | isolated SDK-style Git fixture repositories, including full/explicit/changed scope and rewrite commands | Windows 11 + .NET 11 + Git |
| Tier 4 | exact current locally packed/installed tool | isolated Windows consumer repository |
| Tier 2 | complete repository | `./eng/validate.ps1` |
| Documentation | architecture/spec consistency | repository review |
| Human | modularity/BORING architecture, locality, and behavior preservation | project owner/delegate |

Tier 4 for active tools runs the exact installed candidate packages for Autoformat and AgentTrace through `eng/release.ps1`. The historical Hygiene qualification script is retained but no active release invokes it.

M0027 keeps ordinary Autoformat feedback inexpensive: `./eng/autoformat/validate.ps1` builds the Autoformat CLI and runs its focused test project. Package and installed-consumer qualification for release work is `./eng/release.ps1`; it is not an implementation milestone gate. Hygiene and aggregate validation scripts remain available for their own declared purposes.

## Validation workflow

Validation has four distinct uses; the required evidence comes from the active milestone, not from a single default depth:

- **Development feedback** is a quick, affected check used to guide the current change. A focused selection proves only the tests it ran and is never complete-suite evidence.
- **Investigative execution** includes historical simulations, profiling, scale checks and experiments. Run these only when the investigation calls for them; they are not ordinary regression tests or milestone gates unless the milestone explicitly declares them. Explicit Stress tests are an example: they run only when named (see "Stress and scale verification" under M0019 below).
- **Milestone acceptance** performs the checks declared by the ready milestone. Completion requires those declared checks, not every historical suite or consumer scenario. If a milestone explicitly requires a full suite or installed-consumer validation, that check remains mandatory. Reconcile planner-seeded material obligation IDs for completeness and truthful disposition; do not require an evidence-case registry, one test or receipt per obligation, or infer full-suite validation from focused checks.
- **Release qualification** is the coordinated M0035 path `./eng/release.ps1`, which prepares and qualifies a complete candidate. `./eng/validate.ps1` is the ordinary development aggregate; it builds, tests and self-checks but does not package or install tools. Every invocation runs its checks; nothing is cached or reused between runs.

The development aggregate runs Autoformat, AgentTrace and AgentSkills validation, the README lifecycle policy and the repository diff-whitespace check, in order, and stops at the first failure:

```powershell
./eng/validate.ps1
```

Each active tool and the dormant Hygiene development entrypoint use the same authoritative selection vocabulary: `eng/autoformat/validate.ps1`, `eng/hygiene/validate.ps1`, `eng/agenttrace/validate.ps1` and `eng/agentskills/validate.ps1`. Implementers use these scripts for every repository test run, including focused runs. Do not construct raw `dotnet test` commands. Run `-Help` on any of them for its project aliases:

```powershell
./eng/autoformat/validate.ps1 -Help
./eng/agenttrace/validate.ps1
./eng/agentskills/validate.ps1
```

Active project aliases are derived from the release registry (`eng/release/registry.psd1`); the explicit dormant Hygiene wrapper supplies its own `Core` and `Cli` paths without registering a package. `-Class` takes an exact class name or a namespace-qualified class name. The shared executor resolves a short name against the test assembly's own discovery before running anything: if two classes in the project share that short name, the command refuses, even when `-Method` is given, and lists the namespace-qualified names to use. A qualified name selects exactly that class, for example `./eng/hygiene/validate.ps1 -Project Core -Class DotNetAiCodeHygiene.Core.Tests.LifecycleTests`. `-Method` requires `-Class` and selects every case of that method. Wildcards and filter expressions are rejected. An unknown project, class or method, a selection that runs zero tests, a build failure and a test failure all return a nonzero status. `./eng/validate-readme.ps1` and `./eng/check-diff-whitespace.ps1` can also be run directly. `eng/validate-self-host.ps1` is dormant and never part of routine validation.

A focused selection proves only the tests it ran and is never complete-suite evidence. Release preparation runs the same test-execution mechanism over every registered test project and the shared AgentSkills suite, unfiltered, after its fresh solution build.

### Hygiene test ownership and categories (M0036)

Dormant development reference; do not run Hygiene tests for ordinary active-tool changes.

M0052 update: the Hygiene suite was simplified for the read-only scanner. Unit: `LocalityTests` (per-rule locality on in-memory projects via `Scenario`, including cross-file relationship, deletion, occurrence and shared-relationship-fact cases in `LocalityTests.Relationships.cs`), `RuleBehaviorTests`, `ChangeAcquisitionUnitTests` (scripted Git, constant four processes), `ConfigurationUnitTests`, `ExternalCommandObservationTests` and CLI `CliUnitTests`. Interop: `GitInteropTests` (real divergent-history Git with observed process counts) and `SdkInteropTests` (real project references and a real-Git deletion-only delta). Gate: one built-CLI process on a disposable SDK repository. Descriptions below that mention lifecycle, audit, gate-local review, modernization or scripted-repository tests are historical.

Hygiene tests carry one primary native TUnit category: `[Category("Unit")]`, `[Category("Interop")]`, `[Category("Gate")]`, or `[Category("Stress")]` with `[Explicit]`. A homogeneous class may declare its category at class level; otherwise each method declares its own.

- **Unit** runs product logic on controlled external outcomes. `ControlledDependencies` (Core.Tests, linked into Cli.Tests) scripts the Git outcomes a fixture needs, fails any unscripted Git command or SDK evaluation, and supplies real in-memory Roslyn projects whose analyzer-config documents come from the fixture's `.editorconfig` files. Unit tests do not start a process.
- **Interop** runs one real fixture per expensive boundary. `GitInteropTests` uses one disposable repository (base, diverged feature and main-only commits, staged, working-tree, untracked, deleted, renamed and spaced paths) with the real Git adapter, a checkpoint reread after real index and HEAD changes, and `check-ignore` semantics; no SDK. `SdkInteropTests` uses one shared SDK repository with two projects (a project reference, conditional symbol, Compile Remove, nested EditorConfig, Debug and Release imported properties, defining sources, central package and path-analyzer items, excluded source and above-root exclusion), built once per process and never mutated. `CliNormalizationInteropTests` runs exactly one real Autoformat normalize pass on one small committed SDK project. `GateTests` runs one built CLI check against a committed repository.
- **Gate** is the one representative composed path: `GateTests` runs the built Hygiene CLI as a process against a committed SDK repository and checks JSON output, exit status and that source, HEAD and status are unchanged.
- **Stress** is explicit only; see "Stress and scale verification" below.

Selectors for the Hygiene wrapper:

```powershell
./eng/hygiene/validate.ps1 -Category Unit
./eng/hygiene/validate.ps1 -Project Core -Category Interop
./eng/hygiene/validate.ps1 -Project Cli -Category Gate
```

`-Category` is mutually exclusive with `-Class` and `-Method`. An unfiltered run includes every routine category and excludes Stress. A category selection fails when it runs zero tests overall, or when a project named with `-Project` runs zero tests; a project without matching tests is acceptable inside an overall selection. Stress runs only when its class is named explicitly (`-Project Core -Class ExhaustiveAuditStressTests`). The category filter is applied by the pinned runner's native tree-node filter, and the test assembly is resolved from the evaluated build output (`TargetPath`), not by picking the newest matching DLL.

Test model (M0036, amendment A1). Unit tests run product logic on controlled external boundaries and never start Git, an SDK evaluation, a formatter or a `dotnet` process; any unscripted call fails the test. Repository facts are declared per scenario by `ScriptedRepository`, and SDK evaluation is supplied by `ControlledDependencies`. Roslyn projects are built from an explicit description by `ControlledProjectGraph` (project identities, real source and analyzer-configuration documents, project references, preprocessor symbols, nullable setting and a named reference set). `ControlledReferences` loads a small framework reference set, or the ASP.NET Core set for fixtures that declare `FrameworkReference Microsoft.AspNetCore.App`, for the controlled project's target framework (`net11.0` by default), from the newest installed reference-pack version that provides that framework in every required pack under the dotnet installation hosting the running SDK and runtime. It is loaded once per process and fails closed when no installed pack provides the framework; the runtime's own version is not assumed to match. Unit families: `LifecycleTests`, `GateLocalReviewTests`, `GateScriptedTests`, `M0005EvidenceTests`, `GitBoundaryUnitTests`, the Roslyn, modernization and M0025 checks (including the cross-project relationship checks with a missing-reference negative edge), `M0025BehaviorRuleTests`, every Cli workflow family, `CliFormatterForwardingUnitTests`. Interop includes `HygieneFormattingInteropTests` (production Hygiene-to-Autoformat delegation with real Git and SDK, disposable repository). Gate: `GateTests`. Stress: `ExhaustiveAuditStressTests` (explicit only).

Historical (M0020): the pinned 0.9.0 previous-version package was immutable test input; it is not part of the current ordinary aggregate. Its optional cache is outside the repository and is keyed by pinned commit/tree, exact SDK version, package ID and version; a sidecar records and rechecks its SHA-256. Reuse requires this identity and content verification. Missing, malformed or changed cache evidence triggers clean worktree reconstruction. Release candidates are not development validation records: since M0035 they are produced only by `./eng/release.ps1` and are kept under `artifacts/release/candidates`. Consumer repositories, feeds, package installs and caches remain isolated per consumer stage.

The M0013 and M0015 research entrypoints under `eng/` are investigative tools, not part of the ordinary Core/CLI test projects or the canonical M0020 stage list. Do not run historical simulations as default regression or release validation; preserve the independent research records and execute a simulation only when an active task asks for it.

Existing Windows 11/.NET 11, Git and PowerShell tools, dependency restores and disposable isolated project/tool paths may be used for authorized repository work. This execution authority does not grant permission to provision persistent host software, change CI/workflows, or modify remote infrastructure.

## Regression expectations

Architecture/refactoring work must preserve:

- target/finding/ignore/explain behavior;
- semantic-review population, independent batches, expansion, and handoff behavior;
- mutation-only format/normalize and clean Git checkpoint, concurrency, and agent-owned recovery behavior;
- profile/bootstrap/update/documentation behavior;
- fixed-rule/toggle-only policy and repository German-rule disablement;
- exact public rule IDs, versions, order, descriptor metadata, and established interface text unless a milestone explicitly changes them.

## Deferred

No external specialist analyzer is currently approved. No StyleCop compatibility, model client, MCP, IDE integration, other language, hosted CI, public plugin architecture, statistical sampling subsystem, persistent analysis cache, speculative repository index, localization framework, or rule metadata DSL is introduced merely for rule locality.

The 17 general semantic-review rules share a bounded, deterministic gate-local selection of at most ten distinct rule-subject obligations, including at most two context-affected obligations, as specified in `docs/specs/SEMANTIC-REVIEWS.md` and `docs/specs/SAMPLING.md`. The nine modernization families retain a separate five-package budget. PR-base and working-tree source changes authorize ordinary review; explicit paths request manual bounded inspection; bare full checks schedule zero semantic review; `--review-all` explicitly requests bounded full-repository inspection. Selection is potentially biased, not defect-rate calibration or population certification. Only explicit acceptance writes versioned observations to gate-review state. Mechanical rules remain exhaustive.

## M0018 command and lifecycle authority

The only supported public command namespace is `dotnet hygiene`, packaged with `ToolCommandName=dotnet-hygiene` at M0025 target version `0.12.0`. The no-argument entrypoint owns the bootstrap/profile/gate lifecycle. A profile marker never substitutes for report/snapshot-bound baseline acceptance; an accepted baseline permits ordinary source edits but material policy changes require reapproval. Feature branches with an unknown/ambiguous committed comparison fail closed even when the worktree is dirty. Executable package discovery and self-updating are retired by M0038. Profile updates remain repository operations, not tool installation operations. There is no pre-1.0 compatibility obligation for the old bare `hygiene` command, CLI shapes, output schemas, or persisted experimental representations. Source and user configuration data still must not be silently destroyed. Lifecycle authority and approval boundaries are in `docs/specs/AUTONOMOUS-WORKFLOW.md`.

## M0019 exhaustive-audit validation

M0019 adds an independent read-only audit path. Run its focused checks through the authoritative selectors (see Validation workflow; `-Help` lists the options):

- `.\eng\hygiene\validate.ps1 -Project Core -Class GateScriptedTests -Method ExhaustiveAuditBypassesNormalSampleAndAcceptedObservationWithoutPublishingNormalState`
- `.\eng\hygiene\validate.ps1 -Project Core -Class GateLocalReviewTests -Method AuditDeterministicCoverageSeparatesFindingsApproximationAndDisabledZeroPopulation`
- `.\eng\hygiene\validate.ps1 -Project Cli -Class CliWorkflowUnitTests -Method ExhaustiveAuditRequiresAttestationResumesJudgmentsAndPreservesNormalState`
- `.\eng\hygiene\validate.ps1 -Project Cli -Class CliWorkflowUnitTests -Method ExhaustiveAuditStopsWithoutAcceptedBaselineAndLeavesDestinationAbsent`
- `.\eng\hygiene\validate.ps1 -Project Cli -Class CliWorkflowUnitTests -Method ExhaustiveAuditResumeUsesRecordedRepositoryIdentityAcrossRepositories`

The 50,000-obligation scale check is an explicit Stress scenario, not a routine test; see the next section. These focused commands prove only the selected tests and create no receipts. Do not run the unrelated historical release matrix solely for M0019.

### Stress and scale verification (explicit only)

Scale and investigative tests are marked with TUnit's native `[Explicit]` and `[Category("Stress")]`, and they never run as part of ordinary development validation, a complete project or class run, the root aggregate, or official release preparation. The only route is an explicitly named selection: `.\eng\hygiene\validate.ps1 -Project Core -Class ExhaustiveAuditStressTests`. The large-population materialization check (50,001 obligations) lives in `ExhaustiveAuditStressTests`; its routine functional counterpart is `ExhaustiveReviewMaterializationPagesEverySubjectOnceInPopulationOrder`. That fixture has 41 subjects; three are recorded up front with non-prefix identities, so the remaining 38 pending subjects are paged as 20 and 18. Ordinary class selection and whole-project runs never include the Stress class, because it is `[Explicit]`; only naming `ExhaustiveAuditStressTests` runs it. An explicit run is one-time evidence, not a gate for any milestone or candidate. Do not run stress tests on each change, and do not make them a routine regression. A historical investigation's acceptance evidence stays in its milestone record and does not automatically become a permanent test.

Historical M0025 consumer procedure (superseded by M0035: `./eng/release.ps1` performs the exact-package installed qualification for every registered tool). The original steps were: install the exact nupkg from a disposable local feed: `dotnet tool install DotNetAiCodeHygiene.Tool --tool-path $toolPath --add-source $feed --version 0.12.0`. Put `$toolPath` on `PATH` and run the generated `dotnet-hygiene.exe` shim from a disposable initialized repository with a valid accepted baseline. Exercise the unattested and denied handshakes, affirmative scan, byte hashes for source/Git index/profile/normal state, bounded `audit next`, acceptable/problem/uncertain judgment recording, invalid/duplicate/cross-run rejection, an incomplete report, interruption/resumption, and the final report. Record the nupkg and generated shim SHA-256 values. Internal DLL or project tests do not replace this public-tool evidence. M0019 leaves `.review/REV-M0019-COMPLETION.md` pending independent approval.

## Local workbench deployment (M0039)

Current contract: M0054, direct installation. The [README](../README.md#local-workbench-setup) owns ordinary setup and use. Autoformat publishes as a managed framework-dependent win-x64 executable. AgentTrace local deployment publishes a single-file Native AOT win-x64 executable; its managed NuGet tool remains separate. The two fixed directories `default` and `dev` hold the unchanged Autoformat dependencies and the native AgentTrace binary. Staging validates the PE shape, absence of AgentTrace managed sidecars and build-info identity; replacement recognizes both prior managed AgentTrace installs and the native shape. No runtime launcher or channel pointers.

| Command | Contract |
|---|---|
| `eng/setup.ps1 -InstallationRoot <path>` | Save the local root; no deployment or PATH modification. |
| `eng/deploy.ps1` | Publish and verify the active pair from clean committed source; replace only default. |
| `eng/deploy.ps1 -Dev` | Replace only dev; ordinary commands still use default. |
| `eng/status.ps1` | Report actual executable build identities, missing/incomplete directories and command resolution. |

Each product publishes separately to owned staging. Identical dependency files may be shared; differing relative-path collisions fail before replacement. The renamed real SDK apphosts are executed to verify build-info, source revision, common version and identity. The selected fixed directory is moved aside and replaced; a failed move attempts restoration. No durable archive or recovery framework. Close running tools before deploying. Only default is on PATH; use development by absolute executable path. The scripts do not set persistent environment variables or alter old installation files. Old launcher installations require only operator PATH cutover after direct deployment.

The setup file and explicit invocation overrides remain as documented in README. `--version` remains scalar SemVer. `--build-info` and optional metrics provenance describe the executing assembly, not a lookup key. Ordinary source builds have unknown deployment identity.

Validation: `eng/deployment/smoke.ps1` uses an owned scratch root/settings file and process-local PATH; one actual default publish, a verified copy to dev, native/managed shape recognition, build identities, direct invocation, directory isolation, replacement/restoration, staging refusal and read-only status. The direct AgentTrace local publish requires the existing Windows Native AOT toolchain. The opt-in `eng/agenttrace/benchmark.ps1` measures exact published executables in fresh processes, with checks for JSONL/SQLite first use and steady-state appends, PreToolUse/PostToolUse, a synthetic 10k-row SQLite file, Claude/Codex payloads and routing semantics. Even-sized medians average the middle two samples; fixture creation and result queries stay outside the timer. `sqlite-populated` uses Python 3's standard library. Route lock contention returns a sanitized retry message within a three-second bound; it does not extend the hook timeout. Do not run historical launcher upgrade matrices or mutate the actual installation as milestone validation. No release qualification is implied.

Planner instructions are in the [provider planning extension](planning-extension/EXTENSION.md). AgentTrace calls are execution operations, not instrumentation deliverables. Native hook validation remains in `tests/DotNetAiWorkbench.AgentTrace.Tests/NativeHookTests.cs`: actual CLI over sanitized stdin payloads in disposable repositories, not a simulated claim of live runtime trust or dispatch.

## M0035 unified workbench release

The active release registry contains two independently installable packages — `DotNetAiWorkbench.Autoformat.Tool` (`dotnet-autoformat`) and `DotNetAiWorkbench.AgentTrace.Tool` (`agenttrace`) — with one effective version. Hygiene is not registered or packable; existing historical candidates are not current active-product candidates.

**Version authority.** The numeric release version is `WorkbenchVersion` in the root `Directory.Build.props` (initially `0.13.0`). No tool project declares its own version. Ordinary builds and direct SDK packs are prereleases: `0.13.0-preview.0`. Only `WorkbenchStable=true` removes the suffix, and only the official release commands set it. Never set `WorkbenchStable` or `WorkbenchPrereleaseSequence` in source. Increment `WorkbenchVersion` deliberately between stable releases. A direct `dotnet pack` of one tool is a developer-only diagnostic and is not official release qualification.

**Release commands** (PowerShell, from the repository root):

```powershell
.\eng\release.ps1 -List
.\eng\release.ps1
.\eng\release.ps1 -Stable
.\eng\publish.ps1 -Manifest <candidate-manifest-path> -Source <feed>
.\eng\publish.ps1 -Manifest <candidate-manifest-path> -Source <feed> -Stable
```

- `-List` is read-only: it shows the common base version and each registered tool's package ID and command.
- `eng/release.ps1` (no switch) prepares a **prerelease** candidate `X.Y.Z-preview.<sequence>`. The sequence is a UTC `yyyyMMddHHmmss` value generated once per candidate, or an explicit `-PrereleaseSequence <n>` for controlled preparation. A sequence that already has a candidate directory is refused; candidates are never overwritten.
- `eng/release.ps1 -Stable` prepares the suffix-free `X.Y.Z` candidate. It is the only way to select the stable channel. `-Stable` and `-PrereleaseSequence` are mutually exclusive.
- Preparation requires a clean checkout (tracked and untracked files). It rebuilds the complete solution with `--no-incremental`, runs the focused tests of every registered tool and the shared `AgentSkills` suite, packs each registered tool into a new staging directory, and runs each tool's installed-package qualification. It then re-checks that the source has not changed, and only then writes `manifest.json` and atomically moves the candidate into `artifacts/release/candidates/<effective-version>/`. A failed stage leaves no candidate and no manifest.
- Preparation creates no Git tag, no GitHub release, no remote change and no publication.

**Candidate layout.** `artifacts/release/candidates/<version>/` contains `packages/` (exactly one `.nupkg` per registered tool), `qualification/<key>.json` and `manifest.json`. `artifacts/` is ignored and outside tracked source. The manifest (schema 2, `kind: official-candidate`) records the schema, kind, mode, effective and workbench versions, the source commit and clean state, the ordered preparation `stages` (clean checkpoint, solution build, tests, pack, package set, package identity, installed qualification, source recheck; each must be `passed`), the toolchain, the registry tool keys, and for each package its ID, version, command, file name, SHA-256 and size, plus the qualification results. Preparation refuses any qualification result that does not match its exact package bytes, identity and source commit. The manifest contains no credentials and no absolute paths. A diagnostic or synthetic manifest is never publishable.

**Registry.** `eng/release/registry.psd1` is the single declarative list of distributable tools: CLI project, focused test projects and qualification script. Package ID, version and command are evaluated from MSBuild and verified against each `.nupkg` (nuspec identity and `DotnetToolSettings.xml`); they are never copied into the registry. Discovery fails when a project declares `PackAsTool=true` but is not registered, or when a registered project does not declare it. Adding a tool means one registry entry, one `qualify-<key>.ps1`, and `PackAsTool` in its project. Common release mechanics contain no tool-name branches.

**Installed-package qualification (optional release only).** When installing and listing an exact candidate under a fresh temporary `DOTNET_CLI_HOME`, `Qualification.psm1` sets process-local `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false` before invoking the SDK and restores the previous value in `finally`. This prevents SDK first-run initialization from appending disposable global-tool directories to the persistent Windows user PATH (see [dotnet/sdk#56512](https://github.com/dotnet/sdk/issues/56512)). The isolated shims are invoked by absolute path; no SDK-managed PATH addition is needed. Each `eng/release/qualify-<key>.ps1` installs the exact candidate `.nupkg` from an isolated feed containing only that package, into an isolated tool path and NuGet cache. It verifies the installed identity with `dotnet tool list`, runs the installed shim by its full path, checks the complete installed `--version` (including the prerelease suffix) and `--help`, and checks that `skill show` bytes equal the candidate commit's canonical `SKILL.md` (`git cat-file --filters`). It records the package SHA-256 before installation, re-checks it after the installed checks, and writes the result with `packageSha256`, `sourceCommit` and `qualificationSchemaVersion` 2; preparation and publication accept a result only when those bindings match the candidate. It then runs representative tool-specific consumer scenarios in disposable Git repositories. AgentTrace records a harmless command in a disposable SQLite store configured by an absolute path, confirms it is never executed, and confirms that a sensitive command stores only its fingerprint.

**Publication.** `eng/publish.ps1` publishes only the exact qualified bytes of one official candidate to one explicitly named feed (a local directory, or an `https://` NuGet feed). Before any push it verifies: the manifest schema 2 and `official-candidate` kind; the complete passed preparation summary; that a prerelease candidate is not published with `-Stable` and a stable candidate requires `-Stable`; that the package set equals the registry evaluated at the candidate's channel; each package's file name, size, SHA-256 and `.nupkg` identity; that the qualification result set equals the registered package set exactly, with exactly one result per registered package bound to its SHA-256, identity and candidate source commit (a foreign, duplicate or missing result is refused); that the candidate directory holds no unexpected artifact; and source authority. Source authority requires a clean checkout whose `HEAD` is exactly the recorded candidate source commit. Any other commit, including a documentation-only descendant, and any dirty tree are refused. Any violation stops publication with no push.

**Publishing a candidate from its source revision.** Publication consumes the manifest's bytes and does not rebuild, so it must run from a clean checkout at the recorded commit. Use a detached worktree and pass the manifest by absolute path; the manifest stays in the original candidate directory:

```powershell
$publicationCheckout = '<absolute path to disposable publication worktree>'
$manifest = '<absolute path to original candidate manifest.json>'
git worktree add --detach $publicationCheckout <sourceCommit>
& (Join-Path $publicationCheckout 'eng/publish.ps1') -Manifest $manifest -Source <feed>
git worktree remove $publicationCheckout
```

Replace `<sourceCommit>` with the candidate's recorded `sourceCommit` and choose the manifest of that exact candidate version. Supply the actual paths locally. Documentation commits made after a candidate are not part of its publication checkout; to publish, use the worktree at the recorded commit, not the branch head. A remote feed is identified by its HTTPS scheme, lowercase host, port and case-sensitive path and query; a URL that embeds credentials or a credential-like query parameter is refused.

Pushes run one package at a time with `dotnet nuget push`. Before each push the outcome is recorded as `attempting`, and then as its result, in `artifacts/release/candidates/<version>/publication/<feed-identity-sha256>.json`, bound to the manifest hash, source commit and feed identity. Statuses are `attempting` (a push started; an `attempting` record left by an interrupted remote push is `ambiguous` on resume), `pushed`, `already-present` (identical SHA-256 already in a local feed), `failed` (nothing written; a rerun retries it), `conflict` (a different package with the same identity exists, or a remote feed reported a conflict; nothing is overwritten), `ambiguous` (a remote push failed or was interrupted with unknown outcome; reconcile before retrying), `operator-reconciled`, and `not-attempted`. Publication is complete only when every registered package is confirmed; for a local feed each file is re-read and matched by hash.

Recovery: fix the reported cause and rerun the same command with the same manifest and source. Confirmed packages are not pushed again, and a record from another feed or manifest is refused. For a conflicting or ambiguous local package, the feed must already hold the identical bytes before `-OperatorReconciledPackage <id>` is accepted. For a remote package, that reconciliation also requires `-ReconciliationEvidence <file>`: a JSON file with `schemaVersion` 1, `packageId`, `sha256`, `feedIdentitySha256`, `manifestSha256`, `reconciledBy` and `evidence` (the feed state examined) that match the exact package, feed and manifest. A bare operator assertion never confirms a remote package. Do not use skip-duplicate options or bump the version to hide a conflict. Credentials come only from the `WORKBENCH_NUGET_API_KEY` environment variable for a remote feed; they are never printed, stored in a record or manifest, or placed in source, workflows or logs.

**Finalization (manual, operator-authorized).** Only after a complete publication, and never by tooling: create one annotated tag `v<effective-version>` at the recorded source commit, and a GitHub release marked prerelease for a preview (not for stable). For example: `git tag -a v<effective-version> <source-commit>`, `git push origin v<effective-version>`, and `gh release create v<effective-version> --prerelease --target <source-commit>`. Publishing from a later commit is allowed only while the release inputs listed above are unchanged since the candidate commit; otherwise prepare a new candidate.

**Verification.** `eng/release/test-release-infrastructure.ps1 -PrereleaseCandidate <dir> -StableCandidate <dir>` consumes official candidates prepared by `eng/release.ps1` (negative cases use disposable copies). It runs the focused release checks: channel and SemVer rules, registry discovery with a synthetic fixture tool, refusal of diagnostic, legacy and incomplete manifests, qualification bindings to other bytes, identities or commits, and feed identity; manifest refusals before any push; real local `dotnet nuget push` into disposable folder feeds; deterministic failure and resume; conflicting and ambiguous identities; interrupted remote attempts and evidence-backed reconciliation through seams without network; credential-free records; and explicit stable opt-in. It never publishes to a public feed.

**Ordinary validation versus release.** Hygiene is dormant and runs only on explicit development assignment. `./eng/validate.ps1` and the per-tool development scripts (`eng/autoformat/validate.ps1`, `eng/hygiene/validate.ps1`, `eng/agenttrace/validate.ps1`, `eng/agentskills/validate.ps1`) build and test only; they never pack or install. The former Autoformat and Hygiene release-consumer scripts were replaced by `eng/release/qualify-*.ps1`, and `eng/validate-installed-consumers.ps1` was moved to `eng/release/qualify-hygiene.ps1`. Historical milestone and research records are unchanged.

## M0037 execution metrics and Autoformat architecture validation

- Metrics recorder contracts (exclusive time under overlap, incomplete closure of open children, the hyphenated-label regression, disabled parity): `tests/DotNetAiWorkbench.AgentSkills.Tests/ExecutionMetricsContractTests.cs`; run with `eng/agentskills/validate.ps1`.
- Autoformat orchestration: `CorrectionContractTests` covers the restore-mutation stop, restore ordering with `--no-restore` phases, the failed-restore stop, fail-closed tracked-state inspection when a checkpoint exists, reparse-point exclusion from discovery (junction to an outside directory) and nested explicit-file ownership; run with `eng/autoformat/validate.ps1 -Class CorrectionContractTests`.
- Process lifetimes: `ExecutionMetricsContractTests` includes a real child process whose output drains after exit; run with `eng/agentskills/validate.ps1 -Class ExecutionMetricsContractTests`.
- M0052 Hygiene Gate: `GateTests` runs the built CLI against a disposable repository with stale pre-redesign `.hygiene` state.
- Hygiene production launch observation: `ExternalCommandObservationTests` covers observed Git exits (success and nonzero), production wiring, and controlled runners never appearing as launches; run with `eng/hygiene/validate.ps1 -Project Core -Class ExternalCommandObservationTests`.
- Hygiene and AgentTrace command paths with metrics: `eng/hygiene/validate.ps1 -Category Unit` and `eng/agenttrace/validate.ps1`.
- The authoritative `eng/*/validate.ps1` scripts are the evidence source; do not substitute raw `dotnet test` commands.
- Performance measurements (`docs/research/M0037-execution-metrics-results.md`) are investigative and are not validation gates.

## M0044 Razor layout foundation

- The Razor pass consumes the consumer's installed SDK; the Workbench does not redistribute the SDK's Razor compiler or its private Roslyn dependency graph; its existing Roslyn dependencies remain separate. Test and validation runs use the machine's real SDK through the authoritative scripts (`eng/autoformat/validate.ps1`).
- Razor test classes: `RazorFormattingTests` (in-process real parser: the literal oracles A–D, the E contrasts, tag and directive layout, protected content, encodings, verifier rejections, host retry counts) and `RazorIntegrationTests` (real Git repositories through the coordinator: exact oracle bytes, discovery laziness, policy routing with unselected ancestors, owner-boundary faults) and `RazorCliContractTests` (built-source CLI from a nested child working directory, identical Razor layout for format/normalize, metrics and policy failure).
- Historical A5 evidence: SDK 11.0.100 with UseRoslynTokenizer=false reported the demonstrated multi-line code-block raw string as unterminated; an exploratory true-mode probe parsed it without errors. A6 enables the modern tokenizer, with effective UseRoslynTokenizer=true verified on SDK 11.0.100 (Razor compiler 11.1.0.0, isolated Roslyn 5.12.0.0). The positive raw-string preservation and conditional-region fixtures and existing real parser/CLI regression checks passed: 50 formatting, 22 integration, 2 CLI; full Autoformat aggregate 213 passed, 0 failed, 3 native Biome fixture skips. No legacy fallback. The M0045 F2 single-line fixture remains a regression oracle.
- Ownership faults name the owner-specific ledger wording where the ledger is reached first (restore, Razor layout); where the C# pipeline's own selected-set check fires first, the test asserts that check's wording because the rejection, not the message, is the protected behavior.
- Test isolation: A4 removed the nearest-project test's process-global current-directory change and set explicit working directories on affected test child launches. Preserve the two-project ownership oracle and exercise nested invocation through the built CLI. The previously intermittent cleanup failure did not recur in the A4 class and full aggregate runs (209 passed, 3 native Biome skips); cwd leakage is a plausible cause, not independently proven. Do not mask failures with retries or change global cwd in shared tests.

## M0046 Biome project-owned file exclusions

Historical implementation/evidence only. M0049 removed the custom matcher, size preflight, canonical adoption/repair and exact native count gate; see current M0049 section below.

- Authority: `docs/milestones/M0046-biome-project-exclusions.md` and `.execution/M0046-biome-project-exclusions.md`. Root `files.includes` negative patterns are consumer-owned; `init --biome` repairs in place and preserves them, and selection honors them before preflight, batching and ownership.
- Deterministic validation: `eng/autoformat/validate.ps1 -Class BiomeExclusionTests` covers the matcher semantics table, pattern refusals, byte-stable adoption, render round-trip, repair with preserved exclusions, the 15-case refusal table with no writes, implicit and explicit selection notices, excluded-only runs with zero phases, and the Git-hidden mutation guard.
- Native validation: `AUTOFORMAT_BIOME_FIXTURE` points at the committed fixture (exact Biome 2.6.10 installed in `node_modules`). `BiomeNativeInteropTests` covers the generated-bundle regression (3,354,926 bytes, excluded and never preflighted), an eligible oversized source still refused, and native parity over the original broad pattern matrix via `format --verbose`. A1 removes legacy migration (consumer responsibility) and narrows permanent native parity comparisons; keep historical native evidence.
- Historical pre-A1 evidence (Windows x64, PR #75 head de6d4ca): Autoformat aggregate 234/234 passed in 12m 38s; Hygiene Unit Core 108/108 and CLI 44/44; `eng/validate-readme.ps1` passed. arm64 was not executed. Owner-reported TUnit analysis: the generated-bundle native regression took ~710 s, cause not established. A1 forbids repeat aggregate/native runs and uses a total 180 s focused validation budget; A1 accepted after reported 15/15 BiomeExclusionTests and 1/1 mixed Razor integration method, 58 s total including builds/discovery. No repeat aggregate, native fixture or Hygiene checks in A1. Immediate follow-up investigates validation costs. No diagnosis inferred from aggregate or overlapping per-class sums.
- Limitation: native eligibility-only enumeration is unavailable in Biome 2.6.10, so the path-only matcher is used, verified for parity rather than proven in general. Brace alternatives, character classes, `?`, backslashes, absolute paths and embedded or consecutive `**` are refused, not approximated.

## M0042 Opt-in Biome integration

Historical policy and validation details; current native ownership is defined by M0049. Do not invoke deleted tests or restore retired restrictions.

- Deterministic focused validation: `eng/autoformat/validate.ps1 -Class BiomeIntegrationTests` covers the canonical policy lifecycle (byte-stable init, structural adoption with array-order sensitivity, `biome.jsonc` and dual-root conflicts, nested-configuration rejection), the exact native layout and drift refusals (version boundary 2.6.10 and later, platform and manifest agreement, missing executable, unsupported platform), selection and exclusions with case-insensitive extensions, bounded deterministic batches, native success requiring exit zero plus the exact processed count, coordinator routing (unadopted skip notice, adopted implicit and format phases, explicit refusal before mutation, missing dependency with no fallback), unexpected-change and nonzero-exit failures through a controlled native runner. These tests are offline and never install a package.
- Real native evidence is a disposable repository, not a test dependency: install the exact fixture with `bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10` in a scratch directory, adopt with `dotnet autoformat init --biome`, commit, then run the built CLI. Automation must not provision the operator's workstation.
- Biome's `files.includes` glob is case-sensitive; the canonical policy therefore lists every case combination of each supported extension (for example `**/*.{js,jS,Js,JS}`) so uppercase and mixed-case names are matched. Native invocations report ignored explicit paths only in their summary and exit with zero, so verification relies on the processed-count check.
- The canonical policy is one embedded resource (`src/DotNetAiWorkbench.Autoformat.Core/Biome/biome.json`). The planning seed `docs/milestones/seeds/M0042/biome.json` remains planning evidence; it differs only in the case-combination include globs.
- A2 validation (M0042 correction): the lifecycle contract lives in `AutoformatLifecycleTests` (mixed ordering and a single union workload, one inventory walk, Biome-only and orphan-C# routing, boundary and restore mutation refusals before native, dirty-checkpoint refusal, junction refusal and exclusion, Windows path matching, native diagnostics, derived rule identifiers, zero-target, standalone pruning). Run `.\eng\autoformat\validate.ps1 -Class AutoformatLifecycleTests`; the native matrix runs with `AUTOFORMAT_BIOME_FIXTURE` pointing at an externally provisioned fixture. The full Autoformat aggregate with the fixture passed 138/138; the Hygiene Unit category passed Core 110/110 and CLI 44/44.
- Rule identifiers and the organize-imports action are derived from the embedded canonical policy at runtime; no second list of rule names exists in code.

## M0040 Autoformat execution consolidation

Historical execution consolidation: M0049 retains the phase/allowlist design but replaces managed-policy requirements and simplifies reports.

- Execution model: a single portfolio (`AutoformatPortfolio`, in execution order) derives each command's plan. Normalize runs custom canonicalization, then one combined SDK root invocation per necessary workspace (whitespace plus the six allowlisted style diagnostics), then the readability layout. Format runs one whitespace-only SDK phase. Reported rule identifiers, phase names and the SDK allowlist all come from the same plan.
- Retirement: IDE0004 and IDE0005 are no longer selected, owned or reported. Their severities are removed from the managed block; other user settings are preserved.
- Policy migration: an existing repository whose managed `.editorconfig` block is an original or M0034-expanded revision runs `dotnet autoformat init` once, then commits the policy change before standalone mutation. Standalone format and normalize require the current block and never migrate implicitly.
- Selected-source validation: standalone mutation validates the effective policy of the selected eligible sources only. Explicit files acquire their nearest SDK project first.
- Focused validation: `eng/autoformat/validate.ps1 -Class CorrectionContractTests` covers the real SDK fixture (approved diagnostics applied, retained identity cast and unused using preserved, an unallowlisted IDE0049 candidate left unchanged, normalize byte-idempotent), serial/bounded-parallel equivalence, and the computation-failure publication boundary. `-Class AutoformatContractTests` covers the derived plans and orchestration; `-Class CanonicalizerTests` covers retained-comment restoration on syntax roots and effective conditional symbols.
- Test seams are per-instance and internal: `ComputeWorkers` (the bounded worker count) and `ComputationFault` (an injected per-file computation failure). They are not process-global.
- Hygiene delegation is unchanged in shape; its normalize report lists the derived reported rule identifiers.

**M0040 A1 quality assessment:** determinism for identical inputs remains required; normalizing already-normalized output to a fixed point is not a general milestone or release requirement. The focused real SDK fixture happens to be byte-idempotent, but the measured real targets are not. Retain the existing test evidence; do not add iterative normalization or extra SDK passes to chase convergence. See PROJECT-GUIDANCE and REWRITES.

## M0047 validation performance evidence

See [M0047 assessment](research/M0047-validation-performance-assessment.md) and its evidence files. Post-M0046 Autoformat 234/234 and Hygiene Unit 152/152 passed. Exact ordered byte equality replaces three unordered assertions. Same-binary complete Autoformat execution p1 289.5 s, p2 185.7 s, p4 148.8 s, p8 132.3 s, p16 142.0 s, default 160.2 s; p8 fastest observed on eight-logical-processor Windows executor. One run each; lost default/p4/p8 per-test reports, sampled resource lower bounds, no reliable timestamp-derived concurrency peaks. No permanent runner policy change yet. M0048 owns follow-up. No release qualification or production changes in M0047.

## M0049 native configuration and direct installation

- Current Autoformat contracts: [REWRITES](specs/REWRITES.md) and M0049. Root configs are project-owned; seed only if absent. Normalize checks the 18 known explicit incompatible C# preferences via the assigned Roslyn document, not a second workspace. `format` is not gated by those custom rules. Native Biome decides eligibility and its exit code controls success. No custom glob matcher, size preflight or SDK report directory.
- `eng/autoformat/validate.ps1 -Class CSharpCompatibilityContractTests`, `-Class CSharpWorkspacePreferenceTests`, `-Class BiomePublicationContractTests`, and `-Class BiomeNativeInteropTests` cover the targeted behavior. Native tests require the owned committed Biome 2.6.10 fixture via `AUTOFORMAT_BIOME_FIXTURE`; create it with the existing local Bun dependency command when needed. A skipped native fixture is not native evidence. Use actual changed bytes and native exit results, not exact processed counts.
- Active solution and release registry contain Autoformat and AgentTrace only. AgentSkills is shared. `eng/validate.ps1` does not invoke Hygiene or its self-host; explicit Hygiene tests remain for future development. Disposable direct-install smoke replaces launcher tests. No release or workstation deployment is implied by milestone acceptance.

## Platform-native line endings (M0050)

Owner decision 2026-12-08; this section is the durable engineering policy for every current and future workbench tool. Ordinary text that a tool writes (source, configuration, generated Markdown and text reports, skill files) uses the platform-native line ending: CRLF on Windows and LF on Linux/macOS. Binary data, explicitly specified machine formats (JSON exports, the JSON Lines trace store, the Agent Skills manifest) and deliberately non-native fixture data keep their own contracts. Tools generate these with `\n` only where the format explicitly requires it.

- **Repository.** The root `.gitattributes` declares `* text=auto` with no blanket `eol` override. The index stores LF. The Windows working tree is CRLF under effective `core.autocrlf=true`; Linux/macOS working trees are LF and must not set `core.autocrlf=true`. Git's `ls-files --eol` reports `i/lf` and `w/crlf` for ordinary Windows text.
- **Exceptions.** Binary files and intentionally non-native fixture data are classified explicitly with `-text` in `.gitattributes`, never by directory or extension heuristics. Test fixtures that write ordinary text write the native line ending.
- **Autoformat seeds.** The `.editorconfig` seed and the embedded `biome.json` template are written with native newlines. The template sets `formatter.lineEnding` and `yaml.formatter.lineEnding` to `auto`. Biome 2.6.10 accepts `auto` and resolves it to the platform newline (verified on Windows: CRLF input is preserved, LF input is written as CRLF). An existing Biome configuration is project-owned and is never rewritten; it must set `auto` for both formatters, including language overrides.
- **Preflight.** In a Git repository, `init` (both modes), `format` and `normalize` (including the default) inspect the repository once with Git's own reading of the effective `core.autocrlf` (`git config --bool`; the special value `input` is returned as written, never as `true`) and `git ls-files --eol -z`, before any write. The check also runs when no source is eligible, so zero-eligible invocations are refused the same way. They refuse, with the existing exit convention and no changes, when: Windows effective `core.autocrlf` is not `true`, or it is `true` on another platform; an ordinary tracked text entry stores a non-LF index state; an ordinary tracked text file in the working tree is not native or is mixed; or a tracked text entry sets an `eol` attribute contrary to the platform. Binary (`-text`), absent or deleted entries and entries without line breaks are not violations. The diagnostic names the count and up to three representative paths with their state. The preflight never checks out, renormalizes, configures or stages anything. It is not a source-format validator, a Biome or EditorConfig effective-configuration check, or a new command. A directory that is not a Git repository is not checked; the Autoformat CLI itself discovers a Git repository for every command, as before.
- **Verification.** The Windows executor has real Git and Biome evidence in the M0050 ledger. Linux/macOS behavior is covered by platform-independent evaluation tests; the Unix Git integration was not executed.

### Consumer migration (manual, operator-owned)

Autoformat never migrates a consumer automatically. A consumer repository adopts the policy as follows; no destructive reset is prescribed.

1. Confirm the effective setting on Windows: `git config --show-origin --get core.autocrlf` must resolve to `true`. Change persistent configuration only deliberately, in the operator's own Git configuration.
2. Add a root `.gitattributes` containing `* text=auto`, with no `eol` attribute. Mark any binary or intentionally non-native fixture files `-text`.
3. Inspect the tracked state with `git ls-files --eol`: ordinary text must show `i/lf` in the index and `w/crlf` in the Windows working tree (`w/none` for files without line breaks). Restore violating files from a clean checkout or a fresh clone. Commit or stash any intended edits first; do not discard local work.
4. If the repository adopted Biome, set `"lineEnding": "auto"` for `formatter` and `yaml.formatter`, and for any language override, in the existing root configuration.
5. Run `dotnet autoformat init` (and `dotnet autoformat init --biome` when Biome is adopted) after the update as read-only verification. Existing configuration is preserved, and a violating repository fails before any write. Then run the normal format or normalize workflow.
