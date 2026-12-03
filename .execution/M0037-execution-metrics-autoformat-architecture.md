# Execution Obligation Ledger — M0037

> Planner-seeded completeness inventory. The ready milestone is authoritative; this is not a test matrix or evidence registry.

**Milestone:** `docs/milestones/M0037-execution-metrics-autoformat-architecture.md`
**Planning base:** `d10f24acd2177212848a8c58259734ee8aa76dd3`
**Implementation branch:** `implementation/m0037-execution-metrics-autoformat-architecture` (PR #66, draft, targets the planning branch)
**State:** all 12 obligations evidenced under Amendment A1. Aggregate `eng/validate.ps1` passed on the final revision (log: `val-aggregate-final2.log`, "Development validation passed"). Not merged; the PR remains a draft for review.
**Last revision with validated changes:** the commit containing this ledger update (see git log); last validated code commit `c3f8ed9`, last docs fix `5109e2c`.

| ID | Current status | Material outcome / evidence |
|---|---|---|
| MET-01 | done | Shared record with hierarchical monotonic timing, versioned JSON and stderr summary; resource probes run outside the recorder gate. Tests: overlapping-interval exclusive time, incomplete closure of open children, writer failure on a closed reservation, disabled parity, invocation-owned `selectedFiles` workload total. |
| MET-02 | done | Scoped CPU, memory, GC, working set, host memory/CPU and I/O-unavailable observations with explicit status and reason. Tests: unavailable counters are null and `unavailable` (never zero); a measured zero delta is `measured` zero; a decreasing counter (retained-handle fallback) is `unavailable` with `counterUnavailable`. |
| MET-03 | done | Opt-in `--metrics`, destination reserved before the action. Refused: existing files, working directory or repository (including `.git`), explicit `--out`, missing parent, reparse ancestors, and AgentTrace's configured JSONL store, SQLite database with `-wal`/`-shm`/`-journal`, and lock directory. Hygiene reserves once (root wrapper; the skill subcommand adds no second reservation). Sensitive AgentTrace note text is absent from the record. |
| MET-04 | done | Autoformat phases and Git/`dotnet` child processes; Hygiene real adapters (repository facts, MSBuild evaluation, `dotnet` commands, detached start); AgentTrace store open, lock, append and read. |
| AUTO-01 | done | Pruned discovery with one owner index; explicit single-file path reuses an already loaded project. Explicit targets reached through a junction are rejected before any read (test). Removed explicit target rejected before any phase (test). A file removed from compilation with `Compile Remove` is never handed to a phase or rewritten (test). |
| AUTO-02 | done | Greedy solution batching with uncovered-project batches. Test: each selected file is owned by exactly one batch in each SDK phase (two-project fixture). Workbench and YADG output parity confirmed by source hashes. |
| AUTO-03 | done (evidenced fallback) | One bounded trial: `dotnet msbuild -getItem:Compile` matched 9 of 9 disk files on Autoformat.Core but did not give resolved LangVersion or implicit generated sources. Decision: retain the single workspace with command-scoped reuse. Evidence: `docs/research/evidence/M0037/acquisition-trial-msbuild-getitem.json`. |
| AUTO-04 | done | Explicit restore per distinct root before SDK phases; SDK phases with `--no-restore`; post-restore verification of HEAD, cached index and selected sources. Tests: restore mutation stop, restore ordering, failed-restore stop, and partial style failure (inspectable mutation, file named in the error). Consolidation decision: separate style and whitespace phases retained. |
| AUTO-05 | done | Snapshot reuse for modernization; one final read/write pass. Test: snapshot span reads each file once, modernization reads none, final pass reads once. The changed-path verification (`finalize`) reads the final bytes once more for truthful reporting; it does not reread the snapshot. |
| VAL-01 | done | Authoritative validators on the final revision: aggregate `eng/validate.ps1` passed (autoformat, hygiene, agenttrace, agentskills, readme-policy, self-host). Per-project: Autoformat 73/73, AgentSkills 30/30, AgentTrace 15/15, Hygiene Core 109/109, Hygiene Cli 46/46. |
| PERF-01 | done | Both disposable baselines measured for both architectures with identical source hashes: YADG (baseline 122.6 s, redesign 89.7 s, 39 files) and Workbench (baseline 299.0 s, redesign 134.3 s, 122 files). Single runs, investigative, not a timing gate; phase-level records only. Evidence: `docs/research/M0037-execution-metrics-results.md`, `docs/research/evidence/M0037/`. |
| DOC-01 | done | `docs/specs/EXECUTION-METRICS.md` (limitations reconciled with implemented coverage), `ARCHITECTURE.md`, `specs/REWRITES.md`, `README.md`, `ENGINEERING.md`, research record, and `--metrics` guidance in all three embedded `SKILL.md` files. CLI help text verified: the `--metrics` description is registered on every CLI. |

Keep one current status per ID and retain evidence/limitations in completion notes. Baseline and redesigned performance measurements are investigative, not hard timing gates. No M0034 review or release acceptance implied.

## Known limitations

- Performance figures are single runs per architecture; they are not acceptance gates.
- Disk I/O is unavailable on this platform and is reported as `unavailable`.
- Resource observations are best effort.
- The stray folder `C:\srcC\General\m0037-runs\runs\yadg-baseline` (outside the repository) was not removed; it is local evidence scratch and can be deleted by the user.

## A1 checkpoint handoff

PR #66 head `b20c92064c48a6abc2d22aafc907ea1ea2e22ed6` reported partial implementation and YADG comparison with local-only evidence. A1 merged into the implementation branch (`e98daf3`). Evidence recovered and sanitized (`ab72266`, `3275fe2`), correctness fixes applied, acquisition decision and Workbench comparison recorded. Remaining obligations closed in `a626308`, `75a8477`, `c3f8ed9` and `5109e2c`.
