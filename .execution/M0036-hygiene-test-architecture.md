# Execution Obligation Ledger — M0036

**Milestone:** docs/milestones/M0036-hygiene-test-architecture.md
**Updated:** 2026-11-30 (implementation, PR #54; overall status not COMPLETE — see blocker)

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| ARCH-01 | Explicit command-scoped Hygiene Git, MSBuild evaluation and Roslyn project acquisition boundaries; shared real composition and controlled test inputs without duplicate product logic. | partial | `HygieneDependencies` (Git runner, MSBuild evaluation runner, `ProjectAcquisition`) is threaded through engine, session, profile, audit and CLI; static evaluation cache removed. Real Git semantics are checked by `GitInteropTests` against independently known commits, paths and hunks. Not done: NUL-path, hunk and checkpoint facts are still parsed inside `RepositorySession` rather than returned as typed facts. Typed boundary added this round: `RepositoryBoundary` (HEAD, status entries, merge base, paths changed since base, hunks) with `GitRepositoryAdapter` as the only place that builds Git commands and decodes output; `RepositorySession` and `ReadOnlyAuditEngine` consume typed facts; `HygieneDependencies.RepositoryFor` lets tests inject facts (`ControlledDependencies.TypedFacts`). Verified: Core Unit 68/68, Core Interop 42/42, GitInteropTests 1/1, Cli Unit 22/22. Remaining raw Git: CLI autonomous checkpoint `RunProcess` in Program.cs. |
| ARCH-02 | In-process Hygiene CLI command handling with explicit invocation context, output and external operation dependencies; unchanged real executable composition and exit/output contracts. | partial | `Program.Main` is the host binding over `HygieneCommandLine` with `CliInvocation`. Parser, help, version, error and rules routes run in-process on controlled dependencies (`CliCommandUnitTests`). Not done: update/tool-install process paths are not separated from policy. |
| CORE-01 | Migrate repository/session, lifecycle, persistence and gate/audit tests to cheap behavior verification, retaining material scope, safety, identity and atomicity guarantees. | partial | `LifecycleTests` Unit methods run on controlled Git/SDK inputs; the summary-rule, explicit-target and stale-ignore checks moved from Interop to Unit this round. Remaining Interop: profile idempotence, durable handoff and latest-run publication (real persistence through real Git/SDK). `GateLocalReviewTests` and the ExhaustiveAudit families are not migrated. |
| CORE-02 | Migrate profile/configuration tests to controlled evaluated inputs and cheap files; retain effective SDK/EditorConfig interoperability and current-only profile semantics. | partial | Real SDK evaluation contract is checked by `SdkInteropTests`: Debug/Release configuration, imported Release-only property, defining source (explicit Compile Include = project file; default glob = SDK DefaultItems props), evaluated Compile membership. Bootstrapped controlled evaluation covers Unit profile tests. `M0005EvidenceTests` (21) not migrated. |
| CORE-03 | Migrate documentation, relationship and modernization rule tests to real in-memory Roslyn and controlled project context; preserve compiler-backed semantics, effective analyzer options and rule contracts. | partial | Resolved the reported in-memory discrepancy (see Investigation below). `RoslynModernizationAnalyzerTests` (16) and migrated M0025 checks run on in-memory Roslyn with real `.editorconfig` analyzer-config documents. M0025 relationship checks that need SDK references stay Interop. |
| CLI-01 | Migrate CLI process test families to in-process parser/handler/workflow verification with real product behavior and controlled external boundaries; preserve CLI and autonomous lifecycle contracts. | in progress | Planning decision (this round): workflow cases move to controlled typed facts and controlled SDK; real Git is not retained as a suite. Not yet migrated: the 26 `CliProcessTests` workflow cases (still Interop, real Git and SDK). Prerequisites now in place: typed repository boundary; still needed: typed MSBuild evaluation outcome and formatter outcome seams for normalize/format/bootstrap. |
| INT-01 | Minimal real Hygiene interoperability coverage for Git, SDK project evaluation/workspace/analyzer settings and SDK normalization delegation, with distinct justified boundary assertions. | partial | Git: one real repository (`GitInteropTests`, 1 test, no SDK). SDK: one real fixture (`SdkInteropTests`, 4 tests, built once per process, never mutated). Normalization delegation is still covered by two real CLI tests in `CliProcessTests` (`NormalizeMutatesAcrossBatchedProjects…`, `NativeSuppressionsAreValidated…`); not yet consolidated into a Hygiene normalization fixture. |
| GATE-01 | One representative composed source Hygiene gate path exercising real command wiring, Git/project context and truthful output; no duplicated workflow matrix. | done | `GateTests` (Cli, `[Category("Gate")]`): builds CLI process `check --output json` on a committed SDK repo; asserts exit 0, empty stderr, independent finding `docs.summary.required` on `src/Undocumented.cs|Undocumented`, and unchanged HEAD, empty status and unchanged source. Passed. |
| VAL-01 | Project-local Unit/Interop/Gate/Release/Stress ownership and authoritative category selection for Hygiene; preserve M0035 unfiltered routine release execution, stress exclusion, exact selector semantics and other tools. | partial | `eng/hygiene/validate.ps1 -Category Unit|Interop|Gate` (native tree-node filter, optional `-Project`, exclusive with `-Class`/`-Method`); Stress refused; overall zero fails; project-named zero fails. Verified: `-Category Gate` (Cli runs 1, Core zero allowed in aggregate), `-Category Unit` (Core 67, Cli 17). Not yet verified in this round: invalid-combination and Stress-refusal error paths re-run after the new classes. Release path unchanged (unfiltered). |
| PERF-01 | Measure baseline and final comparable Hygiene execution costs, identify expensive remaining operations, report targets and deviations without timing assertions or hiding failures. | partial | See Measurements. Baseline numbers were reused, not re-run. Final complete routine run recorded. Comparability limitation: earlier baseline was on the same executor but the Cli baseline binary was built during edits. |
| DOC-01 | Reconcile operative architecture, engineering, agent and planning instructions with delivered test model and boundary ownership; record follow-up workbench scope and limitations; no guide changes. | done | `docs/ARCHITECTURE.md` (command-scoped dependencies), `docs/ENGINEERING.md` (Hygiene categories, selectors, migration status), `AGENTS.md` (category selector pointer), `docs/PROJECT-GUIDANCE.md` (implementation-status bullet; policy text unchanged). Follow-up scope recorded in the milestone completion note. |

## Investigation: reported in-memory Roslyn discrepancy

- Reproduced with a probe on the same source: production (real SDK) and in-memory fixture produce identical `docs.summary.required` findings (10 = 10) when the project has `TargetFramework`.
- The Interop test that disagreed used a project with **no** `TargetFramework`. Without framework references the record's symbol is a constructor (`PositionalRecord(int)`) and the positional-property branch is skipped, so `T:…PositionalRecord.Value` is not reported. That shape is not a supported project shape.
- Resolution: the test is now Unit on the supported shape and asserts the product-spec positional finding; `SdkInteropTests` asserts the same anchor on the real SDK with a target framework.
- No expensive Interop retained for this reason.

## Measurements (this executor, Windows 11, .NET 11 rc.3 SDK, TUnit 1.72.16)

| Run | Wall / runner | Result |
|---|---|---|
| M0035 record (`e75bbd9`) | Core 312.8 s; Cli 8m25s | historical |
| Baseline Core, cc8e741 (session, reused) | 414.6 s wrapper | 102 passed |
| Baseline Cli, cc8e741 (session, reused) | 399.9 s wrapper | 43 passed |
| Checkpoint ea51a18 Core / Cli | 249.8 s / 261.6 s wrapper | 106 / 43 passed |
| Final Core Unit category | 29.4 s (runner) | 67 passed |
| Final Cli Unit class | 4.6 s (runner) | 17 passed |
| Final Cli Gate | 54.2 s (runner) | 1 passed |
| Final SDK Interop class | 55.4 s (runner) | 4 passed |
| Final GitInteropTests | 3.4 s (runner) | 1 passed |
| **Final complete routine run (unfiltered, Stress excluded)** | **Core 237.0 s wrapper, Cli 294.9 s wrapper, total wall 544 s** | **Core 109 passed, Cli 43 passed, exit 0** |

Comparison: the baseline Core+Cli wrapper total of about 814 s (this session) falls to 544 s, a reduction of about 33 %. The earlier M0035 record (about 818 s for Core+Cli) gives the same order. The Core Unit category is at the 30 s objective; Interop+Gate is not (Cli Gate 54 s plus SDK Interop 55 s already exceed 60 s together) and is recorded as a deviation.

Expensive remaining operations: each real SDK bootstrap (`ProfileManager.Bootstrap` runs `dotnet msbuild` evaluations), each CLI process start (Gate), and the 26 remaining CLI workflow cases that run real SDK and Git. The `Git` helper in `LifecycleTests` bootstraps the real SDK after every `git init`; this is why Interop tests were expensive.

## Blocker (CLI-01 decision for planning)

The milestone asks CLI workflow tests to run "real application logic with controlled external boundaries", and says Git semantics belong to Git Interop, and that the SDK must not be re-run per CLI branch. The 26 remaining workflow cases need real committed history (base/remote/merge-base), SDK-applied format/normalize, and baseline/audit persistence. A scripted Git fake that reproduces those semantics would duplicate the Git behavior the milestone forbids duplicating. Options:

1. Keep these cases Interop (real Git and SDK), documented as workflow Interop. Recommended: it is faithful and bounded (one class, 26 cases).
2. Migrate them to a controlled Git plus controlled SDK composition with independent expectations, accepting a larger scripted-Git fixture.

Until planning decides, CLI-01 is blocked, and so are the dependent final CLI workflow and VAL-01 objectives.

## Remaining work (not blocked, not started)

- CORE-01/02: `GateLocalReviewTests`, `M0005EvidenceTests`, and the three Lifecycle persistence Interop methods.
- INT-01 normalization: consolidate the two real Autoformat delegation tests into one Hygiene normalization fixture.
- ARCH-01: typed Git facts (NUL paths, hunks, checkpoint reread) returned from the adapter.
- ARCH-02: separate update/tool-install process paths from policy.
- VAL-01: re-run the invalid-combination and Stress-refusal error paths.
