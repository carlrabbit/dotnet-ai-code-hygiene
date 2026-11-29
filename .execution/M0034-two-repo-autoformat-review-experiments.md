# Execution Obligation Ledger — M0034

> Planner-seeded completeness inventory. The ready milestone is authoritative; this is not a test matrix or evidence registry.

**Milestone:** `docs/milestones/M0034-two-repo-autoformat-review-experiments.md`  
**Planning base:** workbench `main` `33f438a3c4507ea5ad86ac12bb587adacc682273`  
**State:** A2 planning correction issued; correction implementation pending; initial experiments complete

## Material obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| TOOL-01 | Pinned current Autoformat Release DLL built outside both target worktrees; same artifact used for both, and actual target SHAs, commands, environment and SDK recorded | done | Release DLL built from workbench `33f438a` in a detached worktree outside both targets (build 8.4 s); used for both targets. Env: Windows 11, SDK `11.0.100-rc.3.26522.148`. Detail in `docs/research/M0034-two-repo-autoformat-experiments.md`. |
| YADG-01 | Fresh YADG `main` baseline, one policy initialization and full mutation-only normalization, preserved raw generated output, new open Draft DO NOT MERGE PR; historical PR #22 untouched | done | Base `1d3342e`. `init` created `.editorconfig` (`ec5a03f`); one `normalize`: 36 selected, 33 changed, 79.088 s (`8ed4ec9`). Draft PR [carlrabbit/yadg#26](https://github.com/carlrabbit/yadg/pull/26). PR #22 untouched. |
| SELF-01 | Fresh workbench `main` baseline separate from planning/implementation, one initialization and full normalization using pinned outside DLL, preserved raw output, new open Draft DO NOT MERGE PR | done | Base `33f438a`. `init` no-op (`ready`, no changes). One `normalize`: 97 selected, 90 changed, 299.858 s (`6504bbe`). Draft PR [carlrabbit/dotnet-ai-code-hygiene#49](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/49). |
| BUILD-01 | One diagnostic root-solution Release build per target formatted result with errors accurately attributed or qualified, no manual target fixes or wider tests | done | yadg `Yadg.slnx`: FAILED, 1 error CS8600 `M0019FocusedTests.cs(345,23)`; untouched baseline build 0 errors; formatter-introduced (`var` → explicit declaration). Workbench `DotNetAiWorkbench.slnx`: succeeded, 0 errors, 11 warnings (1 CS8600 `Autoformat.Cli/Program.cs(140,21)`, formatter-introduced; 10 pre-existing `EnableGenerateDocumentationFile` configuration notices). No fixes applied. |
| REVIEW-01 | Two PRs contain complete reproducibility/build/diff evidence; leave both available for user inline/general comments; obtain actual project-owner review decision before closure and triage selected issues without unauthorized implementation | pending human review | Both PRs contain provenance, commands, timings, notices, build outcomes and limitations. Owner decision not yet received; no comments implemented. |
| DOC-01 | Concise workbench research report with the two PR links and actual results; milestone completion note, index and this ledger reconciled; no generated source patch in research | partial | Research report written (`docs/research/M0034-two-repo-autoformat-experiments.md`), index and milestone state reconciled to awaiting human review. Completion note deferred until owner decision. Also notes that M0030's attribution of the yadg CS8600 as pre-existing is not supported by the untouched-baseline build. |

### A2 — revised owner-authorized correction — 2026-11-29

The eight additional obligations are governed by A2 in the effective milestone. A2 replaces A1 ownership/validation wording, retaining all IDs and historical evidence. Historical `TOOL-01`, `YADG-01`, `SELF-01` and `BUILD-01` remain **done for the initial experiment only**. `REVIEW-01` remains pending until the owner evaluates **corrected** output; `DOC-01` remains partial until the real completion note.

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| CORR-01 | Nullable-sensitive source-only var eligibility; retain potentially reference-valued reassigned/ref-exposed locals, preserve safe primitive, stable and array conversions; fix both original CS8600 sites | pending | A2; implementation not yet performed. |
| CORR-02 | Three fixed settings; prospective safe managed upgrade, effective overrides; actual SDK capability comparison and bounded normalize-only fallback if needed; format remains SDK-only | pending | A2; implementation not yet performed. |
| CORR-03 | Physical statement/member boundaries, one blank line at specified member and declaration-group transitions, protected trivia | pending | A2; implementation not yet performed. |
| CORR-04 | Exact canonical nested call/lambda/conditional/boolean/anonymous layout; custom owns its final breaks and indentation; no post-SDK modernization | pending | A2; implementation not yet performed. |
| CORR-05 | One project-aware prospective/effective policy evaluation per init, atomic concurrent-change protection, truthful changedPaths and one timing | pending | A2; implementation not yet performed. |
| CORR-06 | Discriminating exact source tests and one reusable SDK fixture with old/new settings, format/normalize contrast and byte fixed point | pending | A2; implementation not yet performed. |
| CORR-07 | Regenerate both raw outputs with one pinned corrected CLI from original recorded baselines, append to existing Draft PR #49/#26, one diagnostic build each and truthful outcomes | pending | A2; implementation not yet performed. |
| CORR-08 | Reconcile operative specs, milestone, ledger, research and PR description, actual phases and SDK evidence; request subsequent owner review | pending | A2; implementation not yet performed. |

## Execution / review handoff

The initial two experiment PRs are published and the owner has authorized the **first bounded Autoformat correction as revised by A2** recorded in the milestone. The implementer now corrects only the eight A2 amendment obligations, appends corrected raw source outputs to the same Draft PRs, and returns **AWAITING HUMAN REVIEW** when both are updated. Any additional comments outside the accepted amendment still require explicit scope agreement.

## Completion accounting

Preserve the six original IDs and eight new `CORR-*` IDs and truthfully reconcile them. Do not mark `REVIEW-01` done or the milestone complete without the project-owner's decision on corrected results. No extra receipts, test case maps, repeat timing study, release suite or new review infrastructure.
