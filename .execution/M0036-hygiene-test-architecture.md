# Execution Obligation Ledger — M0036

**Milestone:** docs/milestones/M0036-hygiene-test-architecture.md
**Branch / PR:** implementation/m0036-hygiene-test-architecture / PR #54 (draft, not merged)

**Updated:** A1 completion (accepted baseline c1e9da2; final routine validation at the A1 implementation revision). Earlier checkpoint evidence at 1f40110 is historical.

One row per material outcome. Status: pending / in progress / done / blocked / reopened / superseded.

| ID | Material outcome | Status | Delivered result and evidence |
|---|---|---|---|
| ARCH-01 | Explicit command-scoped Git, MSBuild evaluation and Roslyn project acquisition boundaries; shared real composition and controlled inputs without duplicate product logic. | done | `RepositoryBoundary` supplies typed facts (HEAD, status, merge base, changed paths, hunks, branch, staged identity, merge-base existence, remote HEAD, reference commits); `GitRepositoryAdapter` is the only place Git commands are built and decoded. `ControlledProjectGraph` supplies controlled Roslyn projects from explicit descriptions. `MSBuildEvaluationAdapter` decodes typed evaluations. A1 checkpoint reread is verified by `GitInteropTests.CheckpointFactsAreRereadAfterRealIndexAndHeadChanges` on a real repository. `Program.cs` has no raw Git command and no direct process start. |
| ARCH-02 | In-process CLI command handling with explicit invocation context, output and external operation dependencies; unchanged real executable composition and exit/output contracts. | done | `Program.Main` is the host binding over `HygieneCommandLine`/`CliInvocation`. Tool discovery and installation run through `HygieneDependencies.RunDotNet`; the replacement helper through `StartDetached`. Update policy tested by `CliUpdatePolicyUnitTests` with recorded invocation identities, without a NuGet query or replacement. |
| CORE-01 | Migrate repository/session, lifecycle, persistence and gate/audit tests to cheap behavior verification, retaining material scope, safety, identity and atomicity guarantees. | done | `LifecycleTests` (30) and `GateLocalReviewTests` (5) run as Unit on controlled facts; Git-dependent gate tests are `GateScriptedTests` (Unit). Persistence runs on real files. Ignore semantics are verified once in `GitInteropTests`. `ExhaustiveAuditStressTests` remains explicit Stress. |
| CORE-02 | Migrate profile/configuration tests to controlled evaluated inputs and cheap files; retain effective SDK/EditorConfig interoperability and current-only profile semantics. | done | `M0005EvidenceTests` (21) run on supplied effective facts and real files, including the three cases moved from the former real-SDK class (top-level element, imported warning-promotion facts, central-package and StyleCop deduplication). Real evaluation, defining sources, central package and path-analyzer items, and nested EditorConfig are verified by one shared fixture, `SdkInteropTests` (5). `M0005SdkEffectiveInteropTests` is removed. |
| CORE-03 | Migrate documentation, relationship and modernization rule tests to real in-memory Roslyn and controlled project context; preserve compiler-backed semantics, effective analyzer options and rule contracts. | done | Roslyn checks run on controlled projects with a small installed reference set (`ControlledReferences`). The serializer discrepancy is resolved: the behavior fixture declares `FrameworkReference Microsoft.AspNetCore.App`, which the controlled description omitted. A probe compared diagnostics and boundary subjects of the real SDK project and the controlled graph; both produced identical signals (4 subjects) after the ASP.NET set was stated. The project-reference M0025 checks (`M0025ArchitectureRuleTests`, `M0025RelationshipAcceptanceTests`, `M0025TestDocumentationRuleTests`) and `M0025BehaviorRuleTests` are Unit, and the relationship class adds a missing-reference negative edge. |
| CLI-01 | Migrate CLI process test families to in-process parser/handler/workflow verification with real product behavior and controlled external boundaries; preserve CLI and autonomous lifecycle contracts. | done | `CliProcessTests.cs` is removed. Former process-based cases are in-process Unit tests (`CliWorkflowUnitTests*`) on `ScriptedRepository`, controlled SDK evaluation and controlled formatter outcomes. Format/normalize argument forwarding is Unit (`CliFormatterForwardingUnitTests`); unknown-path rejection is Autoformat's own target resolution, verified without an SDK (`RewriteEngineRoutingUnitTests`). |
| INT-01 | Minimal real Hygiene interoperability coverage for Git, SDK project evaluation/workspace/analyzer settings and SDK normalization delegation, with distinct justified boundary assertions. | done | Git: `GitInteropTests` (2 tests: repository facts and checkpoint reread). SDK: `SdkInteropTests` (5 tests on one shared two-project fixture). Normalization: `CliNormalizationInteropTests` (one real Autoformat normalize pass on one small committed SDK project; exact changed path, protected native suppression, eligible adjacent rewrite, unchanged neighbour, HEAD and index unchanged). |
| GATE-01 | One representative composed source Hygiene gate path exercising real command wiring, Git/project context and truthful output; no duplicated workflow matrix. | done | `GateTests` (Cli, `[Category("Gate")]`): the profile is written in-process with controlled evaluation; one built CLI `check src/Api.cs` runs against the committed repository; the test asserts exit 0, empty stderr, the independently known review item `Api` as the sampled subject, that the undocumented file is not targeted, and unchanged source, HEAD and status. No CLI bootstrap or normalization runs in setup. |
| VAL-01 | Project-local Unit/Interop/Gate/Release/Stress ownership and authoritative category selection for Hygiene; preserve M0035 unfiltered routine release execution, stress exclusion, exact selector semantics and other tools. | done | `eng/hygiene/validate.ps1 -Category Unit|Interop|Gate` with optional `-Project`. Error paths verified: `-Category` with `-Class` refused; `-Category Stress` refused; unknown category refused; `-Category Gate -Project Core` fails with zero matches. Unfiltered runs exclude Stress. Release path unchanged. |
| PERF-01 | Measure baseline and final comparable Hygiene execution costs, identify expensive remaining operations, report targets and deviations without timing assertions or hiding failures. | done | Measurements below and in the completion note. Objectives recorded as advisory and not met (see Measurements). |
| DOC-01 | Reconcile operative architecture, engineering, agent and planning instructions with delivered test model and boundary ownership; record follow-up workbench scope and limitations; no guide changes. | done | `docs/ARCHITECTURE.md` (command-scoped boundaries, controlled project graph and reference set), `docs/ENGINEERING.md` (Hygiene test model, Interop fixtures, categories, selectors, M0019 commands), `docs/PROJECT-GUIDANCE.md` (status only). Milestone completion note updated with the A1 evidence. |

## Measurements (this executor: Windows 11, .NET 11 SDK, TUnit 1.72.16)

Baselines reused, not rerun: cc8e741 Core 414.6 s and CLI 399.9 s wrapper; M0035 record (e75bbd9) Core 312.8 s, CLI 8m25s; checkpoint 1f40110 Core 237.0 s and CLI 294.9 s wrapper (112 Core and 46 CLI tests).

Final A1 complete routine run (unfiltered, Stress excluded), at the final implementation revision:

| Selection | Result | Runner duration |
|---|---|---|
| Complete Core project (Unit, Interop) | 116 passed | 111.0 s |
| Complete CLI project (Unit, Interop, Gate) | 47 passed | 57.0 s |
| Wall time, complete routine run | exit 0 | 3 m 04.6 s |

Focused class runs during A1 (each through the authoritative script) confirmed each migrated class before the final run; per-category counts are the complete-project figures above.

## Limitations and deviations

- The in-memory Roslyn path with the small framework reference set is cheaper than the earlier full runtime set, but Unit still exceeds the advisory 30 s objective when every Unit family runs together (routine Core Unit is part of a 111 s Core project run). PERF-01 is done by measurement; the target is missed and not hidden.
- The Interop plus Gate advisory objective of 60 s is not met: the SDK Interop fixture (about 60–70 s, one bootstrap and project load) and the CLI normalization fixture (about 46 s, one real Autoformat pass) together exceed it.
- The M0025 project-reference checks and the SDK Interop fixture still build real SDK state; they are separate by design, because compiler and SDK acquisition semantics are not modeled by the controlled provider.
- No change was made to Autoformat's standalone algorithms, its test suite, AgentTrace, AgentSkills, release, CI, the pinned guide, or package identity.

## Amendment accounting

A1 refined existing obligations; all 11 IDs are retained and every row is done. Completion evidence is recorded above and in the milestone completion note.
