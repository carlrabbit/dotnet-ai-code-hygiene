# Execution Obligation Ledger — M0052-hygiene-scanner-redesign

**Milestone:** docs/milestones/M0052-hygiene-scanner-redesign.md
**Updated:** 2026-12-10 (planner review; C1 ready)

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Read-only full/exact-commit differential CLI, rule selection/config/help | done | `check [--base] [--rule] [--output]`, `rules`, `help --agent`, skill; validation before any Git/project work; exit codes 0/2/3/4/5. `CliUnitTests`, `ConfigurationUnitTests`, Gate. |
| AC-02 | Consolidated Git acquisition and real Git boundary | done | Exactly 4 Git processes for any changed-file count, none for full scans; `GitInteropTests` (divergent history, staged/unstaged cancellation, untracked, delete, rename, spaces/non-ASCII, leading dash, invalid ref, clean delta, growing counts with observed process counts). |
| AC-03 | 20 retained rules, rule-specific locality, unsampled results | correction required | All 20 rules use `RuleContext` projection-based admission with `localityReason`; no sampling or candidate cap; per-candidate 8 excerpts / 24,000 bytes. `LocalityTests` (16), `RuleBehaviorTests`, `SdkInteropTests`. |
| AC-04 | Remove obsolete profile/workflow/audit/modernization machinery | done | Removed engine, profile, audit, formatter delegation, baseline/review/tickets/sampling, modernization and code-style rules, CodeStyle host and dependencies; old `.hygiene` consumer files untouched and ignored. |
| AC-05 | Simplified tests and retained meaningful coverage | correction required | 147 Unit tests replaced by 43 Unit + 6 Interop + 1 Gate, preserving documentation semantics (EC17–EC21), observation, Git, SDK, CLI and gate guarantees; lifecycle/audit/modernization suites deleted with their code. |
| AC-06 | Comparable performance measurements and residual cost analysis | correction required | See milestone Completion note. |
| DOC-01 | Reconcile direct product authority and agent help | correction required | HYGIENE spec rewritten; dormant reference, AGENT-HELP, SPECS, ENGINEERING, ARCHITECTURE updated; sampling/profile/review/rewrite/workflow specs marked historical; skill and `help --agent` rewritten. |

## C1 — Planner correction tracking

Reviewed head: d59c5bf92207aa3bdf2415a1bf498cbe9eb92ab0. Earlier implementation evidence above is preserved. AC-01/02 largely accepted and AC-04 accepted; preserve their guarantees. C1 is the effective correction contract.

| ID | Parent obligations | Required correction | Status / evidence |
|---|---|---|---|
| C1-01 | AC-03 | Rule-owned cross-file/deletion locality | pending |
| C1-02 | AC-03 | Individual abstraction relationships and changed-side anchors | pending |
| C1-03 | AC-03, AC-05 | Occurrence-aware signal matching and rule-specific removal relevance | pending |
| C1-04 | AC-06 | Shared relationship facts and focused comparative measurements | pending |
| C1-05 | AC-05 | Discriminating compact locality regressions | pending |
| C1-06 | DOC-01 | Reconcile operative authority and completion evidence | pending |
