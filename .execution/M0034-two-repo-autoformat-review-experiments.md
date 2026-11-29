# Execution Obligation Ledger — M0034

> Planner-seeded completeness inventory. The ready milestone is authoritative; this is not a test matrix or evidence registry.

**Milestone:** `docs/milestones/M0034-two-repo-autoformat-review-experiments.md`  
**Planning base:** workbench `main` `33f438a3c4507ea5ad86ac12bb587adacc682273`  
**State:** AWAITING HUMAN REVIEW — both experimental Draft PRs published; owner review decision pending

## Material obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| TOOL-01 | Pinned current Autoformat Release DLL built outside both target worktrees; same artifact used for both, and actual target SHAs, commands, environment and SDK recorded | done | Release DLL built from workbench `33f438a` in a detached worktree outside both targets (build 8.4 s); used for both targets. Env: Windows 11, SDK `11.0.100-rc.3.26522.148`. Detail in `docs/research/M0034-two-repo-autoformat-experiments.md`. |
| YADG-01 | Fresh YADG `main` baseline, one policy initialization and full mutation-only normalization, preserved raw generated output, new open Draft DO NOT MERGE PR; historical PR #22 untouched | done | Base `1d3342e`. `init` created `.editorconfig` (`ec5a03f`); one `normalize`: 36 selected, 33 changed, 79.088 s (`8ed4ec9`). Draft PR [carlrabbit/yadg#26](https://github.com/carlrabbit/yadg/pull/26). PR #22 untouched. |
| SELF-01 | Fresh workbench `main` baseline separate from planning/implementation, one initialization and full normalization using pinned outside DLL, preserved raw output, new open Draft DO NOT MERGE PR | done | Base `33f438a`. `init` no-op (`ready`, no changes). One `normalize`: 97 selected, 90 changed, 299.858 s (`6504bbe`). Draft PR [carlrabbit/dotnet-ai-code-hygiene#49](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/49). |
| BUILD-01 | One diagnostic root-solution Release build per target formatted result with errors accurately attributed or qualified, no manual target fixes or wider tests | done | yadg `Yadg.slnx`: FAILED, 1 error CS8600 `M0019FocusedTests.cs(345,23)`; untouched baseline build 0 errors; formatter-introduced (`var` → explicit declaration). Workbench `DotNetAiWorkbench.slnx`: succeeded, 0 errors, 11 warnings (1 CS8600 `Autoformat.Cli/Program.cs(140,21)`, formatter-introduced; 10 pre-existing `EnableGenerateDocumentationFile` configuration notices). No fixes applied. |
| REVIEW-01 | Two PRs contain complete reproducibility/build/diff evidence; leave both available for user inline/general comments; obtain actual project-owner review decision before closure and triage selected issues without unauthorized implementation | pending human review | Both PRs contain provenance, commands, timings, notices, build outcomes and limitations. Owner decision not yet received; no comments implemented. |
| DOC-01 | Concise workbench research report with the two PR links and actual results; milestone completion note, index and this ledger reconciled; no generated source patch in research | partial | Research report written (`docs/research/M0034-two-repo-autoformat-experiments.md`), index and milestone state reconciled to awaiting human review. Completion note deferred until owner decision. Also notes that M0030's attribution of the yadg CS8600 as pre-existing is not supported by the untouched-baseline build. |

## Execution / review handoff

The implementation agent publishes the two experimental PRs and records results, then reports **AWAITING HUMAN REVIEW**. The project owner can add inline/general comments. The owner may accept the experiment as sufficiently informative or request a bounded, explicitly agreed milestone amendment/follow-up for selected findings. A comment is not automatic authority for a code correction.

## Completion accounting

Preserve these six IDs and truthfully reconcile them. Do not mark `REVIEW-01` done or the milestone complete without the project-owner decision. No extra receipts, test case maps, repeat timing study, release suite or new review infrastructure.
