# Execution Obligation Ledger — M0053-agenttrace-token-accounting

> Planner-seeded operational completeness inventory. The ready milestone is authoritative.

**Milestone:** `docs/milestones/M0053-agenttrace-token-accounting.md`
**Updated:** 2026-12-14 (complete; final affected validation passed)

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Native hook registration and lifecycle-scoped, incremental usage ingestion for both runtimes, without changing ordinary tool hooks or blocking agents. | complete | Stop is a flush trigger, tool hooks do not open transcripts, and hook failures stay best-effort. Candidate status reports existing configs partial (Claude 9/10; Codex 8/9); no configuration was edited. |
| AC-02 | Claude Code native usage metrics, request reconciliation, and correct parent/subagent and resumed/forked history attribution. | complete | Request/message identity projection keeps revisions once and preserves owner/time; resume baseline and late-child prefix gaps are explicit; inherited known IDs deduplicate. Ambiguous new child prefix requests are marked partial. |
| AC-03 | Codex native usage metrics, cumulative-counter accounting, replay/fork/reset handling, and truthful model/actor attribution. | complete | Cumulative snapshots become same-stream deltas; repeated snapshots add zero; decreases stay partial; optional cache-write and context gauge are retained. New/resumed prefixes baseline safely. Cross-thread parent lineage is intentionally not inferred and is documented. |
| AC-04 | Provider and AgentTrace version provenance, complete/partial/failed capture indicators and sanitized diagnostics, including missing expected usage. | complete | Provider transcript/CLI versions and AgentTrace version are stored; malformed/missing expected usage and unknown baselines use sanitized reason codes. |
| AC-05 | Durable replay-safe usage capture and reconciliation in JSONL and SQLite, preserving existing stored events and privacy. | complete | Focused tests cover JSONL and SQLite, retry/concurrent callbacks, partial tail and export redaction. Cursor advances once after event append per callback; identities keep the effective projection idempotent. |
| AC-06 | Provider-specific token reports and queryable usage/capture quality through the existing common SQL analytical engine and selections. | complete | `claude_usage`, `codex_usage`, `token_captures`, `report tokens`, shared selections and SQL schema/help are implemented; raw revisions remain available. |
| DOC-01 | Accurate CLI help, README, embedded AgentTrace skill, and directly affected architecture/engineering documentation. | complete | All four docs updated; candidate help/schema inspected and candidate `skill show` matches source with platform newline normalization. |
| VAL-01 | Focused deterministic and real-boundary evidence, bounded live runtime checks, and incremental performance evidence as specified. | complete | Focused checks: TokenUsageTests 7/7, NativeHookTests 14/14, AnalyticalReportTests 9/9, AnalyticalWindowAndParityTests 12/12. Scoped Autoformat normalize ran on 11 changed C# paths at clean checkpoint `5acae22`; final `eng/agenttrace/validate.ps1` passed 65/65 in 33.3 s. Claude 2.1.333 and Codex 0.174.0 harmless read/resume checks fed actual transcript suffixes to candidate CLI. Scale: Claude 470,211 B/352 ms initial, 195 ms no-growth, 1-line suffix/271 ms; Codex 490,212 B/342 ms initial, 214 ms no-growth, 2-line suffix/259 ms. |

## Implementation progress / resume context

- Reconciled onto the existing branch at the accepted baseline; the pre-existing untracked `.execution/validation/` directory was not touched.
- Implemented provider readers and effective SQL/report projections. Scale review removed per-line cursor writes in favor of one atomic cursor advance per callback after observations are appended.
- Added explicit partial handling for resumed baselines, late Claude subagent transcript attachment, and incomplete later Claude request revisions so known earlier metrics remain available.
- Bounded live turns ran only in disposable adopted repositories. Runtime hook status describes the old installed registration and does not qualify candidate Stop execution. Persistent hook/trust settings remain unchanged.
- Clean implementation checkpoint `5acae22` was used for scoped Autoformat normalization in a clean disposable worktree; the ignored, pre-existing `.execution/validation/` remained untouched. Formatter changes were reviewed and transferred to the branch.
- Final affected validation: `eng/agenttrace/validate.ps1` — 65/65 passed in 33.3 seconds after normalization. Focused results are recorded in VAL-01 above. Content-only embedded skill changes were verified with candidate `skill show` bytes after newline normalization; `eng/agentskills/validate.ps1` was not required because discovery/sync behavior did not change.
- Final installed AgentTrace report for the active native Codex session showed 486 hook-observed events, 130 paired commands, 2 command starts without ends, and no unmatched ends or cross-actor overlaps. The session was still active; no manual or synthetic stop was added. The report is activity-trace evidence from the installed tool, not candidate token-accounting output.
- Final delivery: commits `5acae22` (implementation/checkpoint) and `a7ea084` (completion evidence) are pushed to `planning/M0053-agenttrace-token-accounting`; PR #82 is open as a draft at head `a7ea084`. No merge, release, publish, deployment or persistent hook/trust change was made.

## Completion accounting

Keep all IDs and dispositions. Before COMPLETE, effective obligations must match the ready milestone and all must be done; pending, reopened, in progress or blocked prevents COMPLETE. Only a planning amendment may supersede outcomes; preserve original rows and replacement IDs. Actual interruption preserves outstanding work. Use the milestone's separate focused validation for correctness. Record meaningful discoveries and actual blockers here; no one-test-per-obligation proof registry.
