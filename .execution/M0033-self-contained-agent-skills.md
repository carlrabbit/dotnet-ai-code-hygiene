# Execution Obligation Ledger — M0033: Self-Contained Agent Skills

**Milestone:** `docs/milestones/M0033-self-contained-agent-skills.md`  
**Status:** planner-seeded, pending implementation  
**Scope:** portable bundled skills + show/sync for Autoformat, transitional Hygiene and AgentTrace. The **guide 1.1.1 snapshot/pin upgrade is completed by planning** and is not an implementer obligation.

## Material obligations

| ID | Outcome to account for | Status | Brief implementation result / blocker |
|---|---|---|---|
| CLI-01 | Three tools expose common skill show/sync command surfaces, help and parsing without altering existing CLI behavior | pending | |
| CONTENT-01 | One checked-in canonical embedded portable SKILL.md per tool with valid distinct frontmatter and truthful app-specific guidance | pending | |
| SHOW-01 | Byte-exact stdout skill content from any working directory including outside Git, with no side effects | pending | |
| SYNC-01 | Explicit relative/absolute skills-root targets install correct named directories and preserve other skills | pending | |
| UPDATE-01 | Fingerprint ownership, idempotent no-op, managed content update, local modification/unowned conflict and explicit scoped force | pending | |
| SAFE-01 | Reject invalid/colliding/redirected destinations safely; stage replacements and never alter unrelated files or implicit global targets | pending | |
| PACKAGE-01 | Each tool owns embedded skill bytes without source-tree dependency, preserving tool identities; one local packed execution confirms behavior | pending | |
| INTEGRATION-01 | Existing Autoformat, Hygiene and AgentTrace routing/state remain unaffected; skill commands do not execute product work | pending | |
| DOC-01 | Product usage/help/architecture/engineering documents match the skill interface, target root semantics and no-registry distribution | pending | |
| TEST-01 | Focused deterministic/CLI tests for resource parity, frontmatter, sync safety/update, no product side effects and packaged boundary | pending | |

## Implementation progress / resume context

No implementation initiated by the planner. Read the ready milestone, this ledger, referenced project authority and current CLI source/tests. Own the decomposition and reversible internal mechanisms. Use the actual pinned 1.1.1 guide only for separate planning/review work, not as an obligatory implementer research step.

## Amendments

None. When a future planning correction changes material obligation meaning, preserve IDs where appropriate, record traceable replacements/superseded entries and use `reopened` for newly invalidated implementation evidence under 1.1.1. Do not silently drop obligations.

## Completion accounting

Before declaring completion, reconcile all ten effective obligations as done with concise actually observed outcomes and focused verification, note blockers, and fill the milestone completion note. This is a material-outcomes ledger, not a proof registry, per-obligation test matrix or aggregate release gate.
