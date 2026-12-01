# Execution Obligation Ledger — M0036

**Milestone:** docs/milestones/M0036-hygiene-test-architecture.md
**Branch / PR:** implementation/m0036-hygiene-test-architecture / PR #54 (draft, not merged)

**Updated:** A1 correction round on top of ed47705 (SDK Interop consolidation, target-framework reference resolution, documentation correction). Earlier checkpoint evidence at 1f40110 and the A1 completion evidence at ed47705 are historical.

One row per material outcome. Status: pending / in progress / done / blocked / reopened / superseded.

| ID | Material outcome | Status | Delivered result and evidence |
|---|---|---|---|
| ARCH-01 | Explicit command-scoped Git, MSBuild evaluation and Roslyn project acquisition boundaries; shared real composition and controlled inputs without duplicate product logic. | done | `RepositoryBoundary` supplies typed facts (HEAD, status, merge base, changed paths, hunks, branch, staged identity, merge-base existence, remote HEAD, reference commits); `GitRepositoryAdapter` is the only place Git commands are built and decoded. `ControlledProjectGraph` supplies controlled Roslyn projects from explicit descriptions. `MSBuildEvaluationAdapter` decodes typed evaluations. The checkpoint reread is verified by `GitInteropTests.CheckpointFactsAreRereadAfterRealIndexAndHeadChanges` on a real repository. `Program.cs` has no raw Git command and no direct process start. |
| ARCH-02 | In-process CLI command handling with explicit invocation context, output and external operation dependencies; unchanged real executable composition and exit/output contracts. | done | `Program.Main` is the host binding over `HygieneCommandLine`/`CliInvocation`. Tool discovery and installation run through `HygieneDependencies.RunDotNet`; the replacement helper through `StartDetached`. Update policy tested by `CliUpdatePolicyUnitTests` with recorded invocation identities, without a NuGet query or replacement. |
| CORE-01 | Migrate repository/session, lifecycle, persistence and gate/audit tests to cheap behavior verification, retaining material scope, safety, identity and atomicity guarantees. | done | `LifecycleTests` (30) and `GateLocalReviewTests` (5) run as Unit on controlled facts; Git-dependent gate tests are `GateScriptedTests` (Unit). Persistence runs on real files. Ignore semantics are verified once in `GitInteropTests`. `ExhaustiveAuditStressTests` remains explicit Stress. |
| CORE-02 | Migrate profile/configuration tests to controlled evaluated inputs and cheap files; retain effective SDK/EditorConfig interoperability and current-only profile semantics. | done | `M0005EvidenceTests` (21) run on supplied effective facts and real files, including the top-level element, imported warning-promotion and central-package/StyleCop deduplication cases. Real evaluation, defining sources, central package and path-analyzer items, nested EditorConfig, and the Release-only imported property are verified by one consolidated fixture, `SdkInteropTests` (5). `M0005SdkEffectiveInteropTests` is removed. The SDK fixture's profile is prepared with controlled evaluation. |
| CORE-03 | Migrate documentation, relationship and modernization rule tests to real in-memory Roslyn and controlled project context; preserve compiler-backed semantics, effective analyzer options and rule contracts. | done | Controlled projects compile against a small reference set resolved for their target framework (`ControlledReferences`: newest installed reference-pack version providing `net11.0` in every required pack, fail-closed). The serializer discrepancy is resolved: the behavior fixture declares `FrameworkReference Microsoft.AspNetCore.App`, which the controlled description omitted; a probe found identical diagnostics and four identical boundary subjects for the real and controlled compilations once the ASP.NET set was stated. The project-reference M0025 checks (`M0025ArchitectureRuleTests`, `M0025RelationshipAcceptanceTests`, `M0025TestDocumentationRuleTests`) and `M0025BehaviorRuleTests` are Unit and execute no SDK evaluation; the relationship class adds a missing-reference negative edge. |
| CLI-01 | Migrate CLI process test families to in-process parser/handler/workflow verification with real product behavior and controlled external boundaries; preserve CLI and autonomous lifecycle contracts. | done | `CliProcessTests.cs` is removed. Former process-based cases are in-process Unit tests (`CliWorkflowUnitTests*`) on `ScriptedRepository`, controlled SDK evaluation and controlled formatter outcomes. Format/normalize argument forwarding is Unit (`CliFormatterForwardingUnitTests`); unknown-path rejection is Autoformat's own target resolution, verified without an SDK (`RewriteEngineRoutingUnitTests`). |
| INT-01 | Minimal real Hygiene interoperability coverage for Git, SDK project evaluation/workspace/analyzer settings and SDK normalization delegation, with distinct justified boundary assertions. | done | Git: `GitInteropTests` (3 tests: repository facts, checkpoint reread, ignore semantics). SDK: `SdkInteropTests` (5 tests on one shared two-project fixture: one controlled profile, two adapter evaluations, one loaded session, one documentation-rule run; compiler-resolution assertions reject error types and check assembly identity). Normalization: `CliNormalizationInteropTests` (one real Autoformat normalize pass on one small committed SDK project). |
| GATE-01 | One representative composed source Hygiene gate path exercising real command wiring, Git/project context and truthful output; no duplicated workflow matrix. | done | `GateTests` (Cli, `[Category("Gate")]`): the profile is written in-process with controlled evaluation; one built CLI `check src/Api.cs` runs against the committed repository; the test asserts exit 0, empty stderr, the independently known review item `Api` as the sampled subject, that the undocumented file is not targeted, and unchanged source, HEAD and status. |
| VAL-01 | Project-local Unit/Interop/Gate/Release/Stress ownership and authoritative category selection for Hygiene; preserve M0035 unfiltered routine release execution, stress exclusion, exact selector semantics and other tools. | done | `eng/hygiene/validate.ps1 -Category Unit|Interop|Gate` with optional `-Project`. Error paths verified: `-Category` with `-Class` refused; `-Category Stress` refused; unknown category refused; `-Category Gate -Project Core` fails with zero matches. Unfiltered runs exclude Stress. Release path unchanged. |
| PERF-01 | Measure baseline and final comparable Hygiene execution costs, identify expensive remaining operations, report targets and deviations without timing assertions or hiding failures. | done | See Measurements. Every figure is labelled as measured in a recorded run or as reused evidence; no estimates are used in conclusions. Advisory objectives are not met. |
| DOC-01 | Reconcile operative architecture, engineering, agent and planning instructions with delivered test model and boundary ownership; record follow-up workbench scope and limitations; no guide changes. | done | `docs/ARCHITECTURE.md` (command-scoped boundaries, controlled project graph and reference set), `docs/ENGINEERING.md` (Hygiene test model with target-framework reference resolution, Interop fixtures, categories, selectors, M0019 commands), `docs/PROJECT-GUIDANCE.md` (status only). Milestone completion note corrected and extended. |

## Measurements

Every figure is one of: **measured in a recorded run** (runner duration of a focused or complete run on this executor, Windows 11, .NET 11 SDK, TUnit 1.72.16), or **reused evidence** (an earlier recorded run whose code is unchanged by the affected revision). No estimates are recorded.

Measured in the A1 correction round (focused runs through the authoritative script):

| Selection | Result | Runner duration | Note |
|---|---|---|---|
| SDK Interop class, consolidated (`SdkInteropTests`) | 5 passed | 34.8 s | includes the fixture: one controlled profile, two adapter evaluations, one session load, one rule run |
| Core Unit category (`-Project Core -Category Unit`) | 108 passed | 108.1 s | affected by the reference resolution change |
| CLI Unit category (`-Project Cli -Category Unit`) | 45 passed | 43.0 s | affected by the reference resolution change; earlier runs of the same class with 44 tests measured 17.7–22.3 s; the difference is measured and not explained here |

Measured earlier in this milestone (reused evidence):

| Selection | Result | Runner duration | Applicable to |
|---|---|---|---|
| SDK Interop class before consolidation (real bootstrap and complete checks, 5 tests) | 5 passed | 69.1 s | historical comparison only |
| CLI normalization Interop (`CliNormalizationInteropTests`) | 1 passed | 45.9 s | unchanged by this round |
| CLI Gate (`GateTests`) | 1 passed | 34.4 s | unchanged by this round |
| Git Interop (2 tests before the reread test was added) | 2 passed | 5.4 s | unchanged file content except the added test |

Complete routine runs (reused evidence; Stress excluded):

| Revision | Core | CLI | Wall time |
|---|---|---|---|
| A1 completion, ed47705 (complete routine run) | 116 passed, 111.0 s runner | 47 passed, 57.0 s runner | 3 m 04.6 s, exit 0 |

The A1 complete routine run predates this round. Its counts are unchanged by this round (Core: 108 Unit and 8 Interop; CLI: 45 Unit, 1 Interop, 1 Gate). The affected classes were re-run above; the unaffected Git, normalization and Gate classes reuse their evidence. The complete routine validation was not repeated in this round, as instructed.

Baselines reused, not rerun: cc8e741 Core 414.6 s and CLI 399.9 s wrapper; M0035 record (e75bbd9) Core 312.8 s, CLI 8m25s; checkpoint 1f40110 Core 237.0 s and CLI 294.9 s wrapper.

## Limitations and deviations

- Core Unit measured 108.1 s in this round, against the advisory 30 s Unit objective; the objective is not met. The reference-pack resolution is not the cause of its size: earlier runs of the Unit category measured 37.6 s and 86.7 s with different test sets.
- The Interop plus Gate advisory objective of 60 s is not met when read as a sum of separately measured runs: SDK Interop 34.8 s + CLI normalization Interop 45.9 s + Gate 34.4 s, plus Git Interop, is more than 60 s. These are separate runs; no single wall-time measurement of the combined selection exists in this round.
- The M0025 project-reference checks and `M0025BehaviorRuleTests` execute no SDK evaluation; they run on controlled graphs. Only the consolidated SDK Interop fixture performs real SDK evaluation and project loading.
- No change was made to Autoformat's standalone algorithms, its test suite, AgentTrace, AgentSkills, release, CI, the pinned guide, or package identity.

## Amendment accounting

A1 refined existing obligations; all 11 IDs are retained and every row is done. The A1 correction round consolidated the SDK Interop fixture, made compiler-resolution assertions reject error types and check assembly identity, resolved reference packs by target framework, and corrected the completion documentation. Completion evidence is recorded above and in the milestone completion note.
