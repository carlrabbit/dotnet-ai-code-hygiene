# Execution Obligation Ledger — M0034

> Planner-seeded completeness inventory. The ready milestone is authoritative; this is not a test matrix or evidence registry.

**Milestone:** `docs/milestones/M0034-two-repo-autoformat-review-experiments.md`  
**Planning base:** workbench `main` `33f438a3c4507ea5ad86ac12bb587adacc682273`  
**State:** pending execution; explicit project-owner review required before closure

## Material obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| TOOL-01 | Pinned current Autoformat Release DLL built outside both target worktrees; same artifact used for both, and actual target SHAs, commands, environment and SDK recorded | pending | |
| YADG-01 | Fresh YADG `main` baseline, one policy initialization and full mutation-only normalization, preserved raw generated output, new open Draft DO NOT MERGE PR; historical PR #22 untouched | pending | |
| SELF-01 | Fresh workbench `main` baseline separate from planning/implementation, one initialization and full normalization using pinned outside DLL, preserved raw output, new open Draft DO NOT MERGE PR | pending | |
| BUILD-01 | One diagnostic root-solution Release build per target formatted result with errors accurately attributed or qualified, no manual target fixes or wider tests | pending | |
| REVIEW-01 | Two PRs contain complete reproducibility/build/diff evidence; leave both available for user inline/general comments; obtain actual project-owner review decision before closure and triage selected issues without unauthorized implementation | pending | |
| DOC-01 | Concise workbench research report with the two PR links and actual results; milestone completion note, index and this ledger reconciled; no generated source patch in research | pending | |

## Execution / review handoff

The implementation agent publishes the two experimental PRs and records results, then reports **AWAITING HUMAN REVIEW**. The project owner can add inline/general comments. The owner may accept the experiment as sufficiently informative or request a bounded, explicitly agreed milestone amendment/follow-up for selected findings. A comment is not automatic authority for a code correction.

## Completion accounting

Preserve these six IDs and truthfully reconcile them. Do not mark `REVIEW-01` done or the milestone complete without the project-owner decision. No extra receipts, test case maps, repeat timing study, release suite or new review infrastructure.
