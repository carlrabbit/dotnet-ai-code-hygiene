# Execution Obligation Ledger — M0053-agenttrace-token-accounting

> Planner-seeded operational completeness inventory. The ready milestone is authoritative.

**Milestone:** `docs/milestones/M0053-agenttrace-token-accounting.md`
**Updated:** 2026-12-14 (planning)

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Native hook registration and lifecycle-scoped, incremental usage ingestion for both runtimes, without changing ordinary tool hooks or blocking agents. | pending | |
| AC-02 | Claude Code native usage metrics, request reconciliation, and correct parent/subagent and resumed/forked history attribution. | pending | |
| AC-03 | Codex native usage metrics, cumulative-counter accounting, replay/fork/reset handling, and truthful model/actor attribution. | pending | |
| AC-04 | Provider and AgentTrace version provenance, complete/partial/failed capture indicators and sanitized diagnostics, including missing expected usage. | pending | |
| AC-05 | Durable replay-safe usage capture and reconciliation in JSONL and SQLite, preserving existing stored events and privacy. | pending | |
| AC-06 | Provider-specific token reports and queryable usage/capture quality through the existing common SQL analytical engine and selections. | pending | |
| DOC-01 | Accurate CLI help, README, embedded AgentTrace skill, and directly affected architecture/engineering documentation. | pending | |
| VAL-01 | Focused deterministic and real-boundary evidence, bounded live runtime checks, and incremental performance evidence as specified. | pending | |

## Implementation progress / resume context

- Pending implementation from the accepted planning handoff. No product code or tests changed during planning.

## Completion accounting

Keep all IDs and dispositions. Before COMPLETE, effective obligations must match the ready milestone and all must be done; pending, reopened, in progress or blocked prevents COMPLETE. Only a planning amendment may supersede outcomes; preserve original rows and replacement IDs. Actual interruption preserves outstanding work. Use the milestone's separate focused validation for correctness. Record meaningful discoveries and actual blockers here; no one-test-per-obligation proof registry.
