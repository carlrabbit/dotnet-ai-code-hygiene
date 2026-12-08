# Execution Obligation Ledger — M0049-native-biome-selection

**Milestone:** docs/milestones/M0049-native-biome-selection.md
**Updated:** 2026-12-08 (planner review C1; prior A2 evidence preserved below)

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Native Biome configuration is project-owned: existing root JSON or JSONC is never overwritten or rejected for configuration shape or selection policy; explicit init seeds defaults only when absent. | reopened | C1 F05/F06: non-replacing seed and implicit both-root refusal. Prior A2: implemented; verified by focused tests; Presence-only `BiomePolicy.Classify` (Absent, Adopted, Conflict for both roots). `InitializeWithOutcome` leaves an existing single root byte-identical and creates the template only when absent; both roots are refused. `BiomeContractTests` 6/6 pass; `AutoformatPolicyTests` pass. |
| AC-02 | Delegate Biome eligibility, ignore handling and size limits to the native executable; remove custom selection matching and exact processed-count proofs while retaining actionable genuine failures. | reopened | C1 F01: actual native semantics not exercised. Prior A2: implemented; native execution not exercised; Batches pass `--no-errors-on-unmatched` and never `--config-path`. Success is native exit code 0; the exact-count proof, `BiomeExclusions`/`BiomeGlob` and the size preflight are removed. Nonzero exit still fails with its output (`BiomeIntegrationTests.NativeNonzeroExitFailsWithItsOutputAndNoRollback` passes). Real native interop test `NativeParseFailureFailsTheRunTruthfullyAndLeavesTheSourceUnchanged` is skipped: `AUTOFORMAT_BIOME_FIXTURE` is not set. |
| AC-03 | Preserve the authorized candidate scope, cross-language source guards, clean checkpoint, failure semantics and real C#-only Hygiene delegation. | reopened | C1 F01/F02/F06: preserve mixed boundary and preflight evidence. Prior A2: verified with fake native runner; Mixed-selection ordering test (C# then Razor then Biome, single count per source) passes with `TargetCount` 3 and `selectedFiles` 3. Fake native runner is used; no real Biome run. |
| AC-04 | Simplify standalone Autoformat reporting to outcome, actual changed paths and meaningful notices; remove unused SDK report generation without changing C# transformation or unrelated Hygiene workflow semantics. | reopened | C1 F04: mixed internal selection metadata and metric names remain misleading. Prior A2: implemented; `RunPhase` no longer passes `--report`; report directories are not created or deleted. JSON is `{ status, mode, changedPaths, notices }`. `RazorCliContractTests` updated to the new contract and passes. |
| AC-05 | Demonstrate the revised contract with bounded real Biome interoperability, representative mixed-language and C# delegation verification. | pending | C1 F01/F07: fixture creation authorized; native validation and exact failed-test rerun outstanding. Prior A2: blocked: no Biome fixture; `AUTOFORMAT_BIOME_FIXTURE` must point to a committed, Biome 2.6.10-adopted fixture repository (`bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10`, then `dotnet autoformat init --biome`). Not provisioned in this run, so no real native evidence exists for AC-05. |
| AC-06 | C# init seeds ordinary defaults only when absent; format and normalize accept existing, nested, inherited or absent native configuration without structural conformity checks or init project acquisition; normalize rejects recognized effective incompatible custom-rule preferences before mutation. | reopened | C1 F02: real workspace and cross-mode evidence missing. Prior A2: partially verified; `AutoformatPolicy.Initialize` seeds only when absent and reports `Created`/`Ready`. Normalize preflight `RequireCompatiblePreferences` reads native effective options through `AnalyzerOptions.AnalyzerConfigOptionsProvider`. Not yet covered by a real MSBuildWorkspace fixture test (gap). Disabling the preflight did not change the CLI failure in the Hygiene regression below, so the preflight is not its cause. |
| AC-07 | Hygiene no longer enforces structural Autoformat conformity in profile analysis; bootstrap/update preserve project configuration and independent analysis/recovery, and delegated normalize applies the same targeted compatibility preflight. | reopened | C1 F03/F02: two Hygiene CLI regressions and delegated compatibility/profile checks outstanding. Prior A2: regression open; Conformity findings removed from `ProfileManager.AnalyzeCore` and `ProfileAnalysis`. Positive contrast added: `LifecycleTests.HygieneBootstrapPreservesAnExistingEditorConfigByteForByte` passes. Obsolete `M0005EvidenceTests` EC05/EC07/M0024 conformity tests removed. **Open regression:** `CliWorkflowUnitTests.ModernizationReviewDecideRecordsOneOccurrenceAndItemAcceptanceIsRejected` and `CliWorkflowUnitTests.NativeSuppressionsAreValidatedSeparatelyAndDoNotDisableOtherSdkFixes` fail on this tree with `Could not load file or assembly 'Microsoft.Bcl.AsyncInterfaces, Version=9.0.0.0'` during `check`. Both pass on clean HEAD (`CliWorkflowUnitTests` 18/18 at HEAD). The assembly reference is not in any DLL in the test output. Ruled out: the C# compatibility preflight (disabled, still fails) and the seeded `.editorconfig` values (seed emptied, still fails). Root cause not identified. |
| AC-08 | Implement and prove the finite source-derived C# compatibility inventory using native effective Roslyn document options, with actionable pre-mutation conflicts only in normalize and no extra project acquisition. | reopened | C1 F02: prove native effective resolution and entire finite predicate inventory. Prior A2: partially verified; `CSharpCompatibility` holds an 18-entry inventory. `Find` ignores the severity suffix and treats `unset` as absent; `Message` groups conflicts deterministically. Predicate covered by `BiomeContractTests.CSharpPreferenceInventoryAcceptsTheSeededValuesAndRejectsContradictions` (passes). Gap: no real MSBuildWorkspace fixture for nested, sibling or `.globalconfig` conflicts. |
| DOC-01 | Planner reconciles product guidance, spec, README, embedded skill, help and milestone index with the accepted implementation; no implementer-authored documentation prose. | pending | Planner reconciliation after accepted correction. Prior A2: pending (planner); Not performed by the implementer. Help strings for `init --biome` and the command descriptions changed in `Program.cs` and are reported for planner reconciliation. |

## Validation evidence

Commands were run through the repository wrappers (`eng/autoformat/validate.ps1`, `eng/hygiene/validate.ps1`).

| Run | Scope | Result |
|---|---|---|
| Autoformat, full | `eng/autoformat/validate.ps1` | 204 total: 202 passed, 1 skipped (native Biome fixture not configured), 1 failed. The failure was `AutomaticDiscoveryNeverInventoriesALinkedSourceOutsideTheRepository`, an `IOException` removing a temp directory held by another process. `AutoformatLifecycleTests` rerun alone: 22/22 passed. Duration 1m 50s. A full rerun after that fix has not been performed. |
| Autoformat, focused | `-Class BiomeContractTests` | 6/6 passed, 1s. |
| Hygiene, Unit | `eng/hygiene/validate.ps1 -Category Unit` | Core 103/103 passed. Cli 42/44 passed, 2 failed (the AC-07 regression above). |
| Hygiene CLI workflow, HEAD | clean worktree, `-Project Cli -Class CliWorkflowUnitTests` | 18/18 passed. |
| Hygiene CLI workflow, working tree | `-Project Cli -Class CliWorkflowUnitTests` | 16/18 passed, 2 failed (the regression above). |

Build: the Autoformat and Hygiene test projects compile with 0 errors on this tree.

## Contract and metric changes (for planner reconciliation)

- Standalone JSON report is now `{ "status": "complete", "mode", "changedPaths", "notices" }`. Removed fields: `targetCount`, `changedCount`, `unchangedCount`, `selectedPaths`, `phases`, `selectedRules`.
- `init` JSON is `{ status, changedPaths }`, where `status` is `initialized` or `ready`. `changedPaths` is `[".editorconfig"]` only when it was created. `init --biome` status is `initialized` or `ready`, and `changedPaths` is `["biome.json"]` only when created.
- Biome metric rename: `candidateFiles` counts the Biome candidates submitted to native. `eligibleFiles` is the union of submitted candidates.
- Removed API: `BiomePolicy.Render`, `BiomePolicy.MaxSourceBytes`, `BiomePolicy.SelectedRuleIds`, `BiomeExclusions`, `AutoformatCoordinator.BiomeRules`, `AutoformatPolicy` managed-block members.
- Hygiene `ProfileAnalysis` no longer emits the editorconfig marker, `root = true`, or mechanical setting findings.

## Open items before merge

1. Resolve the AC-07 regression: `Microsoft.Bcl.AsyncInterfaces` load failure in two Hygiene CLI workflow tests.
2. Provision `AUTOFORMAT_BIOME_FIXTURE` and run the native interop tests for AC-02 and AC-05.
3. Add a real MSBuildWorkspace fixture test for the C# compatibility preflight (AC-06, AC-08).
4. Planner: DOC-01.

## Planner review C1

Reviewed exact head `1c05046b828a587541b04acc8ee48d0cf7cc6393`. Corrections required: [C1](../docs/milestones/M0049-native-biome-selection-C1.md). All existing obligations retained. Earlier validation results remain historical, including skipped native test, two failed Hygiene CLI tests, and Autoformat aggregate failure. The reported AutoformatLifecycleTests rerun does not cover the failed CorrectionContractTests method. Focused corrections before one final acceptance run per C1. No planner claim of independently executing Windows tests.
