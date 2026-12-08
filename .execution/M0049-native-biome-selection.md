# Execution Obligation Ledger — M0049-native-biome-selection

**Milestone:** docs/milestones/M0049-native-biome-selection.md
**Updated:** 2026-12-08 (planner A4; C1 evidence retained, not independently accepted)

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Native Biome configuration is project-owned: existing root JSON or JSONC is never overwritten or rejected for configuration shape or selection policy; explicit init seeds defaults only when absent. | verified (C1) | C1 F05/F06: `BiomePolicy.InitializeWithOutcome` publishes the template with a temp file (`CreateNew`), `File.Move` without overwrite and a before-publish seam, then removes the temp in `finally`. Concurrent JSON and concurrent JSONC creation are refused with the bytes preserved; a directory at a root name is refused; a single existing root stays byte-identical. Implicit runs with both roots are refused before any formatter runs (zero phase and call counters, unchanged bytes). Evidence: `BiomePublicationContractTests` 5/5, `BiomeContractTests` pass, Autoformat aggregate 220/220. |
| AC-02 | Delegate Biome eligibility, ignore handling and size limits to the native executable; remove custom selection matching and exact processed-count proofs while retaining actionable genuine failures. | verified (C1) | C1 F01: real native interop against Biome 2.6.10 exercised. `BiomeNativeInteropTests` 4/4 pass with 0 skipped using `AUTOFORMAT_BIOME_FIXTURE`. Probes showed: ignored-only success exits 0; genuine parse errors remain errors; oversize eligible exits 0 with a warning; excluded oversize exits 0 with a flag. Success is native exit code 0; `BiomeExclusions`, `BiomeGlob` and the size preflight are removed. Nonzero exit still fails with its output and no rollback (`BiomeIntegrationTests`). |
| AC-03 | Preserve the authorized candidate scope, cross-language source guards, clean checkpoint, failure semantics and real C#-only Hygiene delegation. | verified (C1) | C1 F01/F02/F06/F07: mixed-selection ordering test (C# then Razor then Biome, single count per source) passes. The mixed Razor integration test no longer passes `gen/bundle.js`; native ignore is covered by the native interop test. F07: `AutomaticDiscoveryNeverInventoriesALinkedSourceOutsideTheRepository` passes in isolation and in 3 repeats; the earlier aggregate `IOException` was not reproducible and the cleanup defect was not demonstrated, so no cleanup change was made. |
| AC-04 | Simplify standalone Autoformat reporting to outcome, actual changed paths and meaningful notices; remove unused SDK report generation without changing C# transformation or unrelated Hygiene workflow semantics. | verified (C1) | C1 F04: `RewriteResult` carries `ChangedPaths`, `Notices`, `Phases` and a C#-only `CSharpOutcome(TargetCount, ChangedCount, UnchangedCount, RuleIds)`. Hygiene formatting maps from `CSharpOutcome`. Metrics are `eligibleFiles` (C# plus Razor known eligible), `selectedFiles` and `candidateFiles` (only when Biome candidates exist), with the corrected meaning. `RazorCliContractTests` updated and passes. |
| AC-05 | Demonstrate the revised contract with bounded real Biome interoperability, representative mixed-language and C# delegation verification. | verified (C1) | C1 F01/F07: owned disposable fixture (scratchpad `biome-fixture`, git commit `53da819`, Biome 2.6.10, embedded template `biome.json`, `.gitignore` for `node_modules/`). Final Autoformat aggregate 220 total, 220 passed, 0 failed, 0 skipped with `AUTOFORMAT_BIOME_FIXTURE` set. The fixture is not committed to the repository. |
| AC-06 | C# init seeds ordinary defaults only when absent; format and normalize accept existing, nested, inherited or absent native configuration without structural conformity checks or init project acquisition; normalize rejects recognized effective incompatible custom-rule preferences before mutation. | verified (C1) | C1 F02: `CSharpCompatibilityContractTests` (5 table-driven tests over all 18 inventory entries, absence, `unset`, severity suffix, case-insensitive values, `indent_size=tab` through `tab_width`, deterministic ordering). Real MSBuildWorkspace route: `CSharpWorkspacePreferenceTests` 4/4 (root conflict refused with zero phases and unchanged bytes; nested conflict refused with the compatible root-scope sibling still formatting; compatible seeded and absent configuration accepted; format never runs the preflight and succeeds with the conflicting value). |
| AC-07 | Hygiene no longer enforces structural Autoformat conformity in profile analysis; bootstrap/update preserve project configuration and independent analysis/recovery, and delegated normalize applies the same targeted compatibility preflight. | verified (C1) | C1 F03 resolved. Root cause: the shipped Roslyn CodeStyle analyzers (`Microsoft.CodeAnalysis.CodeStyle.dll` and `.Fixes.dll`, copied to `RoslynAnalyzers/`) bind `Microsoft.Bcl.AsyncInterfaces, Version=9.0.0.0`. The CodeStyle package declares no dependencies, and the Roslyn workspace packages declare that dependency only under their `.NETStandard2.0` group, so a `net11.0` restore never brings it in and nothing copies it beside the analyzers. The analyzers load on the modernization path that `check` runs, which is why the two tests fail. Fix: explicit `Microsoft.Bcl.AsyncInterfaces` 9.0.0 `PackageReference` in `DotNetAiCodeHygiene.Core` (the version the analyzers bind). Evidence: `NativeSuppressionsAreValidatedSeparatelyAndDoNotDisableOtherSdkFixes` passes; `CliWorkflowUnitTests` 18/18; Hygiene Cli 44/44; Core 103/103. Security is not the cause: `dotnet list package --vulnerable --include-transitive` reports no vulnerable packages. Correction: the clean-HEAD single-test rerun also fails with the same error, so the earlier note that HEAD passes 18/18 is not confirmed for this test in isolation; the failure is not introduced by C1. `LifecycleTests.HygieneBootstrapPreservesAnExistingEditorConfigByteForByte` passes; `ProfileAnalysis` no longer emits marker, `root = true` or mechanical findings. |
| AC-08 | Implement and prove the finite source-derived C# compatibility inventory using native effective Roslyn document options, with actionable pre-mutation conflicts only in normalize and no extra project acquisition. | verified (C1) | C1 F02: the 18-entry inventory is proven in process (`CSharpCompatibilityContractTests`, 5/5). Native effective resolution through a real MSBuildWorkspace provider is proven by `CSharpWorkspacePreferenceTests` (root and nested conflicts, compatible sibling, absent, format delegation) and by `CliNormalizationInteropTests.NormalizeRefusesAnIncompatibleNestedPreferenceBeforeAnyWriteThroughTheProductionDelegation` (production Hygiene normalize refused, HEAD and index unchanged, bytes unchanged; `CliNormalizationInteropTests` 2/2). `.globalconfig` conflicts are not separately covered by a workspace fixture. |
| AC-09 | Suspend Hygiene from the active solution, routine validation, release preparation and publication; retain its source and explicit development validation entrypoint. | pending | A3 owner-approved scope extension. |
| AC-10 | Remove the launcher and runtime channel resolution entirely; install the two active products directly in fixed default and dev directories with independent replacement and direct invocation. | pending | A4 supersedes A3 launcher-upgrade design; direct installation only. |
| AC-11 | Verify the two-product engineering boundary and direct two-directory installation with focused executable checks and disposable smoke; no Hygiene validation, publication or actual workstation deployment. | pending | A4 direct smoke replaces historical protocol matrix. |
| DOC-01 | Planner reconciles product guidance, spec, README, embedded skill, help and milestone index with the accepted implementation; no implementer-authored documentation prose. | pending | Planner reconciliation after accepted correction. Help strings for `init --biome` and the command descriptions changed in `Program.cs` and are reported for planner reconciliation. |

## Validation evidence

Commands were run through the repository wrappers (`eng/autoformat/validate.ps1`, `eng/hygiene/validate.ps1`). Test counts are as reported by the runner. The native fixture was set with `AUTOFORMAT_BIOME_FIXTURE` in the process environment.

| Run | Scope | Result |
|---|---|---|
| Biome probes | Owned disposable fixture, Biome 2.6.10 | Ignored-only success, genuine error exit, oversize eligible and excluded behaviour as recorded in AC-02. |
| Autoformat, native interop | `BiomeNativeInteropTests` with fixture | 4/4 passed, 0 skipped. |
| Autoformat, workspace preference | `CSharpWorkspacePreferenceTests` | 4/4 passed. |
| Autoformat, final aggregate | `eng/autoformat/validate.ps1` with `AUTOFORMAT_BIOME_FIXTURE` set | 220 total, 220 passed, 0 failed, 0 skipped. |
| Hygiene, CLI single test | `-Project Cli -Class CliWorkflowUnitTests -Method NativeSuppressionsAreValidatedSeparatelyAndDoNotDisableOtherSdkFixes`, before fix | Failed with `Microsoft.Bcl.AsyncInterfaces, Version=9.0.0.0`. Same failure on clean HEAD worktree (`e860228`). |
| Hygiene CLI single test | same, after the Core `PackageReference` | Passed, 1/1. |
| Hygiene CLI workflow class | `-Project Cli -Class CliWorkflowUnitTests`, after fix | 18/18 passed. |
| Hygiene CLI normalization | `-Project Cli -Class CliNormalizationInteropTests`, after fix | 2/2 passed. |
| Hygiene, Unit (final) | `eng/hygiene/validate.ps1 -Category Unit` | Core 103/103 passed. Cli 44/44 passed. |
| NuGet audit | `dotnet list <project> package --vulnerable --include-transitive` for Core and Cli.Tests | No vulnerable packages reported. |

Line-ending note: Git reports LF in the index and CRLF in the working copy under `core.autocrlf`. `git diff --ignore-cr-at-eol` shows the content changes only.

## Contract and metric changes (for planner reconciliation)

- Standalone JSON report is now `{ "status": "complete", "mode", "changedPaths", "notices" }`. Removed fields: `targetCount`, `changedCount`, `unchangedCount`, `selectedPaths`, `phases`, `selectedRules`.
- `init` JSON is `{ status, changedPaths }`, where `status` is `initialized` or `ready`. `changedPaths` is `[".editorconfig"]` only when it was created. `init --biome` status is `initialized` or `ready`, and `changedPaths` is `["biome.json"]` only when created.
- Biome metric rename: `candidateFiles` counts the Biome candidates submitted to native. `eligibleFiles` is the union of submitted candidates. `selectedFiles` is the known eligible total.
- Removed API: `BiomePolicy.Render`, `BiomePolicy.MaxSourceBytes`, `BiomePolicy.SelectedRuleIds`, `BiomeExclusions`, `AutoformatCoordinator.BiomeRules`, `AutoformatPolicy` managed-block members.
- Hygiene `ProfileAnalysis` no longer emits the editorconfig marker, `root = true`, or mechanical setting findings.
- Package change: `DotNetAiCodeHygiene.Core` now declares `Microsoft.Bcl.AsyncInterfaces` 9.0.0 so the copied Roslyn CodeStyle analyzers have their bound dependency beside them. This affects the packaged tool's dependency set (planner to note).

## Open items before merge

1. DOC-01: planner reconciliation.
2. `.globalconfig` compatibility conflicts are not covered by a workspace fixture (AC-08 narrow gap; the inventory predicate and root/nested paths are covered).

## Planner review C1

Reviewed exact head `1c05046b828a587541b04acc8ee48d0cf7cc6393`. Corrections required: [C1](../docs/milestones/M0049-native-biome-selection-C1.md). All existing obligations retained. Earlier validation results remain historical, including skipped native test, two failed Hygiene CLI tests, and Autoformat aggregate failure. The reported AutoformatLifecycleTests rerun does not cover the failed CorrectionContractTests method. Focused corrections before one final acceptance run per C1. No planner claim of independently executing Windows tests.

## A3 owner scope extension

Hygiene suspended from active product lifecycle; no further Hygiene build/test/qualification/publication in M0049. Preserve reported C1 outcomes as historical evidence. New obligations AC-09–11, [A3](../docs/milestones/M0049-native-biome-selection-A3.md), focused .globalconfig gap and active engineering/distribution validation remain. Planner DOC-01 pending. No actual operator deployment authorized.

## A4 owner scope clarification

Owner accepts eliminating launcher entirely. AC-10/11 replaced in place; AC-09 unchanged. A3 protocol-4/upgrade design not to be implemented. See [A4](../docs/milestones/M0049-native-biome-selection-A4.md). No workstation or publication action authorized. C1 evidence and .globalconfig gap retained.
