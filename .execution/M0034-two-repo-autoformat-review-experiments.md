# Execution Obligation Ledger — M0034

> Planner-seeded completeness inventory. The ready milestone is authoritative; this is not a test matrix or evidence registry.

**Milestone:** `docs/milestones/M0034-two-repo-autoformat-review-experiments.md`
**Planning base:** workbench `main` `33f438a3c4507ea5ad86ac12bb587adacc682273`
**State:** A4 merged (PRs #61/#62). A4 regeneration performed on `d10f24a` with new draft experiment PRs (workbench #63, YADG #30), awaiting human review; REVIEW-01 pending, DOC-01 partial, M0034 not closed.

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
| CORR-06 | verified locally (A3 focused, `f68f12a`); owner review pending | Documented command `eng/autoformat/validate.ps1` (builds the Autoformat CLI and runs its focused project): 57/57 pass at `f68f12a`, including the extended committed real-SDK fixture `SdkFixtureFormatAndNormalizeShareACleanInputAndNormalizeReachesAFixedPoint`. Two A3 regression cases were added to that single fixture: an overlong explicit-type declaration shortened by SDK implicit object creation (intermediate length 126 columns, final `new(sourceDocument, outputPath, enabled)` inline) and a compact control-flow block whose physical line is 127 columns, with a short `return new(null, null, null);` after SDK expansion. Discrimination: the same fixture run against the A2 generation (`9aba26a`, temporary check-only worktree, removed) wraps both constructor calls vertically (`new(` and `return new(`), while A3 keeps them inline. The second normalize remains byte-identical. The Hygiene CLI batch test passes. Three Hygiene CLI tests (`IsolatedRepositorySupportsJsonExplainAndIgnoreLifecycle`, `ModernizationReviewDecideRecordsOneOccurrenceAndItemAcceptanceIsRejected`, `NativeSuppressionsAreValidatedSeparatelyAndDoNotDisableOtherSdkFixes`) fail identically on accepted revision `da07279`; they predate A3 and are not addressed here. |
| CORR-07 | regenerated for A4 (fresh baseline, new draft PRs); awaiting human review | Owner-authorized regeneration on workbench `d10f24a` and YADG `c3701b4` with one Release CLI (SHA-256 `93656637…d59527`). Workbench: PR #63 (`experiment/m0034-a4-regen-workbench-raw-output`, source `0500426`), 126 selected / 122 changed, normalize 648 s, build 0 errors / 12 warnings. YADG: PR #30 (`experiment/m0034-a4-regen-yadg-raw-output`, source `57b4252`), 43 selected / 39 changed, normalize 61 s, build 0 errors / 0 warnings. Route change: branches and PRs of #49, #58, #60 and YADG #26 were retired (tips recorded in the regeneration record) and new branches/PRs used instead of appending. The A2 record below remains historical. See the A4 regeneration record. |
| CORR-08 | reconciled locally; owner review pending | Operative phase responsibilities (`docs/specs/REWRITES.md`), research record (A3 focused verification section), milestone and PR #51 description reconciled to the A3 sequencing, the A2 history (three published generations, the final-generation over-wrap defect), and this focused round (`f68f12a`). No new experiment output, regeneration or owner acceptance is claimed. |

## CORR-07 A2 regeneration record (historical)

Performed 2026-11-30 from fresh detached checkouts of the original baselines, one shared artifact:

- Artifact: `DotNetAiWorkbench.Autoformat.Cli.dll`, Release, from `66eb444` (product source `8bd7ad3`), SDK `11.0.100-rc.3.26522.148`, SHA-256 `42848d221436f065b7e506df604bfb03b0b16bd43aad9aaac3c8b3073ec8ce38`.
- Workbench `33f438a`: restore OK; `init` `upgraded` (`.editorconfig` only, 18 s); `normalize` exit 0, 97 selected, 92 changed, 384 s; build `DotNetAiWorkbench.slnx` succeeded, 0 errors, 10 pre-existing configuration warnings, 14 s. PR #49: `d4564d9` → `2f82400` (tree verified equal to the generation).
- YADG `1d3342e`: restore OK; `init` `initialized` (`.editorconfig` only, 5 s); `normalize` exit 0, 36 selected, 33 changed, 75 s; build `Yadg.slnx` succeeded, 0 errors, 0 warnings, 10 s. PR #26: `ceeb5d3` → `a880cab` (tree verified equal).
- Inspection (implementation-agent review, not owner approval): owner-flagged `Option` initializer and `AcceptedBeforeThisGate` shapes correct; both CS8600 sites resolved; overlong lines 762 (workbench) and 265 (YADG); one material defect (sticky over-wrap of constructor calls) returned for owner review, recorded in CORR-04 and in the research report.
- No hand repair, no repeated normalization, no benchmark. The two PRs were not merged.

## CORR-07 A4 regeneration record (2026-12-02)

Authorized by the owner after A4 acceptance (PRs #61/#62). Workbench `main` `d10f24a`; YADG `main` `c3701b4`. Both repositories were freshly cloned at these baselines.

- Route change: the closed experimental branches were retired before regeneration. Their tips, recorded for traceability: workbench #49 `2f82400`, #58 `2b92d85`, #60 `f84ba7e`; YADG #26 `a880cab`. Their historical PR discussions were preserved. New branches and draft PRs were used instead of appending to the retired ones.
- Artifact: `DotNetAiWorkbench.Autoformat.Cli.dll`, Release, built from `d10f24a` outside both targets, SHA-256 `9365663748789a224da5dd96e4188c12559c4a7d2f7ea2d835fb7c74f6d59527`. Build 9.9 s, 0 errors.
- Workbench (`experiment/m0034-a4-regen-workbench-raw-output`, [PR #63](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/63)): `init` `upgraded` (`.editorconfig` only) at policy checkpoint `cddcd88`, 22 s; one `normalize` `complete`, 126 selected, 122 changed, 648 s; raw source commit `0500426`; one `dotnet build DotNetAiWorkbench.slnx -c Release`: succeeded, 0 errors, 12 warnings (two CS8631 nullability warnings in test assertions, plus documentation-generation notices), 37 s.
- YADG (`experiment/m0034-a4-regen-yadg-raw-output`, [PR #30](https://github.com/carlrabbit/yadg/pull/30)): `init` `initialized` (`.editorconfig` only) at policy checkpoint `e761f21`, 24 s; one `normalize` `complete`, 43 selected, 39 changed, 61 s; raw source commit `57b4252`; one `dotnet build Yadg.slnx -c Release`: succeeded, 0 errors, 0 warnings, 15 s. The first build attempt failed before compilation because the `third-party/DiagramForge` submodule was uninitialized (checkout-setup gap, not a formatter diagnostic); the submodule was initialized at its pinned revision `cbb84ee`, and the single build was then run. The formatter did not cover submodule content.
- No hand repair, no Autoformat change, no target test suite, no release qualification. Timings are single observations, not benchmarks. Owner review pending (REVIEW-01); M0034 not closed.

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

Eighteen obligation IDs are tracked: four A4 IDs below, six original (`TOOL-01`, `YADG-01`, `SELF-01`, `BUILD-01`, `REVIEW-01`, `DOC-01`) and eight correction IDs (`CORR-01` to `CORR-08`). Each has one current status in its respective table. `REVIEW-01` is not marked complete by any agent, and M0034 is not closed; both depend on the project owner's decision on the corrected outputs. No extra receipts, test case maps, repeat timing study, release suite or new review infrastructure is part of this ledger.


## A3 focused verification history (2026-11-30, `f68f12a`)

- Revision chain: accepted A2 `9aba26a` (last pre-A3 implementation) → A3 planning `da07279` → A3 implementation `99f3b04` (reviewed) → A3 focused correction `f68f12a`.
- Change: `CorrectionContractTests.SdkFixtureFormatAndNormalizeShareACleanInputAndNormalizeReachesAFixedPoint` extended with two regression inputs and their exact assertions. No separate fixture, no extra SDK process per case, no new infrastructure, and no production change.
- Focused verification: `eng/autoformat/validate.ps1` 57/57 at `f68f12a`; the fixture alone was run under A3 and, for discrimination, against `9aba26a`.
- Discrimination evidence (A2 generation output for the modified fixture): intermediate case, `ReportDefinitionCollectionBuilder report = new(` wrapped; compact case, `return new(` wrapped. Under A3 both are inline.
- Not run, by instruction: experimental repository regeneration, diagnostic builds of either experiment, branch changes to either experiment, broad aggregate validation, release qualification, packaging and benchmarks.
- Still deferred or pending: CORR-07 (owner authorization), REVIEW-01 (owner decision), DOC-01 (completion note deferred until the owner decides).

## A4 — current obligations (2026-12-02)

| ID | Current status | Material outcome / evidence |
|---|---|---|
| A4-01 | done | `BoundaryPass` evaluates final physical statement spans after the single layout walk. Independent structured flow, declaration transitions, local functions and newly multiline siblings receive one blank line; ordinary compact groups remain compact. Using declarations remain declarations, top-level globals are covered, and embedded clauses remain attached. Covered by `FinalLayoutSeparatesIndependentAndNewlyMultilineStatementsAndMembers`, `TopLevelStatementBoundariesTreatUsingDeclarationsAsDeclarations` and existing protected trivia checks. |
| A4-02 | done | Properties/indexers and multiline members receive boundaries; compact field groups remain grouped. Attached attributes/docs stay attached and boundaries follow their physical line indentation. The pass runs in the same `CSharpLayoutEngine.Apply` operation without a second layout planner. Covered by the final-layout test and `SameLineExpressionBodiedMembersBecomeSeparatedByExactlyOneBlankLine`. |
| A4-03 | done | Logical binary expressions and patterns use leading operators, mixed logical leaf thresholds, nested parenthesis indentation, expression-body and catch-filter wrapping, and trailing-break normalization. Token text/order is compared in order. When a logical argument wraps, its enclosing argument list is planned vertically on the first pass to preserve the complete real-SDK normalize fixed point. Covered by `LongLogicalChainUsesLeadingOperatorsAtOneContinuationLevel`, `LogicalChainsUseLeadingOperatorsAndRespectMixedPrecedenceAndThresholds`, `LogicalPatternsAndCatchFiltersWrapAtLeadingOperators`, and the SDK fixture; checks include precedence, fixed points, ordered token equality and line-ending neutrality. |
| A4-04 | focused verified | `eng/autoformat/validate.ps1 -Class CorrectionContractTests`: 25/25 passed on Windows 11 with SDK `11.0.100-rc.3.26522.148` (53.8 s test execution; 55.1 s wrapper duration, including the existing real-SDK fixture). `eng/autoformat/validate.ps1 -Class CanonicalizerTests`: 30/30 passed (64.3 s test execution; 65.5 s wrapper duration). The existing SDK fixture now includes mixed logical assignments and invocation statements, exact boundary/output checks and byte-identical repeated complete normalization. Three CanonicalizerTests fixture inputs were expanded from compressed single-line classes to multiline source so their existing initializer assertions continue to test compact initializer behavior independently of A4's physical-column and member-boundary rules; assertions were preserved. `docs/specs/READABILITY.md`, `docs/specs/REWRITES.md`, this ledger and `docs/MILESTONES.md` reconciled. PR #60 remains reviewed post-A3 evidence only. No target regeneration, target diagnostic build, broad aggregate validation or release qualification. |

A4 is a deliberate new product preference, not a claim that the previous implementation violated its then-current contract. Implementation branch starts from accepted planning revision `850fdf00084b3a10aa32fcef8e597136b5efc942`; A3 evidence remains historical. PR #60 at f84ba7e, base c3ece69, 121/126 files changed, 466.3 s normalize, diagnostic build 0 errors/12 warnings (reported). Owner reviewed favorably and requested further blank lines and leading operators. A4 focused verification passed as recorded above. No final owner acceptance or new YADG generation claimed. All 18 IDs retained; CORR-07 remains deferred pending separate regeneration authorization, REVIEW-01 remains pending owner review, and DOC-01 remains partial pending the completion note after the owner's decision.
