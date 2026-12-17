# Execution Obligation Ledger — M0054-agenttrace-configuration-routing

> Planner-seeded operational inventory. The milestone is authoritative; this is not a test-to-obligation matrix.

**Milestone:** docs/milestones/M0054-agenttrace-configuration-routing.md
**Updated:** 2026-12-17 (implementation and focused validation complete; native deployment/performance boundary pending)

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Source-local provider/identifier and consistent command-capture policy | complete | Schema-2 repository policy drives both manual and native capture; focused capture/config tests pass. |
| AC-02 | Central named SQLite locations, atomic administration and effective-config inspection | complete | Set/list/remove is atomic and non-destructive; show is read-only. Focused admin/fail-closed tests pass. |
| AC-03 | One destination resolver across recording, reading and destination protection | complete | Manual, hook, readers, SQL and metrics use the resolved destination; tested actual SQLite/JSONL stores and metrics protection. |
| AC-04 | Durable provider-native session-to-origin/destination binding and lifecycle | complete | Hashed locked route records pin provider sessions across processes/cwd changes; remap refusal and restoration tested. |
| AC-05 | Quiet unattributable skips and observed-root mismatch evidence without orphan logs | complete | Unknown sessions skip silently; valid root mismatch is true-only in raw/SQL, missing cwd remains attributable. |
| AC-06 | Preservation of native event and integrated M0053 token accounting, manual and analytical semantics | complete | M0053 `TokenUsageTests` 22/22 and full AgentTrace 84/84 passed; additive SQL mismatch field and export contracts verified. |
| AC-07 | Repeatable opt-in process benchmarks and comparable baseline/native latency evidence | in progress | Reusable fresh-process harness is implemented. Published M0053 baseline captured before edits; comparable M0053 harness cells are captured. Exact final native measurements/evidence pending disposable deployment smoke. |
| AC-08 | Early ingestion dispatch and economical storage path preserving correctness | complete | Exact registered ingest bypasses the command graph; existing SQLite avoids recurring DDL/journal changes; first-use remains locked/WAL-backed. Full AgentTrace validation passed. |
| AC-09 | Whole AgentTrace CLI Native AOT win-x64 with published-binary behavior | in progress | Disposable toolchain preflight passed. A whole-CLI AOT artifact ran `--build-info` with `nativeAot: true`; final committed-source publish smoke and end-to-end command checks pending. |
| AC-10 | Standard local deployment installs and safely replaces genuine native AgentTrace beside managed Autoformat | in progress | Deployment stages the native exe, checks x64 PE/CLR-header shape and no managed sidecars, recognizes managed/native prior shapes; committed-source deployment smoke pending. |
| DOC-01 | Direct documentation, help, skill, manual transition, deployment and benchmark instructions | complete | README, architecture, engineering, planning extension, embedded skill and deployment/help text updated. |

## Implementation progress / resume context

- M0053 accepted/integrated revision `04e0f657af4cad26526ddcbe5411b7cb1d4b3137`; this branch starts at planning revision `ecbbae552d843d69ebe6ce60c3048839b4e19304`.
- Preflight: .NET SDK `11.0.100`; disposable `net11.0 win-x64` `PublishAot=true`, self-contained publish succeeded and the resulting native `Smoke.exe` printed `M0054-AOT-OK`. Temporary artifact: `%TEMP%\M0054-AotPreflight-f571c4da112343a6ab5727a5188fe08c`.
- Baseline before product edits: exact M0053 revision in a detached disposable worktree and Release `win-x64` framework-dependent publish at `%TEMP%\M0054-baseline-M0053\publish\DotNetAiWorkbench.AgentTrace.Cli.exe`. 20 fresh-process samples per cell, isolated Git fixtures and redirected `LOCALAPPDATA`. Initial timings (ms): skip median 180.8 / p95 226.8 / first 805.2 / min-max 155.6–805.2; JSONL SessionStart median 289.6 / p95 317.5 / first 317.5 / min-max 249.0–332.1; SQLite SessionStart median 365.5 / p95 405.0 / first 602.8 / min-max 349.9–602.8. Each recording sample appended its expected lifecycle event. Raw initial samples: `%TEMP%\M0054-baseline-M0053\baseline-samples.json`.
- Comparable process harness baseline: same exact published M0053 executable, same host, synthetic payloads and fixture verification outside the timer; 20 samples for startup, quiet skip, initial JSONL SessionStart, ordinary JSONL edge and ordinary SQLite edge. Bounded 10-sample cells cover fresh SQLite schema creation and synthetic eligible Codex usage. Raw JSON results are temporarily under `%TEMP%\M0054-benchmark-baseline-results-eeb8654e46504bf0b9ea07de40249fd3`; the committed result file will include the compact comparison and sample data after final native measurements. These numbers include direct process startup and stdin drain; they are not routine timing assertions.
- Focused implementation checks: `NativeHookTests` 15/15, `M0054ConfigurationTests` 2/2, `EventRecorderTests` 17/17, `TokenUsageTests` 22/22, AgentSkills `ExecutionMetricsContractTests` 20/20, and Autoformat `AutoformatContractTests` 11/11. Additional M0054 mapping-refusal case 1/1. Declared complete AgentTrace validation: 84/84, 0 failed, 0 skipped, 40.7 s script elapsed. This was the final source validation boundary; a subsequent removal of one unused local in the route binder has no behavior effect.
- Starting implementation after required preflight/baseline. Existing unrelated untracked `.execution/validation/` is preserved.

## Completion accounting

Preserve every obligation ID. Keep entries current through checkpoints and interruptions; reopen inaccurate done entries. Before COMPLETE, reconcile all effective IDs against actual outcomes, all done, and separately establish the milestone's focused validation evidence. Record material findings and limitations in the milestone completion note. Genuine scope changes require a recorded owner-approved amendment; ordinary technical adaptations do not.
