# Execution Obligation Ledger — M0037

> Planner-seeded completeness inventory. The ready milestone is authoritative; this is not a test matrix or evidence registry.

**Milestone:** `docs/milestones/M0037-execution-metrics-autoformat-architecture.md`
**Planning base:** `d10f24acd2177212848a8c58259734ee8aa76dd3`
**Implementation branch:** `implementation/m0037-execution-metrics-autoformat-architecture` (PR #66, draft, targets the planning branch)
**State:** implementation incomplete / paused under Amendment A1. Not COMPLETE; not BLOCKED (no unavailable essential prerequisite or unresolved material decision). Next action listed below.
**Last successful revision with validated changes:** the commit containing this ledger update (see git log); validated code commit `ebd5c41`.

| ID | Current status | Material outcome / evidence |
|---|---|---|
| MET-01 | partial | Shared record, hierarchical monotonic timing, versioned JSON and stderr summary. A1 integrity fix applied: resource probes run outside the recorder gate. Still missing: synthetic overlapping-interval, concurrent-closure and writer-failure tests; invocation-owned selected-file workload totals. |
| MET-02 | partial | Scoped CPU, memory, GC, working set, host memory/CPU and I/O-unavailable observations with explicit status and reason in the normalize records. Missing: discriminating tests for missing-vs-zero and retained-handle fallback. |
| MET-03 | partial | Opt-in `--metrics`, reserved destination before action, exit fidelity, stdout/exit parity verified manually. Hygiene double reservation fixed (outer wrapper only; sync target forbidden). AgentTrace configured store and lock paths not yet forbidden. Missing: AgentTrace secret-sentinel test and skill/destination contrast tests. |
| MET-04 | partial | Autoformat phases and Git/dotnet child processes instrumented; Hygiene and AgentTrace root spans present. Not done: Hygiene internal adapters (repository, MSBuild, detached launch) and AgentTrace store/projection operations are not individually instrumented. |
| AUTO-01 | partial | Pruned discovery with one owner index; explicit single-file path reuses an already loaded project (no second evaluation). Missing: real-fixture contrast tests (conditional/removed/linked file, junction) and symlink/reparse rejection tests. |
| AUTO-02 | partial | Greedy solution batching with uncovered-project batches; Workbench and YADG output parity confirmed by source hashes. Missing: a direct test that each file has exactly one owner per SDK phase. |
| AUTO-03 | done (evidenced fallback) | One bounded trial: `dotnet msbuild -getItem:Compile` matched 9 of 9 disk files on Autoformat.Core but did not give resolved LangVersion or implicit generated sources. Decision: retain the single workspace with command-scoped reuse. Evidence: `docs/research/evidence/M0037/acquisition-trial-msbuild-getitem.json`. |
| AUTO-04 | partial | Explicit restore per distinct root before SDK phases; SDK phases with `--no-restore`; post-restore verification of HEAD, cached index and selected sources (test `RestoreThatChangesSourceStopsBeforeAnyFormatterAndIsNotOverwritten` passes). Consolidation decision: retain separate style and whitespace phases (`dotnet format` takes one subcommand per invocation). Missing: ordered-root, failed-restore and partial-style-failure tests. |
| AUTO-05 | partial | Snapshot reuse for modernization and one final read/write pass; source bytes read once per file in the final pass. Measured reduction in acquisition passes (2 to 1 for YADG). Missing: file-read count assertion test. |
| VAL-01 | partial | Authoritative validators: Autoformat (CorrectionContractTests 26/26 after changes), Hygiene Unit (109 + 45 passing before the final validator rerun), AgentSkills and AgentTrace rerun below. Missing: discriminating metrics tests (exclusive time, concurrency, destination rejection, disabled parity) and the git-label regression test. |
| PERF-01 | partial | Both disposable baselines measured for both architectures with identical source hashes: YADG (baseline 122.6 s, redesign 89.7 s, 39 files) and Workbench (baseline 299.0 s, redesign 134.3 s, 122 files). Limited to phase-level records; no deeper path/resource analysis. Evidence: `docs/research/M0037-execution-metrics-results.md`, `docs/research/evidence/M0037/`. |
| DOC-01 | partial | Added `docs/specs/EXECUTION-METRICS.md`, linked from `docs/SPECS.md`; research record with measurement identities, superseded observations and decisions. Missing: ARCHITECTURE.md, ENGINEERING.md, REWRITES.md, README, CLI help and embedded skill updates for `--metrics`. |

Keep one current status per ID and retain evidence/limitations in completion notes. Baseline and redesigned performance measurements are investigative, not hard timing gates. No M0034 review or release acceptance implied.

## Next action (exact)

1. MET-04: instrument Hygiene composition adapters and AgentTrace store operations at owning boundaries, passing the invocation root from `Handle` into `TraceService`.
2. VAL-01: add the discriminating metrics tests (exclusive time, concurrency, failure closure, destination rejection, disabled parity) and the git-label regression test; run `eng/agentskills/validate.ps1` and `eng/agenttrace/validate.ps1` with class selectors.
3. AUTO-01/02/04/05: add the listed fixture tests and run the Autoformat validator with class selectors.
4. DOC-01: update ARCHITECTURE.md, ENGINEERING.md, REWRITES.md, README and CLI help/skill text for `--metrics`.
5. Update PR #66 description and mark each ID's final status here.

## A1 checkpoint handoff

PR #66 head `b20c92064c48a6abc2d22aafc907ea1ea2e22ed6` reported partial implementation and YADG comparison with local-only evidence. A1 merged into the implementation branch (`e98daf3`). Evidence recovered and sanitized (`ab72266`, `3275fe2`), correctness fixes applied, acquisition decision and Workbench comparison recorded.
