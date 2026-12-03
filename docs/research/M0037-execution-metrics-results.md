# M0037 execution metrics and Autoformat architecture: measurement record

Status: under Amendment A1 (see `.execution/M0037-execution-metrics-autoformat-architecture.md`). This file reconciles the evidence collected before the A1 corrections with the corrected implementation.

Raw run folders stay outside the repository; sanitized copies live under `docs/research/evidence/M0037/`.

## Important scope statement

No observation below was taken on the final corrected revision. The corrected implementation is the continuation of PR #66 from `ee19eab54d08d26013b7d63d762174f389ff0842` through the commits listed under "Corrections since the measurements". The timing and metrics below describe the product revisions named in each row, not the final revision. Where the final revision changes a measured path, the difference is listed explicitly.

## Measurement identities

| Label | Target repository revision | Product revision that produced the run | Tool version | Runtime | SDK version |
|---|---|---|---|---|---|
| Baseline architecture, YADG | `c3701b40c8c937f3136fb946dd92fa0fc46e31b7` (scope `src tests`, submodules initialized) | `e3e5ee9` plus a label fix (`-` to `_` in git/dotnet metric labels); driver checkpoint commit `e34c9f41` | `0.13.0-preview.0` | `.NET 11.0.0-rc.3.26522.148` | Not recorded (`sdkVersion` is null in every artifact) |
| Redesign architecture, YADG | `c3701b40c8c937f3136fb946dd92fa0fc46e31b7` | `b20c920` (label fix plus production `dotnet restore`); measured before A1 corrections | `0.13.0-preview.0` | `.NET 11.0.0-rc.3.26522.148` | Not recorded |
| Baseline architecture, Workbench | `d10f24acd2177212848a8c58259734ee8aa76dd3` (full scope) | `e3e5ee9` plus label fix; checkpoint `47da0a89` | `0.13.0-preview.0` | `.NET 11.0.0-rc.3.26522.148` | Not recorded |
| Redesign architecture, Workbench | `d10f24acd2177212848a8c58259734ee8aa76dd3` | Results notes name product commit `ebd5c41` (with later docs); the timing file records target revision `d10f24a`. Checkpoint `5e4ce54e`. The product-commit identity is as recorded and was not re-verified. | `0.13.0-preview.0` | `.NET 11.0.0-rc.3.26522.148` | Not recorded |

Host for all runs: Windows 11 (10.0.26300), 8 logical processors. Each timing is a single run.

Raw run folders (outside the repository, under `C:\srcC\General\m0037-runs`) map to these identities:

- `runs-attempt4/yadg-baseline`: HEAD `e34c9f4` (checkpoint `e34c9f41`), 39 dirty files, elapsed 122,355.8 ms, exit 0. This is the measured YADG baseline. The sanitized timing file in this record reports 122,649 ms. Both figures are kept; the artifacts do not reconcile them.
- `runs-attempt5/yadg-redesign`: HEAD `a67ac46` (matches the redesign checkpoint), 39 dirty files, elapsed 89,413.7 ms. The sanitized timing file reports 89,657 ms; both are kept for the same reason.
- `runs-workbench/workbench-baseline`: HEAD `47da0a8`, 122 dirty files.
- `runs-workbench/workbench-redesign`: HEAD `5e4ce54`, 122 dirty files.
- Not measured artifacts: `runs/yadg-baseline` (an earlier attempt that exited 2 at normalize, HEAD `99c6c06`), and `runs-attempt2` and `runs-attempt3` (superseded attempts).

## Observation register

Status key: **Reused** means the observation is valid evidence for the architecture it measures. **Superseded** means it is kept for audit only. **Not on final revision** applies to every reused observation.

| Observation | Artifact | Status | Result |
|---|---|---|---|
| YADG baseline normalize | `yadg-baseline-timing.json`, `yadg-baseline-normalize-metrics.json` | Reused (baseline, `e3e5ee9` + label fix) | exit 0, 122,649 ms, 39 changed files, checkpoint policy 1,214 bytes |
| YADG redesign normalize | `yadg-redesign-timing.json`, `yadg-redesign-normalize-metrics.json` | Reused (`b20c920`) | exit 0, 89,657 ms, 39 changed files |
| YADG redesign, before restore fix | `yadg-redesign-prerestorefix-timing.json` | Superseded: 40 changed files, so output differed. Restore was a no-op, so `--no-restore` phases ran against unrestored packages. | exit 0, 78,208 ms (not comparable) |
| YADG baseline attempt with instrumentation failure | `yadg-baseline-attempt-instrumentation-failed-timing.json` | Superseded: metric label `git.rev-parse` rejected by the validator | not a product measurement |
| Workbench baseline normalize | `workbench-baseline-timing.json`, `workbench-baseline-normalize-metrics.json` | Reused | init 14,785 ms exit 0; normalize 298,987 ms exit 0; 122 changed files |
| Workbench redesign normalize | `workbench-redesign-timing.json`, `workbench-redesign-normalize-metrics.json` | Reused (target `d10f24a`, see identity table) | init 15,584 ms exit 0; normalize 134,253 ms exit 0; 122 changed files |
| Acquisition trial (MSBuild `-getItem:Compile`) | `acquisition-trial-msbuild-getitem.json` | Reused, bounded trial | see "Acquisition and SDK decisions" |
| Byte comparison | `*-source-hashes.txt` | Reused; re-verified in this reconciliation | YADG 155/155 lines identical; Workbench 128/128 lines identical |

### Recorder defect present in every recorded normalize artifact

In all four normalize artifacts, the `rewrite.normalize` span has `outcome: "incomplete"` even though the command completed with exit 0. The recorder that produced these files did not complete the rewrite span on success (correction MET-01). The command-level `outcome: "complete"` and the byte comparison are valid. The `rewrite.normalize` outcome in these artifacts is not evidence that the span completed, and it is corrected in the final revision (`ExecutionOutcome.Complete` is now recorded on success and `Failed` on a thrown failure, covered by `ZeroTargetRewriteCompletesItsSpanAndAFailedPhaseRecordsFailure`).

Also, every artifact's `environment.sdkVersion` is null. The SDK version is therefore not recorded in any artifact. SDK provenance gathered afterwards is in "SDK provenance" below; it is not a measurement. The runtime version is recorded.

## Counts from the artifacts

Counts were computed from the sanitized JSON in this reconciliation.

| Metric | YADG baseline | YADG redesign | Workbench baseline | Workbench redesign |
|---|---|---|---|---|
| Span records | 24 | 26 | 72 | 44 |
| Targets (`discovery.targets`) | 43 | 43 | 126 | 126 |
| Project acquisition passes (`projectAcquisition`) | 2 (policy and assignment) | 1 | 2 (policy and assignment) | 1 |
| Projects evaluated per pass | 13 | 13 | 13 | 13 |
| Format batches (`batchPlan.batches`) | 1 | 1 | 13 | 4 |
| Format invocations (`dotnet.format.*`) | 2 | 2 | 26 | 8 |
| Restore processes (`dotnet.restore`) | 0 | 1 | 0 | 4 |
| Git spans | 5 | 5 | 5 | 7 |
| Process-launch spans (all children) | 8 | 9 | 32 | 20 |
| Changed files | 39 | 39 | 122 | 122 |

Interpretation limits: one run per architecture on one host. The table shows what was observed. It does not establish causes. For example, the reduction from 13 to 4 format batches in the Workbench redesign is observed but its cause is not established by these artifacts.

## Diagnostic builds of the redesign outputs

One `dotnet build <solution> -c Release --nologo` per redesign target, run once in its checkout after the measurements. Build output was checked for warnings, errors and error diagnostics, and the dirty count was taken after the build.

| Target | Checkout revision | Exit | Duration | Warnings | Errors | Dirty before (run folder) | Dirty after build | SDK |
|---|---|---|---|---|---|---|---|---|
| YADG redesign (`Yadg.slnx`) | `a67ac46` | 0 | 28,203 ms | 0 | 0 | 39 | 39 | 10.0.403 |
| Workbench redesign (`DotNetAiWorkbench.slnx`) | `5e4ce54` | 0 | 16,757 ms | 12 | 0 | 122 | 122 | 11.0.100-rc.3.26522.148 |

The build did not change any tracked file (dirty counts unchanged). The obj state before each build was not recorded, so these durations are not comparable to the measured normalize timings. The 12 Workbench warnings are not categorized here.

## SDK provenance

- YADG redesign checkout (`a67ac46`): `global.json` requests 10.0.400 with `latestFeature` roll-forward; the resolved SDK is 10.0.403 (diagnostic build above).
- Workbench redesign checkout (`5e4ce54`): `global.json` requests 11.0.100-rc.1 with `latestFeature` roll-forward; the resolved SDK is 11.0.100-rc.3.26522.148.
- The SDK that ran the measured processes is not recorded in any artifact. The baseline checkouts' SDK resolution was not recorded. The values above describe the redesign checkouts, not the measured runs.

## Differences between the measured revisions and the final corrected revision

The final corrected revision is the branch head after the A1 continuation commits (see "Corrections since the measurements"). It differs from the measured redesign revisions in these ways:

1. **Rewrite span outcome.** Success completes `rewrite.normalize`; failure records `failed`. The measured artifacts recorded `incomplete` on success.
2. **Restore verification.** After `dotnet restore`, every modified or deleted tracked path (including `.editorconfig`, project files and unselected sources) is compared with its pre-restore fingerprint. When a checkpoint exists, failure to read tracked state fails the run and is not treated as empty. This adds the spans `restoreBaseline` and `restoreTrackedVerify`. Their cost is a `git ls-files` plus hashing of tracked changes, which was not measured.
3. **Single repository inventory.** Policy validation, target selection and project acquisition now share one pruned walk recorded as the span `repositoryInventory`. The measured redesign already used one project-acquisition pass; its discovery walk was separate. The walk excludes reparse points, so a linked directory outside the repository is not inventoried. The inventory walk is expected to be small relative to MSBuild evaluation, but this is not measured on the final revision.
4. **Metrics lifecycle and child accounting.** Process start attempts, starts, failures and completions are recorded separately. Concurrency is computed from successful process lifetimes only. Stream draining is excluded from concurrency. Finalization or disposal failures no longer change the product exit code. These changes affect the metrics record, not the product's work.
5. **Resource observations.** Current-process I/O deltas and entry working-set values are recorded where the platform supports them. Process-tree totals are marked unavailable with reason `directChildrenOnlyNotTreeAccounted`.
6. **Process lifetimes and Hygiene launches.** Process spans carry `lifetimeStartOffsetMs` and `lifetimeMs`, and a lifetime ends at process exit before output drains. Hygiene's production Git, MSBuild and `dotnet` launches are observed per process, and its adapter spans were removed. The measured runs are Autoformat runs and include no Hygiene launches.

Items 2 and 3 change the product's work sequence, so the final revision's normalize timing differs from the measured values in a way this record cannot quantify.

## Corrections since the measurements

These are the A1 corrections that changed behaviour or evidence. Each is covered by a focused test.

- MET-03 destination safety: worktree root resolution, protection of explicit output, audit, store and skill-target paths, rejection of reparse ancestors. Tests: Hygiene `MetricsDestinationInsideTheRepositoryIsRejectedFromANestedDirectory`, AgentTrace `MetricsDestinationInsideTheRepositoryIsRefusedFromANestedDirectoryWithoutRepo`, `ExportOutputCollidingWithMetricsDestinationIsRefused`, AgentSkills `DestinationBelowAJunctionIsRejectedAsAmbiguous`.
- MET-01 scope lifecycle: rewrite span outcome and guarded finalization. Test: `ZeroTargetRewriteCompletesItsSpanAndAFailedPhaseRecordsFailure`; `DisposalWithoutAnExplicitFinishRecordsIncompleteNotSuccess`.
- MET-02 subprocess accounting: concurrency from successful lifetimes only. Tests: `OverlappingSuccessfulChildLifetimesReachConcurrencyTwoAndAFailedLaunchDoesNotCount`; `AdjacentChildLifetimesNeverOverlapAndReachConcurrencyOne`.
- AUTO-04 restore safety: tracked-file verification after restore. Tests: `RestoreChangingTrackedEditorConfigStopsBeforeAnyPhaseAndPreservesIt`; `RestoreChangingUnselectedTrackedSourceStopsBeforeAnyPhase`; `PreExistingAuthorizedEditIsNotTreatedAsARestoreChange`.
- AUTO-01 discovery: one inventory per command. Test: `RepositoryInventoryIsWalkedOnceAndReusedByTargetsAndProjects`.
- AUTO-01 discovery safety (second correction): the inventory skips reparse points; explicit relative files resolve against the repository root and are owned by their nearest project. Tests: `AutomaticDiscoveryNeverInventoriesALinkedSourceOutsideTheRepository`, `ExplicitRelativeFileIsOwnedByItsNearestProjectRegardlessOfWorkingDirectory`.
- AUTO-04 fail closed (second correction): when a HEAD checkpoint exists, failure to read HEAD or the index stops the run and is not treated as empty. Tests: `FailedTrackedStateInspectionIsAnErrorWhenACheckpointExistsAndEmptyWithoutOne`, `RestoreThatCorruptsTheIndexStopsBeforeAnyPhaseAndPreservesSources`.
- MET-02 lifetimes (second correction): process spans carry `lifetimeStartOffsetMs` and `lifetimeMs`; the lifetime ends at exit, before output draining. Test: `RealChildLifetimeEndsAtExitWhileDelayedOutputDrainsAfterwards`.
- MET-04 Hygiene instrumentation: production Git, MSBuild and `dotnet` launches are observed per process with their exit codes; controlled runners are never observed. Tests: `ExternalCommandObservationTests` (four tests).

Commits on `implementation/m0037-execution-metrics-autoformat-architecture` for this continuation: `b598fe4` (MET-01/02/03), `5980ef4` (AUTO-04), `58888ea` (AUTO-01), `95d4182` (AUTO-01/04 corrections, MET-02 lifetimes), `bfb75c1` (MET-04). Later commits are listed in the PR description.

## Interpretation

- Output equivalence holds for both targets (source hashes identical between baseline and redesign). This is the only comparative claim the evidence supports for the final design.
- Single-run timing differences (YADG 122.6 s to 89.7 s; Workbench 299.0 s to 134.3 s) are indicative only. The redesign had fewer project-acquisition passes and fewer format batches, and it moved restore into an explicit phase. The contribution of each change is not separated by these runs.
- The final corrected revision has not been timed. Its timing would differ for the reasons listed above.

## Acquisition and SDK decisions (AUTO-03, AUTO-02/04)

- **Acquisition trial (one candidate, bounded):** `dotnet msbuild -getItem:Compile -getProperty:LangVersion,DefineConstants,Nullable,ImplicitUsings,TargetFramework` on `src/DotNetAiWorkbench.Autoformat.Core`. Evidence: `docs/research/evidence/M0037/acquisition-trial-msbuild-getitem.json`.
  - Matched: 9 Compile items equal 9 `.cs` files on disk.
  - Counterexamples: `LangVersion` is reported as the string `default` (no resolved language version), and implicit generated sources from `ImplicitUsings` and SDK generators are not Compile items. Effective parse options and full workspace membership therefore require the Roslyn workspace.
  - **Decision:** retain the single `MSBuildWorkspace` as the acquisition route, with command-scoped reuse of the nearest project for explicit files and one shared inventory and owner index for directory and repository targets. This decision is not reopened by correction AUTO-01.
- **SDK consolidation (bounded):** `dotnet format` accepts one subcommand (`whitespace`, `style` or `analyzers`) per invocation, and no single supported invocation runs both. **Decision:** retain separate style and whitespace phases, both with `--no-restore` after the explicit restore.

## Remaining evidence gaps (not performed in this reconciliation)

- No timing or metrics run on the final corrected revision. A re-measurement is needed before any comparative timing claim about the final revision. It was not repeated here because each normalize run takes 90 to 300 seconds per target, and the A1 correction scope did not require it for correctness.
- The SDK that ran each measured process is not recorded in any artifact (`sdkVersion` is null). The SDK resolved by each redesign checkout is in "SDK provenance"; it is not the measured SDK.
- Diagnostic builds of both redesign outputs were run once each (see "Diagnostic builds"). They are build checks, not timing comparisons.
- Disk throughput is unavailable on this platform. Process I/O counters are explicit process-level I/O, not physical disk throughput.
- Process-tree CPU and working set are not accounted. Only direct children are observed, where their handles allow.

## Evidence files

- `docs/research/evidence/M0037/yadg-baseline-timing.json`
- `docs/research/evidence/M0037/yadg-redesign-timing.json`
- `docs/research/evidence/M0037/yadg-baseline-normalize-metrics.json`
- `docs/research/evidence/M0037/yadg-redesign-normalize-metrics.json`
- `docs/research/evidence/M0037/yadg-baseline-source-hashes.txt`
- `docs/research/evidence/M0037/yadg-redesign-source-hashes.txt`
- `docs/research/evidence/M0037/workbench-baseline-timing.json`
- `docs/research/evidence/M0037/workbench-redesign-timing.json`
- `docs/research/evidence/M0037/workbench-baseline-normalize-metrics.json`
- `docs/research/evidence/M0037/workbench-redesign-normalize-metrics.json`
- `docs/research/evidence/M0037/workbench-baseline-source-hashes.txt`
- `docs/research/evidence/M0037/workbench-redesign-source-hashes.txt`
- `docs/research/evidence/M0037/acquisition-trial-msbuild-getitem.json`
- Superseded, kept for audit: `yadg-redesign-prerestorefix-timing.json`, `yadg-baseline-attempt-instrumentation-failed-timing.json`
