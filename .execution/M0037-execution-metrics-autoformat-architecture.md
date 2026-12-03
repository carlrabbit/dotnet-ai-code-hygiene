# Execution Obligation Ledger — M0037

> Planner-seeded completeness inventory. The ready milestone is authoritative; this is not a test matrix or evidence registry.

**Milestone:** `docs/milestones/M0037-execution-metrics-autoformat-architecture.md`
**Planning base:** `d10f24acd2177212848a8c58259734ee8aa76dd3`
**State:** implementing; A1 bounded continuation prepared after PR #66 draft (all 12 obligations retained; reconcile actual progress on implementation branch)

| ID | Current status | Material outcome / evidence |
|---|---|---|
| MET-01 | pending | Shared command-scoped execution record, hierarchical monotonic timings, workload counters and portable versioned JSON/human summary. |
| MET-02 | pending | Truthful scoped CPU, memory, I/O, host and concurrency observations, explicit availability and limitations. |
| MET-03 | pending | Opt-in reporting, failure/exit fidelity, safe output separation and sensitive-data protection across all three CLIs. |
| MET-04 | pending | Instrument real Autoformat, Hygiene, AgentTrace operations and subprocess boundaries, including delegated Autoformat without duplicate invocation roots. |
| AUTO-01 | pending | Pruned source/project discovery and indexed deterministic effective document ownership. |
| AUTO-02 | pending | Maximal useful solution coverage plus uncovered-project batches, exactly one owner per file per SDK phase. |
| AUTO-03 | pending | Narrow evaluated project acquisition, tested against real MSBuild membership/parse options; bounded safe fallback. |
| AUTO-04 | pending | Explicit restore ownership with no-restore fidelity and preserved SDK style/whitespace semantics; bounded consolidation decision. |
| AUTO-05 | pending | Eliminate avoidable file reads/parses and repeated acquisition within phase boundaries; preserve A4 and mutation/policy contracts. |
| VAL-01 | pending | Focused deterministic and representative real-boundary verification across affected tools, without broad test migration or release. |
| PERF-01 | pending | Comparable instrumented before/after execution records on both authorized disposable repository baselines, with path/resource analysis. |
| DOC-01 | pending | Reconcile operative architecture, specs, engineering, CLI help/skills and ledger, and record bounded experiment decisions and remaining limitations. |

Keep one current status per ID and retain evidence/limitations in completion notes. Baseline and redesigned performance measurements are investigative, not hard timing gates. No M0034 review or release acceptance implied.

## A1 checkpoint handoff

PR #66 head `b20c92064c48a6abc2d22aafc907ea1ea2e22ed6` reports partial implementation and YADG comparison, with local-only evidence. No row promoted to done by planner on that report alone. Recover evidence, reconcile each row, and resume under A1 in the primary milestone. Baseline artifact checkpoint `e3e5ee93af57fd00672c226286d5ebd0783e00be`. Outstanding correctness, Workbench comparison, bounded acquisition trial, authoritative focused verification and documentation. No genuine blocker established by current draft report.
