# Execution Obligation Ledger — M0052-hygiene-scanner-redesign

**Milestone:** docs/milestones/M0052-hygiene-scanner-redesign.md
**Updated:** 2026-12-10 (implementation)

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Read-only full/exact-commit differential CLI, rule selection/config/help | done | `check [--base] [--rule] [--output]`, `rules`, `help --agent`, skill; validation before any Git/project work; exit codes 0/2/3/4/5. `CliUnitTests`, `ConfigurationUnitTests`, Gate. |
| AC-02 | Consolidated Git acquisition and real Git boundary | done | Exactly 4 Git processes for any changed-file count, none for full scans; `GitInteropTests` (divergent history, staged/unstaged cancellation, untracked, delete, rename, spaces/non-ASCII, leading dash, invalid ref, clean delta, growing counts with observed process counts). |
| AC-03 | 20 retained rules, rule-specific locality, unsampled results | done | All 20 rules use `RuleContext` projection-based admission with `localityReason`; no sampling or candidate cap; per-candidate 8 excerpts / 24,000 bytes. `LocalityTests` (16), `RuleBehaviorTests`, `SdkInteropTests`. |
| AC-04 | Remove obsolete profile/workflow/audit/modernization machinery | done | Removed engine, profile, audit, formatter delegation, baseline/review/tickets/sampling, modernization and code-style rules, CodeStyle host and dependencies; old `.hygiene` consumer files untouched and ignored. |
| AC-05 | Simplified tests and retained meaningful coverage | done | 147 Unit tests replaced by 43 Unit + 6 Interop + 1 Gate, preserving documentation semantics (EC17–EC21), observation, Git, SDK, CLI and gate guarantees; lifecycle/audit/modernization suites deleted with their code. |
| AC-06 | Comparable performance measurements and residual cost analysis | done | See milestone Completion note. |
| DOC-01 | Reconcile direct product authority and agent help | done | HYGIENE spec rewritten; dormant reference, AGENT-HELP, SPECS, ENGINEERING, ARCHITECTURE updated; sampling/profile/review/rewrite/workflow specs marked historical; skill and `help --agent` rewritten. |
