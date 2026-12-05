# Execution Obligation Ledger — M0039-two-channel-workbench-and-planning-extension

> Planner-seeded operational inventory. The milestone is authoritative.

**Milestone:** docs/milestones/M0039-two-channel-workbench-and-planning-extension.md
**Updated:** 2026-12-05 planning

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| DEP-01 | Expose only default and shared development channels: deploy without flags updates default; -Dev updates development, independently of WORKBENCH_DEV; publish complete coordinated artifacts before changing the selected pointer. | pending | — |
| DEP-02 | Resolve launcher selection using WORKBENCH_DEV (unset/empty/0 default, 1 development, other values error); absent selected channel fails without fallback. Remove arbitrary revision selection and public activation/pinning interfaces. | pending | — |
| DEP-03 | Provide protocol-2 fresh-root setup and compatible launcher reuse, rejecting protocol-1 roots without modifying them; preserve provenance and normal foreground forwarding. | pending | — |
| DEP-04 | Provide read-only status for default/development/effective channel and existing command-resolution diagnostics, with missing unselected development treated as normal. | pending | — |
| DOC-01 | Integrate the planner-authored human/engineering/architecture and project authority for the simple normal/development workflow, explicit migration and removal of routine pinning. | pending | — |
| DOC-02 | Integrate planner-authored tool-specific discovery wording and direct-use AgentTrace guidance in the existing embedded skills, preserving command/help contracts and skill ownership. | pending | — |
| PLN-01 | Supply the self-contained, discoverable declarative provider planning extension version 0.1.0, including concrete direct AgentTrace operations and scoped Autoformat completion instructions; no executable integration or automatic consumer registration. | pending | — |
| VAL-01 | Replace the obsolete deployment smoke and README validation requirements with the specified focused channel/migration/provenance checks; run and record the bounded evidence. | pending | — |

Reconcile all effective IDs against the ready milestone; record actual results and preserve evidence through review. Correctness is established through the focused verification, not one proof artifact per row.
