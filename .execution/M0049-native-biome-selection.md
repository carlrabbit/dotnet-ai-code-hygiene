# Execution Obligation Ledger — M0049-native-biome-selection

**Milestone:** docs/milestones/M0049-native-biome-selection.md
**Updated:** 2026-12-08 (final planner acceptance of implementation head `ae64e26038041e427d9b9325906ba1edd6d8ea4b`; milestone closed; see Final closure)

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Native Biome configuration is project-owned: existing root JSON or JSONC is never overwritten or rejected for configuration shape or selection policy; explicit init seeds defaults only when absent. | done | C1 F05/F06: `BiomePolicy.InitializeWithOutcome` publishes the template with a temp file (`CreateNew`), `File.Move` without overwrite and a before-publish seam, then removes the temp in `finally`. Concurrent JSON and concurrent JSONC creation are refused with the bytes preserved; a directory at a root name is refused; a single existing root stays byte-identical. Implicit runs with both roots are refused before any formatter runs (zero phase and call counters, unchanged bytes). Evidence: `BiomePublicationContractTests` 5/5, `BiomeContractTests` pass, Autoformat aggregate 220/220. |
| AC-02 | Delegate Biome eligibility, ignore handling and size limits to the native executable; remove custom selection matching and exact processed-count proofs while retaining actionable genuine failures. | done | C1 F01: real native interop against Biome 2.6.10 exercised. `BiomeNativeInteropTests` 4/4 pass with 0 skipped using `AUTOFORMAT_BIOME_FIXTURE`. Probes showed: ignored-only success exits 0; genuine parse errors remain errors; oversize eligible exits 0 with a warning; excluded oversize exits 0 with a flag. Success is native exit code 0; `BiomeExclusions`, `BiomeGlob` and the size preflight are removed. Nonzero exit still fails with its output and no rollback (`BiomeIntegrationTests`). C2 F01: the ignored-only candidate reaches native Biome through a native-config negation (`!**/src/ignored.ts`, a tracked source that Workbench does not exclude; the earlier `dist`/`vendor` test was replaced because Workbench excludes those itself). `NativeExclusionOwnsIgnoredRequestsAndLeavesAdjacentAndConfigBytesUnchanged` passes: ignored-only executes `biome-format`, exits 0 under `--no-errors-on-unmatched` and changes no bytes; the mixed request formats only the eligible file; adjacent and `biome.json` bytes are unchanged. |
| AC-03 | Preserve the authorized candidate scope, cross-language source guards, clean checkpoint, failure semantics and real C#-only Hygiene delegation. | done | C1 F01/F02/F06/F07: mixed-selection ordering test (C# then Razor then Biome, single count per source) passes. The mixed Razor integration test no longer passes `gen/bundle.js`; native ignore is covered by the native interop test. F07: `AutomaticDiscoveryNeverInventoriesALinkedSourceOutsideTheRepository` passes in isolation and in 3 repeats; the earlier aggregate `IOException` was not reproducible and the cleanup defect was not demonstrated, so no cleanup change was made. |
| AC-04 | Simplify standalone Autoformat reporting to outcome, actual changed paths and meaningful notices; remove unused SDK report generation without changing C# transformation or unrelated Hygiene workflow semantics. | done | C1 F04: `RewriteResult` carries `ChangedPaths`, `Notices`, `Phases` and a C#-only `CSharpOutcome(TargetCount, ChangedCount, UnchangedCount, RuleIds)`. Hygiene formatting maps from `CSharpOutcome`. Metrics are `eligibleFiles` (C# plus Razor known eligible), `selectedFiles` and `candidateFiles` (only when Biome candidates exist), with the corrected meaning. `RazorCliContractTests` updated and passes. |
| AC-05 | Demonstrate the revised contract with bounded real Biome interoperability, representative mixed-language and C# delegation verification. | done | C1 F01/F07: owned disposable fixture (scratchpad `biome-fixture`, git commit `53da819`, Biome 2.6.10, embedded template `biome.json`, `.gitignore` for `node_modules/`). Final Autoformat aggregate 220 total, 220 passed, 0 failed, 0 skipped with `AUTOFORMAT_BIOME_FIXTURE` set. The fixture is not committed to the repository. C2 F02: `RootJsoncNestedConfigFrontMatterOverrideAndVcsIgnoreAreNativeOwnedAndByteExact` passes in the 5/5 native class: one root `biome.jsonc` with VCS ignore and an issue-template formatter override, a nested `extends: //` configuration with a 2-space indent, protected YAML front matter kept byte-exact beside an unprotected Markdown control, a VCS-ignored tracked source kept byte-exact, and configuration bytes unchanged. |
| AC-06 | C# init seeds ordinary defaults only when absent; format and normalize accept existing, nested, inherited or absent native configuration without structural conformity checks or init project acquisition; normalize rejects recognized effective incompatible custom-rule preferences before mutation. | done | C1 F02: `CSharpCompatibilityContractTests` (5 table-driven tests over all 18 inventory entries, absence, `unset`, severity suffix, case-insensitive values, `indent_size=tab` through `tab_width`, deterministic ordering). Real MSBuildWorkspace route: `CSharpWorkspacePreferenceTests` 4/4 (root conflict refused with zero phases and unchanged bytes; nested conflict refused with the compatible root-scope sibling still formatting; compatible seeded and absent configuration accepted; format never runs the preflight and succeeds with the conflicting value). C2 F03: `CSharpRealSdkPreferenceTests.RealSdkFormatRespectsDistinctRootAndNestedIndentAndNormalizeRefusesOnlyTheSelectedNestedConflict` passes 1/1 through the real SDK with no fake phase runner: format gives root members 8 spaces at depth two (4-space root) and nested members 4 spaces (2-space nested); a selected nested normalize is refused with `indent_size` and no bytes change; the root normalize, not blocked by the unselected nested conflict, runs and succeeds; configuration bytes are unchanged. The inventory and `.globalconfig` predicates are not repeated. |
| AC-07 | Hygiene no longer enforces structural Autoformat conformity in profile analysis; bootstrap/update preserve project configuration and independent analysis/recovery, and delegated normalize applies the same targeted compatibility preflight. | done | C1 F03 resolved. Root cause: the shipped Roslyn CodeStyle analyzers (`Microsoft.CodeAnalysis.CodeStyle.dll` and `.Fixes.dll`, copied to `RoslynAnalyzers/`) bind `Microsoft.Bcl.AsyncInterfaces, Version=9.0.0.0`. The CodeStyle package declares no dependencies, and the Roslyn workspace packages declare that dependency only under their `.NETStandard2.0` group, so a `net11.0` restore never brings it in and nothing copies it beside the analyzers. The analyzers load on the modernization path that `check` runs, which is why the two tests fail. Fix: explicit `Microsoft.Bcl.AsyncInterfaces` 9.0.0 `PackageReference` in `DotNetAiCodeHygiene.Core` (the version the analyzers bind). Evidence: `NativeSuppressionsAreValidatedSeparatelyAndDoNotDisableOtherSdkFixes` passes; `CliWorkflowUnitTests` 18/18; Hygiene Cli 44/44; Core 103/103. Security is not the cause: `dotnet list package --vulnerable --include-transitive` reports no vulnerable packages. Correction: the clean-HEAD single-test rerun also fails with the same error, so the earlier note that HEAD passes 18/18 is not confirmed for this test in isolation; the failure is not introduced by C1. `LifecycleTests.HygieneBootstrapPreservesAnExistingEditorConfigByteForByte` passes; `ProfileAnalysis` no longer emits marker, `root = true` or mechanical findings. |
| AC-08 | Implement and prove the finite source-derived C# compatibility inventory using native effective Roslyn document options, with actionable pre-mutation conflicts only in normalize and no extra project acquisition. | done | C1 F02: the 18-entry inventory is proven in process (`CSharpCompatibilityContractTests`, 5/5). Native effective resolution through a real MSBuildWorkspace provider is proven by `CSharpWorkspacePreferenceTests` (root and nested conflicts, compatible sibling, absent, format delegation) and by `CliNormalizationInteropTests.NormalizeRefusesAnIncompatibleNestedPreferenceBeforeAnyWriteThroughTheProductionDelegation` (production Hygiene normalize refused, HEAD and index unchanged, bytes unchanged; `CliNormalizationInteropTests` 2/2). A3 adds `.globalconfig` coverage: `CSharpWorkspacePreferenceTests.GlobalConfigIncompatibleEffectivePreferenceRefusesNormalizeBeforeAnyPhaseAndChangesNoBytes` supplies the conflict through a `GlobalAnalyzerConfigFiles` item and proves normalize refusal with zero phases and unchanged bytes. The class passes 5/5 (see A3 evidence). C2 F03: the real-SDK contrast recorded in AC-06 (`CSharpRealSdkPreferenceTests` 1/1) supplies the SDK indent evidence; no new inventory or `.globalconfig` matrix. |
| AC-09 | Suspend Hygiene from the active solution, routine validation, release preparation and publication; retain its source and explicit development validation entrypoint. | done | Checkpoint `754ffab`. `DotNetAiWorkbench.slnx` lists only the 4 active-product src projects and 3 test projects (Autoformat, AgentTrace, AgentSkills); `dotnet sln list` confirms no Hygiene or Launcher project. Release build `dotnet build DotNetAiWorkbench.slnx -c Release --no-incremental`: exit 0, 0 errors, 11 analyzer warnings (IDE0090, CS0169, CA1416), 9 s. Hygiene CLI declares `PackAsTool=false`, `IsPackable=false`; registry no longer contains Hygiene; `eng/hygiene/validate.ps1 -Help` runs without building and registry lookup of hygiene is refused. Hygiene build and tests were not run (intentional). |
| AC-10 | Remove the launcher and runtime channel resolution entirely; install the two active products directly in fixed default and dev directories with independent replacement and direct invocation. | done | Launcher project deleted (`git rm`, checkpoint `754ffab`). Direct install: `eng/setup.ps1` saves only the root; `eng/deploy.ps1` publishes each product with one real SDK publish into owned staging, verifies build identity, then replaces only the selected `default` or `dev` directory (aside copy, restore on failure, refusal of unrecognized directories and locked files). Smoke `eng/deployment/smoke.ps1` passes from clean commit `05c5223` (exit 0, 32 s total; default publish 9.1 s, development publish 8.3 s). Verified: default and development apphosts run by full path and by PATH; stale `WORKBENCH_*` and `AGENTTRACE_*` selectors have no effect; development publish leaves default bytes identical; replacement removes stale files; injected fault restores the previous directory; locked apphost refused; incomplete staging refused before replacement; unrecognized directory and its content kept; no pointer, manifest or legacy state created. |
| AC-11 | Verify the two-product engineering boundary and direct two-directory installation with focused executable checks and disposable smoke; no Hygiene validation, publication or actual workstation deployment. | done | Focused and smoke checks below pass. The former diff-whitespace blocker (planner-owned `docs/milestones/M0049-native-biome-selection.md` lines 129 and 133) is resolved by planner revision `b9661f5`; `eng/check-diff-whitespace.ps1` now passes. The aggregate `eng/validate.ps1` was not repeated. No operator installation, PATH, publication or deployment was changed. |
| DOC-01 | Planner reconciles product guidance, spec, README, embedded skill, help and milestone index with the accepted implementation; no implementer-authored documentation prose. | done | Planner reconciliation after accepted correction (planner-accepted at `ae64e26`; implementer prose unchanged). Help strings for `init --biome` and the command descriptions changed in `Program.cs` and are reported for planner reconciliation. |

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
- Autoformat metrics: `candidateFiles` counts submitted Biome candidates; `selectedFiles` and `eligibleFiles` count known eligible C# and Razor only. Actual native processed count is not asserted.
- Removed API: `BiomePolicy.Render`, `BiomePolicy.MaxSourceBytes`, `BiomePolicy.SelectedRuleIds`, `BiomeExclusions`, `AutoformatCoordinator.BiomeRules`, `AutoformatPolicy` managed-block members.
- Hygiene `ProfileAnalysis` no longer emits the editorconfig marker, `root = true`, or mechanical setting findings.
- Package change: `DotNetAiCodeHygiene.Core` now declares `Microsoft.Bcl.AsyncInterfaces` 9.0.0 so the copied Roslyn CodeStyle analyzers have their bound dependency beside them. This affects the packaged tool's dependency set (planner to note).

## Open items

None. The former items (C2 focused verification, DOC-01 reconciliation, executable README and diff checks) are resolved by the C2 evidence, the planner's DOC-01 reconciliation and final acceptance at `ae64e26`. The release harness is outside M0049 and deferred to a separately authorized package release (see Final closure).

## Planner review C1

Reviewed exact head `1c05046b828a587541b04acc8ee48d0cf7cc6393`. Corrections required: [C1](../docs/milestones/M0049-native-biome-selection-C1.md). All existing obligations retained. Earlier validation results remain historical, including skipped native test, two failed Hygiene CLI tests, and Autoformat aggregate failure. The reported AutoformatLifecycleTests rerun does not cover the failed CorrectionContractTests method. Focused corrections before one final acceptance run per C1. No planner claim of independently executing Windows tests.

## A3 — remaining implementation scope

Read [A3](../docs/milestones/M0049-native-biome-selection-A3.md). Hygiene dormant, two active products installed directly. No further Hygiene execution or operator deployment/publication. Preserve C1 evidence, complete focused .globalconfig verification and AC-09–11. Planner DOC-01 pending.

## A3 evidence

Commits on `planning/M0049-native-biome-selection`: checkpoint `754ffab` (source change set); `f528f9b`, `4994c6c`, `fdea757`, `05c5223` (smoke corrections, each pushed). Smoke result below is from `05c5223`, a clean tree.

| Run | Command | Result |
|---|---|---|
| Release solution build | `dotnet build DotNetAiWorkbench.slnx -c Release --no-incremental` | exit 0, 0 errors, 11 warnings, 9 s. Project set: 4 src + 3 test projects, no Hygiene, no Launcher. |
| Repository diff whitespace | `eng/check-diff-whitespace.ps1` (first run, at `5901c72`) | exit 1. `M0049-native-biome-selection.md:129` and `:133` trailing whitespace (planner-owned). Not edited. |
| Repository diff whitespace, rerun | `eng/check-diff-whitespace.ps1` at `b9661f5` (planner revision) | exit 0, "Repository diff whitespace check passed." Resolves the blocker above. |
| Direct-install smoke | `eng/deployment/smoke.ps1` | exit 0, 32 s total. Default publish 9.1 s, development publish 8.3 s. All sections PASS (refusals, setup, default publish, PATH, development isolation, replacement/restore/staging/refusal, status). |
| Focused AgentSkills | `eng/agentskills/validate.ps1` | 36/36 passed (after Hygiene removal). |
| Focused C# preference | `eng/autoformat/validate.ps1 -Class CSharpWorkspacePreferenceTests` | 5/5 passed, including the new `.globalconfig` refusal. |
| README policy | `eng/validate-readme.ps1` | exit 0. |
| Registry | registry `-List` | passed; two tools (autoformat, agenttrace). |

Smoke defects found and corrected during this run (test-side, not deployment defects): an assertion passed its comparison as command arguments; a probe variable shadowed the script's `-Help` switch; a `Get-Command` result with two matches was compared as an array; an exclusive lock was taken before the copy that needed it. The deployed directory contents were verified correct each time.

Not run: aggregate `eng/validate.ps1` (not repeated under this instruction; the diff-whitespace stage it stopped at now passes); release harness (needs a candidate); Hygiene build and tests (intentionally excluded). DOC-01 remains pending with the planner.

## Planner final review (2026-12-08)

Reviewed implementation head `8bb820fb12b5b014290c00be4b24898a239789a0`. Source and A3 recorded evidence support AC-09–11: 9 s active solution build, direct smoke 32 s, AgentSkills 36/36, .globalconfig workspace class 5/5, two active registry entries, whitespace blocker resolved. C1 aggregate 220/220 remains historical. AC-02/05 reopened: the test advertised as native ignored-only uses fixed Workbench exclusions dist/vendor, so no native process runs, and the field regression omits Markdown front-matter opt-out. AC-06/08 reopened only for native SDK format contrast, not Roslyn provider redesign. See [C2](../docs/milestones/M0049-native-biome-selection-C2.md). No independent Windows test execution. Do not merge before C2 review.

Planner documentation reconciliation completed in two commits: README, Autoformat and dormant Hygiene skill, provider extension 0.4.0, engineering, architecture, project guidance, current configuration/metrics/help specs, AGENTS and indexes now describe the active pair and direct installation. Prior Hygiene lifecycle usage is preserved in the dormant reference. DOC-01 awaits only executable README and diff-whitespace verification; no additional implementer prose needed.

## C2 evidence

Implementation under test: planning head `d48f35e`, with this C2 change limited to test files and this ledger. No production code changed; no demonstrated production defect was found. Fixture: scratchpad `biome-fixture`, git commit `53da819`, clean, Biome 2.6.10 (`cli-win32-x64/biome.exe --version`), supplied through `AUTOFORMAT_BIOME_FIXTURE`.

| Run | Command | Result |
|---|---|---|
| Native interop class | `eng/autoformat/validate.ps1 -Class BiomeNativeInteropTests` (fixture set) | exit 0, 36 s, 5/5 passed, 0 skipped. Includes the C2 native exclusion and root/nested/Markdown/VCS tests; the earlier four tests unchanged except the replaced `dist`/`vendor` test. |
| Real SDK C# class | `eng/autoformat/validate.ps1 -Class CSharpRealSdkPreferenceTests` | First run exit 2: my expected depth-one indentation was wrong (SDK output was correct at depth two). Expectation corrected; rerun exit 0, 34 s, 1/1 passed, 0 skipped. |
| README policy | `eng/validate-readme.ps1` | exit 0, 1 s. |
| Diff whitespace | `eng/check-diff-whitespace.ps1` | exit 0, 1 s. |

Byte contrasts, from the test assertions and native probes on the same inputs:
- Ignored-only request (`src/ignored.ts`): executes `biome-format`, exits 0 with `--no-errors-on-unmatched`, zero bytes changed. Without the switch the same request exits 1 (`No files were processed`).
- Mixed request: the eligible `let   requested=1` becomes `let requested = 1;`; the ignored file and the adjacent file keep their bytes.
- Root (4-space) versus nested (`extends: //`, 2-space) on the same source: `function g() {\n    return 1;\n}\n` and `function f() {\n  return 1;\n}\n`.
- Issue template with YAML front matter (`.github/ISSUE_TEMPLATE/bug.md`) under the formatter-disabled override: exact bytes kept. Without the override the native formatter rewrote the front matter to `## name: Bug about: report`; this is the field regression the override prevents. Unprotected control `docs/note.md`: `Body   text` becomes `Body text`.
- VCS: a tracked source matched by `.gitignore` is unchanged with `vcs.enabled` and `useIgnoreFile`; the same file is formatted with VCS disabled (probe). Tracked non-ignored control becomes `let eligible = 1;`.
- Configuration bytes (`biome.jsonc`, `src/nested/biome.json`, `biome.json` deletion committed) are unchanged by format.

Native semantics recorded for planner reconciliation:
- A nested configuration without `"extends": "//"` does not inherit root formatter settings; it used Biome defaults (tab indentation) in the probe. The test uses `extends: //`.
- A `!` pattern in `files.includes` excludes a file from native formatting and linting. It is not a Workbench fixed exclusion, so the candidate reaches native Biome.
- `--no-errors-on-unmatched` is the verified switch for ignored-only success.

C# real-SDK result: format is whitespace-only with the real SDK. Root `indent_size = 4` applies to the root file; nested `indent_size = 2` applies to the nested file. A selected nested normalize is refused before any write because `indent_size` is not the compatible layout step (4). The unselected nested conflict does not block the root normalize.

Not run under C2: the aggregate `eng/validate.ps1`, Hygiene validation, the deployment smoke, the release harness, the solution build and `CSharpWorkspacePreferenceTests` (unchanged; its earlier 5/5 evidence is preserved). DOC-01 remains with the planner.

Acceptance: AC-02, AC-05, AC-06 and AC-08 were accepted by the planner at `ae64e26` (status now `done`). AC-01, AC-03, AC-04, AC-07 and AC-09–11 are unchanged.

## Final closure

- Accepted implementation head: `ae64e26038041e427d9b9325906ba1edd6d8ea4b` (PR #77 head verified before closure). The planner accepted all milestone obligations, including C2 and DOC-01; no further implementation correction is required.
- Obligations: AC-01 through AC-11 and DOC-01 are `done`. No `pending`, `reopened` or `awaiting` status remains.
- Open items: none. Resolved blockers removed: the native ignored-only test gap, the Markdown front-matter and VCS coverage gap, the real SDK C# contrast gap, and the planner-owned diff-whitespace defect (planner revision `b9661f5`).
- Outside M0049 scope and deferred: release harness (`eng/release/test-release-infrastructure.ps1`) requires an official candidate and a separately authorized package release. No NuGet package was published by this milestone.
- Closure is ledger reconciliation only. Historical evidence in the earlier sections is preserved unchanged.
- Merge and deployment follow in the closing operation, recorded in the final report rather than this ledger.
