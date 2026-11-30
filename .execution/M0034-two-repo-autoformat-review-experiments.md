# Execution Obligation Ledger — M0034

> Planner-seeded completeness inventory. The ready milestone is authoritative; this is not a test matrix or evidence registry.

**Milestone:** `docs/milestones/M0034-two-repo-autoformat-review-experiments.md`
**Planning base:** workbench `main` `33f438a3c4507ea5ad86ac12bb587adacc682273`
**State:** A3 implemented on PR #51 for owner review (not self-approved). Authoritative single-pass readability sequencing in place; focused Autoformat verification 57/57. CORR-07 deferred pending owner review of A3; no A3 regeneration performed. REVIEW-01 pending; DOC-01 partial. M0034 is not closed.

Each obligation ID has exactly one **current status** below. Earlier statuses and evidence are kept in the history section; they do not compete with the current table.

## Material obligations (original)

| ID | Current status | Result / evidence (initial experiment) |
|---|---|---|
| TOOL-01 | done (initial experiment only) | Release DLL built from workbench `33f438a` in a detached worktree outside both targets (8.4 s); used for both targets. Env: Windows 11, SDK `11.0.100-rc.3.26522.148`. Detail in `docs/research/M0034-two-repo-autoformat-experiments.md`. |
| YADG-01 | done (initial experiment only) | Base `1d3342e`. `init` created `.editorconfig` (`ec5a03f`); one `normalize`: 36 selected, 33 changed, 79.088 s (`8ed4ec9`). Draft PR [carlrabbit/yadg#26](https://github.com/carlrabbit/yadg/pull/26). PR #22 untouched. |
| SELF-01 | done (initial experiment only) | Base `33f438a`. `init` no-op. One `normalize`: 97 selected, 90 changed, 299.858 s (`6504bbe`). Draft PR [carlrabbit/dotnet-ai-code-hygiene#49](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/49). |
| BUILD-01 | done (initial experiment only) | yadg `Yadg.slnx`: FAILED, 1 error CS8600 `M0019FocusedTests.cs(345,23)`; untouched baseline 0 errors. Workbench `DotNetAiWorkbench.slnx`: succeeded, 0 errors, 11 warnings (1 CS8600 `Autoformat.Cli/Program.cs(140,21)`; 10 pre-existing configuration notices). No fixes applied. |
| REVIEW-01 | pending human review | Two PRs contain provenance, commands, timings, notices, build outcomes and limitations. Owner decision not yet received. Not marked complete by any agent. |
| DOC-01 | partial | Research report exists and reconciles initial and corrected generations. Completion note deferred until the owner decides. |

## A2/A3 correction — current status (authoritative, one row per ID)

| ID | Current status | Current evidence / remaining gap |
|---|---|---|
| CORR-01 | done | Top-level `var` scope fixed (compilation unit for `GlobalStatement`); reassignment, writable-reference exposure and captured writes keep `var`; element/member writes, primitives and stable/array shapes convert; redeclared names keep `var`. Tests `VarRetainsReassignedRefExposedAndCapturedReferenceLocals`, `TopLevelReassignedLocalKeepsVarWhileStableTopLevelLocalConverts`. Both CS8600 sites confirmed in A2 final generations; preserve that behavior under A3. |
| CORR-02 | done | Three fixed settings; managed block classified by owned key/value set; previous revision upgraded in place; prospective validation before any write; missing mandatory effective settings rejected (including behind a nested `root = true`). Tests `ReorderedPreviousManagedBlockIsUpgradedKeepingItsExistingLines`, `ExactPreviousManagedBlockIsUpgradedInPlaceAndCurrentBlockIsANoOp`, `AmbiguousManagedBlockIsRejectedWithoutChangingTheFile`, `NestedOverrideConflictIsRejectedBeforeTheUpgradeIsPublished`, `NestedRootBoundaryMissingManagedKeysRejectsUpgradeWithoutChangingPolicyBytes`. SDK capability record: `docs/research/M0034-a2-sdk-capability-record.md`. |
| CORR-03 | done | Member and statement blank-line plan; declaration/action and flow transitions; protected comments, directives and retained constructs untouched. Tests `SameLineExpressionBodiedMembersBecomeSeparatedByExactlyOneBlankLine`, `StatementGroupBoundariesSeparateDeclarationsFromActionsWithoutBreakingGroups`, `CommentsInsideAnArgumentListKeepTheConstructUnchanged`. |
| CORR-04 | implemented (A3); owner review pending | Preliminary custom readability pass removed: `Modernize` runs before SDK style and whitespace, and `ApplyReadabilityLayout` runs exactly once after SDK whitespace. Tests `SdkStylePhaseReceivesModernizedSourceWithoutReadabilityLayout` (SDK input has no preliminary layout), `InitializerLengthDoesNotWrapAShortConstructorArgumentList`, `GenuinelyLongArgumentListStillUsesTheVerticalLayout`, `EngineCanonicalizesCompactFlowBoundariesInOnePass`. A2 final outputs with sticky premature wraps (PR #49 `2f82400`) remain historical evidence. |
| CORR-05 | done | One project-aware evaluation per `init` (`ProjectAwareEvaluationCount`); missing and conflicting settings both rejected before publish; truthful `changedPaths` (created, upgraded or ready). Test `EachSuccessfulInitializationPerformsOneProjectAwareEvaluation`. Corrected workbench `init` timing: see CORR-07 history. |
| CORR-06 | verified locally (A3 focused); owner review pending | Autoformat suite 57/57 passes, including the committed real-SDK fixture (format then normalize from a clean input, byte-identical second normalize), the SDK-input ordering test and the compact-flow test. Hygiene CLI batch test `NormalizeMutatesAcrossBatchedProjectsAndReportsActualChanges` passes. Three Hygiene CLI tests (`IsolatedRepositorySupportsJsonExplainAndIgnoreLifecycle`, `ModernizationReviewDecideRecordsOneOccurrenceAndItemAcceptanceIsRejected`, `NativeSuppressionsAreValidatedSeparatelyAndDoNotDisableOtherSdkFixes`) fail identically on accepted revision `da07279`; they predate A3 and are not addressed here. |
| CORR-07 | deferred (owner review of A3 required) | No A3 regeneration performed or authorized in this pass. A2 final generation on CLI `66eb444`, Workbench #49 `2f82400` and YADG #26 `a880cab` remains historical evidence; see record below and do not treat it as A3 output. |
| CORR-08 | reconciled locally; owner review pending | Operative phase responsibilities (`docs/specs/REWRITES.md`), research record, milestone and PR #51 description updated to the A3 sequencing. No new experiment output or owner acceptance is claimed. A2 reconciliation remains historical. |

## CORR-07 A2 regeneration record (historical)

Performed 2026-11-30 from fresh detached checkouts of the original baselines, one shared artifact:

- Artifact: `DotNetAiWorkbench.Autoformat.Cli.dll`, Release, from `66eb444` (product source `8bd7ad3`), SDK `11.0.100-rc.3.26522.148`, SHA-256 `42848d221436f065b7e506df604bfb03b0b16bd43aad9aaac3c8b3073ec8ce38`.
- Workbench `33f438a`: restore OK; `init` `upgraded` (`.editorconfig` only, 18 s); `normalize` exit 0, 97 selected, 92 changed, 384 s; build `DotNetAiWorkbench.slnx` succeeded, 0 errors, 10 pre-existing configuration warnings, 14 s. PR #49: `d4564d9` → `2f82400` (tree verified equal to the generation).
- YADG `1d3342e`: restore OK; `init` `initialized` (`.editorconfig` only, 5 s); `normalize` exit 0, 36 selected, 33 changed, 75 s; build `Yadg.slnx` succeeded, 0 errors, 0 warnings, 10 s. PR #26: `ceeb5d3` → `a880cab` (tree verified equal).
- Inspection (implementation-agent review, not owner approval): owner-flagged `Option` initializer and `AcceptedBeforeThisGate` shapes correct; both CS8600 sites resolved; overlong lines 762 (workbench) and 265 (YADG); one material defect (sticky over-wrap of constructor calls) returned for owner review, recorded in CORR-04 and in the research report.
- No hand repair, no repeated normalization, no benchmark. The two PRs were not merged.

## History (append-only, not current status)

### Round 1 — 2026-11-29

Round-1 corrections were implemented on `3f592bb` and `91a8d45`. Their evidence is retained as history:

- Autoformat suite at `91a8d45`: 51/51 passed.
- Workbench generation `d4564d9` (base `33f438a`): `init` upgraded (`ed55442`, 53 s); `normalize` 97 selected, 92 changed (1 300 s under concurrent load); source commit `0f16b59` (tree `f6803784…`); build succeeded, 0 errors, 10 pre-existing configuration warnings.
- YADG generation `ceeb5d3` (base `1d3342e`): `init` created the policy (`a852fbb`, 12 s); `normalize` 36 selected, 33 changed (133 s); source commit `1e677ec` (tree `f9ea594…`); build succeeded, 0 errors, 0 warnings.
- Pinned CLI for both: revision `91a8d45`, DLL SHA-256 `988227b5…affd4`.

### Round 2 — 2026-11-30

Round-2 corrections (top-level `var` scope; missing-setting rejection; argument-list head length; SDK-owned anonymous expansion; per-file final long-line notices; real-SDK fixture on a committed input) were implemented and focused-verified on `8bd7ad3`. The owner deferred repository regeneration until this round was accepted. Round 2 did not regenerate either repository; PR #49 and PR #26 received no commits in round 2.

### Round 2 final verification — 2026-11-30 (this round)

- SDK integration fixture corrected: valid argument types (`Configure(int, string, bool)`, `Describe(int, int, int)`); exact protected-layout assertions replace presence-only directive and retain checks; duplicate assertions removed.
- Ledger reconciled to a single authoritative current table (this file).
- Final regeneration and generated-output inspection: performed 2026-11-30; see the CORR-07 regeneration record.

The full text of the round-1 and round-2 obligation rows (with their detailed evidence) is preserved in git history at `8bd7ad3`, the last revision before this reconciliation.

## Completion accounting

Fourteen obligation IDs are tracked: six original (`TOOL-01`, `YADG-01`, `SELF-01`, `BUILD-01`, `REVIEW-01`, `DOC-01`) and eight correction IDs (`CORR-01` to `CORR-08`). Each has one current status above. `REVIEW-01` is not marked complete by any agent, and M0034 is not closed; both depend on the project owner's decision on the corrected outputs. No extra receipts, test case maps, repeat timing study, release suite or new review infrastructure is part of this ledger.
