# M0034 Two-Repository Autoformat Experiments

## Status

**AWAITING HUMAN REVIEW.** Both experimental Draft PRs were regenerated under A2 with the corrected CLI (final A2 generation: see "Final A2 generation (CORR-07, 2026-11-30)" below) and remain unmerged. The initial raw-output commits are preserved; corrected generations are appended. Milestone closure requires the project owner's review decision. Nothing here authorizes merging, repairing generated source or release qualification.

## Experiment PRs

| Repository | Draft PR (DO NOT MERGE) | Base `main` | Experiment branch | Policy commit | Source-output commit |
|---|---|---|---|---|---|
| `carlrabbit/yadg` | [carlrabbit/yadg#26](https://github.com/carlrabbit/yadg/pull/26) | `1d3342e136b5b7fb65bd9357ae25d26d416ed23f` | `experiment/m0034-yadg-autoformat-raw-output` | `ec5a03f` (`.editorconfig`, +23) | `8ed4ec9` (33 `.cs` files) |
| `carlrabbit/dotnet-ai-code-hygiene` | [carlrabbit/dotnet-ai-code-hygiene#49](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/49) | `33f438a3c4507ea5ad86ac12bb587adacc682273` | `experiment/m0034-workbench-autoformat-raw-output` | none (`init` no-op) | `6504bbe` (90 `.cs` files) |

Planning PR: [carlrabbit/dotnet-ai-code-hygiene#48](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/48) (planning commit `50f419b52f947cbf3ab9da93fab50de8c1da3de0`). This implementation branch is `implementation/m0034-two-repo-autoformat-review-experiments`, cut from that commit.

Historical yadg PR #22 and earlier M0028–M0030 experiments were not touched.

## Formatter provenance (TOOL-01)

- One Release build of `DotNetAiWorkbench.Autoformat.Cli` from a detached worktree at workbench `main` `33f438a3c4507ea5ad86ac12bb587adacc682273`, outside both targets. Output DLL: `DotNetAiWorkbench.Autoformat.Cli.dll` (version `0.1.0`), built with `dotnet build ... -c Release -o <outside>`. Build succeeded in 8.4 s.
- The same DLL served both target runs, invoked as `dotnet <absolute DLL> <command> --output json` with the target repository root as working directory.
- Environment: Windows 11 Pro 10.0.26300; .NET SDK `11.0.100-rc.3.26522.148`; Git `2.56.0.windows.4`.
- Removed M0031 flags (`--check`, `--changed`, shadow preview) were not used.

## Command results

| Target | Command | Exit | Result | Wall time |
|---|---|---:|---|---:|
| yadg | `init --output json` | 0 | `initialized`; `.editorconfig` created (only changed path) | not captured by stopwatch (see note) |
| yadg | `normalize --output json` (one run, no path filter) | 0 | `complete`; 36 selected, 33 changed | 79.088 s |
| yadg | `dotnet build Yadg.slnx -c Release` on `8ed4ec9` | 1 | 1 error (CS8600), 0 warnings | 16.913 s |
| yadg baseline | `dotnet build Yadg.slnx -c Release` on untouched `1d3342e` (separate clone) | 0 | 0 errors, 0 warnings | 10.804 s |
| workbench | `init --output json` | 0 | `ready`; no changed paths (no commit) | 39.597 s |
| workbench | `normalize --output json` (one run, no path filter) | 0 | `complete`; 97 selected, 90 changed | 299.858 s |
| workbench | `dotnet build DotNetAiWorkbench.slnx -c Release` on `6504bbe` | 0 | succeeded, 0 errors, 11 warnings | 18.860 s |

Timing note: wall times are from `date` stopwatch around each process. The yadg `init` timing was lost to a missing `bc` in the shell and is not recorded. Single observations, not a benchmark.

## Generated changes

- Every changed file in both experiments is a tracked C# file; no non-C# or untracked output.
- Policy and source output were kept in separate commits where applicable. The workbench has no policy commit because its `.editorconfig` already carried the managed block.
- The formatter emitted soft-target notices for lines still above 120 characters where no supported wrapping boundary was found: 174 notices naming 87 files in the workbench run (90 changed), and 65 notices naming 33 files in yadg (33 changed). Some yadg notices repeat for the same file. The full notices are in each run's JSON output, which is not copied here.
- No generated source was hand-repaired, reformatted or restored. The formatter's output is preserved exactly as generated.

## Build diagnostics and attribution

**yadg (1 error).** `tests/Yadg.IntegrationTests/M0019FocusedTests.cs(345,23)`: `CS8600`, converting a possibly null value to a non-nullable type. The formatter rewrote `var current = new DirectoryInfo(...)` into an explicit `DirectoryInfo current = new(...)` in `FindRepositoryRoot` and expanded the loop body. The loop still assigns `current = current.Parent`. The untouched `main` baseline builds with 0 errors, so this error is **formatter-introduced**.

**workbench (1 warning, not an error).** `src/DotNetAiWorkbench.Autoformat.Cli/Program.cs(140,21)`: `CS8600`. This is the same rewrite in `FindRoot` (`var directory` became `DirectoryInfo directory = new(...)`). The formatter's Release build of this project at the unmodified `33f438a` reported no CS8600, so it is **formatter-introduced**. The other 10 warnings are `EnableGenerateDocumentationFile` configuration notices, which also appear in the baseline builds of the Autoformat projects. A full-solution baseline was not run.

**Correction to earlier evidence.** The M0030 revalidation report ([docs/research/M0030-autoformat-yadg-revalidation.md](M0030-autoformat-yadg-revalidation.md)) classified the same `M0019FocusedTests.cs:345` error as an existing target defect because "the original baseline has the same declaration and assignment". This M0034 baseline build of `main` `1d3342e` succeeded with 0 errors, and the `var` → explicit-type rewrite is the only change in that method. The attribution in M0030 is therefore not supported by current evidence. It is recorded here and was not edited in M0030.

## Reproducibility

- Inputs: workbench `33f438a` (formatter source), yadg `1d3342e` (target), workbench `33f438a` (target).
- No path filters, no repeated `normalize`, no `--check`/`--changed`. Each target received exactly one `init` and one `normalize`.
- No tests, renders, packages or release checks were run.

## Limitations

- One run per experiment and one diagnostic build per target. Timing values are single observations.
- The readability of the generated changes is not verified by any automated check.
- A local Git line-ending setting warned about CRLF for the yadg `.editorconfig`; this is a local client setting, not tool output.
- The workbench experiment formatted its own sources using a DLL built before the run. The DLL was never rebuilt from formatted source.

## Human review

Review is requested on both Draft PRs through inline and general comments. Comments are to be triaged after the owner decides. Selected observations require an explicitly agreed amendment or separate authorized correction before implementation.

## Owner review and first corrective amendment — 2026-11-29

The owner added **24 inline comments**, all against `src/DotNetAiCodeHygiene.Cli/Program.cs` in [Workbench Draft PR #49](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/49). Shorthand `nl` and `.` marks locate examples; they are not individually mandated transformations. Explicit questions concern inconsistent nested wrapping, anonymous-object formatting and declaration group separation.

A subsequent targeted inspection of other changed files found:
- The formatter-generated `Autoformat.Core/CSharpCanonicalizer.cs` puts `ArrayTypeWithoutSizes` and `InferCollectionType` on one physical line after an expression-bodied conversion.
- Indentation defects in `GateLocalReview.AcceptedBeforeThisGate` and `ModernizationSourceExceptions` conditional expressions.
- Oversized nested generic declarations and remaining long source lines, which warrant deliberate evaluation but do **not** themselves mandate a general pretty printer.
- The already confirmed `CS8600` `var` modernization error on nullable-reassigned `DirectoryInfo.Parent` patterns in **both** experiments.
- Repeated project-aware effective-policy validation in the workbench `init` path (39.597-s initial one-run observation).

The owner authorized only the specific **first correction amendment** in `docs/milestones/M0034-two-repo-autoformat-review-experiments.md` on the **existing M0034 implementation branch/PR #51**. The original A1 planner assignment (superseded by A2) was: the **SDK** handles expansion of compact statements/blocks, standard indentation and anonymous-object member newlines via three fixed EditorConfig settings; **custom Autoformat** handles conservative var modernization, member blank-line separation, and additional syntax-aware nested-expression line-break selection. SDK option verification is an implementation check, **not authority to replace SDK formatting with custom logic**. Under A1, any failure of an SDK-owned behavior returned to planning. This research entry is evidence and triage context, not independent implementation authority. Historical timings and raw output commits above remain unchanged.

**A2 supersession:** The planner inspected RewriteEngine, LayoutRewriter, AutoformatPolicy, CLI Initialize and the raw Program.cs examples. Final layout runs after SDK whitespace and currently derives continuation indentation from ancestor count; the SDK setting alone cannot establish final layout. A2 assigns custom ownership of indentation it introduces, defines canonical examples, and authorizes one bounded real-SDK capability comparison with a narrowly scoped normalize-only fallback. The SDK was not runnable in the planning environment; no probe result is claimed. Format stays SDK-only. See the effective milestone A2 and ledger. The original A1 statement above is historical, not operative.

**Next evidence**: one corrected formatter built independently, fresh baseline runs against both targets, append-only updates to Draft PRs #49/#26, one diagnostic solution build per corrected target, focused direct/SDK regressions, and a new human review of the corrected diffs. The original comments/commits stay visible, possibly as outdated GitHub diff locations. No source hand repairs in the targets, no repeat benchmarking and no PR merge.

## A2 bounded SDK capability experiment (CORR-02) — 2026-11-29

One disposable SDK project (`net11.0`, `Nullable` enabled, SDK `11.0.100-rc.3.26522.148`) with two identical clean copies. Copy A carries the previous fixed block; copy B carries the current block plus `csharp_preserve_single_line_statements = false`, `csharp_preserve_single_line_blocks = false` and `csharp_new_line_before_members_in_anonymous_types = true`. Both ran `dotnet format <project> whitespace --no-restore` (exit 0 each).

- Copy A: no change. The previous settings preserve every compact construct.
- Copy B expands, by SDK whitespace alone: same-line statement siblings; `try`, `if/else`, `for` and `while` blocks; single-line property accessors; method and local-function bodies; the single-line class body; and anonymous object members (`new` moves its brace onto its own line).
- Copy B leaves **compact** the `catch (Exception) { ... }` and `finally { ... }` clause blocks and block-lambda bodies (`() => { ... }`, both with and without a return value), in any position. These are the only demonstrated SDK gaps, and they are the complete normalize-only fallback scope under A2.

Consequence recorded for review: the workbench `Autoformat`-delegating Hygiene CLI test that expected `public class Space { ... }` to stay compact now sees the SDK expand it, which is the intended effect of the single-line block setting. The test fixture was updated to the canonical shape.

Sources and outputs are retained in the implementation's scratchpad only and are not committed.

## A2 corrected regeneration (CORR-07) — 2026-11-29

**Pinned corrected CLI.** One Release publish of `DotNetAiWorkbench.Autoformat.Cli` from a detached worktree at implementation commit `91a8d45` (behaviour commits `3f592bb` and `91a8d45`), outside both targets. Immutable DLL `DotNetAiWorkbench.Autoformat.Cli.dll` SHA-256 `988227b5c9ae64104cc9dac030b316a6f5d8a90d1a978899b8682f13a15affd4`. The same DLL ran for both targets as `dotnet <absolute DLL> <command> --output json` from each disposable checkout. SDK `11.0.100-rc.3.26522.148`; Windows 11.

Each target used a fresh detached checkout of its recorded original base, `dotnet restore` of the root solution, one `init --output json`, one full `normalize --output json` (no path filter), and one `dotnet build <root solution> -c Release`. No target repair was made.

| Target (base) | Step | Result | Wall time | Prior generation |
|---|---|---|---:|---|
| workbench `33f438a` | `init` | `upgraded`; `.editorconfig` only; policy commit `ed55442` | 53 s | initial run: no-op |
| workbench | `normalize` | exit 0; 97 selected, **92 changed** | 1 300 s | 97 selected, 90 changed; 299.858 s |
| workbench | build `DotNetAiWorkbench.slnx` | **succeeded**: 0 errors, 10 warnings (pre-existing `EnableGenerateDocumentationFile` configuration notices), 0 CS-coded diagnostics | 36 s | 0 errors |
| yadg `1d3342e` | `init` | `initialized`; `.editorconfig` created; policy commit `a852fbb` | 12 s | not stopwatch-recorded in the initial run |
| yadg | `normalize` | exit 0; 36 selected, **33 changed** | 133 s | 36 selected, 33 changed; 79.088 s |
| yadg | build `Yadg.slnx` | **succeeded**: 0 errors, 0 warnings | 12 s | FAILED: CS8600 at `M0019FocusedTests.cs(345,23)` |

Source-output commits: workbench `0f16b59` (tree `f6803784…`); yadg `1e677ec` (tree `f9ea594…`). Timing caveat: the normalize durations are not comparable to the initial runs. Both were measured while other sessions' builds and tests shared the machine, and the workbench normalize ran `dotnet format` per project rather than per solution; treat them as observations, not an SLA.

**CS8600 sites.** Both original formatter-introduced CS8600 diagnostics are gone: no CS-coded error or warning appears in either corrected build. The workbench site was `Autoformat.Cli/Program.cs`, where `var directory = new DirectoryInfo(...)` had been converted to an explicit type and then assigned `directory = directory.Parent`. The corrected output keeps `var directory = new DirectoryInfo(Environment.CurrentDirectory);` because the local is later reassigned. The YADG site, `M0019FocusedTests.cs(345,23)`, no longer carries the explicit-type conversion in the corrected output and builds without CS8600.

**Append-only publication to the existing draft PRs.** Each PR head already contained its initial raw-output commits. A new commit was appended, and its tree equals the corrected generation tree; no force-push, rewrite, or hand fix was made.

- Workbench [carlrabbit/dotnet-ai-code-hygiene#49](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/49): previous head `6504bbe` → `d4564d9` (`style(M0034): regenerate raw Autoformat output with the corrected CLI`; 93 files: `.editorconfig` and 92 `.cs` files relative to `6504bbe`).
- YADG [carlrabbit/yadg#26](https://github.com/carlrabbit/yadg/pull/26): previous head `8ed4ec9` → `ceeb5d3` (34 files: `.editorconfig` and 33 `.cs` files relative to `8ed4ec9`).

**Overlong-line comparison.** Physical `.cs` lines longer than 120 characters, excluding comment-only lines (a raw count, not the tool's notice count):

| Target | Base `init` state | Prior generation | Corrected generation |
|---|---:|---:|---:|
| workbench | 2 950 | 2 469 | **759** |
| yadg | 1 945 | 1 410 | **265** |

The tool's own notices remain. They are emitted by both layout passes, so they overcount and are not used as the metric here. The remaining long lines are those with no supported syntax boundary, such as long string literals and single long names.

**Owner-flagged shapes.** In the corrected workbench output, `GateLocalReview.AcceptedBeforeThisGate` is `observations.Any(` on its own line, with each `&&` operand continued one level deeper than the call line, as A2 specifies. The owner's other examples were not individually re-audited in this pass; they are for owner review.

## A2 correction round 2 — status (2026-11-30)

- Corrections implemented in the implementation branch: top-level `var` scope; missing mandatory effective settings rejected behind a nested `root = true`; argument-list wrapping measured on the invocation head; anonymous-object expansion left to the SDK; overlong-line notices reported once per file from final bytes; the real-SDK fixture corrected to a committed clean-checkpoint input.
- SDK capability record (representative input, effective-option delta, both outputs): `docs/research/M0034-a2-sdk-capability-record.md`.
- (Historical, superseded by "Final A2 generation (CORR-07, 2026-11-30)".) **Experimental regeneration was deferred at that point.** The owner sequenced the next full regeneration after this round is accepted. The corrected generations already in PR #49 (`d4564d9`) and PR #26 (`ceeb5d3`) were produced by revision `91a8d45`. Neither contains output from round 2. Their PR descriptions now say so. CORR-07 is pending the final regeneration and is not waived.

## Final A2 generation (CORR-07, 2026-11-30)

Three generations now exist for each target. They are distinct and must not be conflated:

| Generation | Revision / CLI | Workbench PR #49 | YADG PR #26 |
|---|---|---|---|
| Initial (2026-11-29, historical) | `33f438a` / `33f438a` CLI | `6504bbe` (no policy commit) | `ec5a03f` policy + `8ed4ec9` output (CS8600 build failure) |
| First corrected (round 1) | CLI `91a8d45` | `d4564d9` | `ceeb5d3` |
| **Final A2 (this round)** | **CLI `66eb444`** (product source `8bd7ad3`) | **`2f82400`** | **`a880cab`** |

**Final CLI artifact.** Release publish of `DotNetAiWorkbench.Autoformat.Cli` from a detached worktree at `66eb444`, outside both targets. SDK `11.0.100-rc.3.26522.148`. `DotNetAiWorkbench.Autoformat.Cli.dll` SHA-256 `42848d221436f065b7e506df604bfb03b0b16bd43aad9aaac3c8b3073ec8ce38`. Product source of `66eb444` equals `8bd7ad3`; the newer commit changes only tests and the ledger.

**Procedure (both targets, identical).** Fresh detached checkout at the original baseline; `dotnet restore` of the root solution; one `init --output json`; policy checkpoint commit (disposable, not on the PR branch); clean checkpoint; one full `normalize --output json` with no path filter; source commit (disposable); one root-solution `dotnet build -c Release`. No hand repair. Then the source tree was appended to the existing PR branch as a fast-forward commit (`read-tree` to the generation tree). Trees of the appended commits were verified equal to the generation trees.

| Target | `init` | `normalize` (selected / changed) | Wall time (normalize) | Diagnostic build | PR commit |
|---|---|---|---:|---|---|
| Workbench `33f438a` | `upgraded`, `.editorconfig` only | 97 / 92 | 384 s | succeeded; 0 errors; 10 pre-existing `EnableGenerateDocumentationFile` configuration warnings; 14 s | `2f82400` |
| YADG `1d3342e` | `initialized`, `.editorconfig` only | 36 / 33 | 75 s | succeeded; 0 errors; 0 warnings; 10 s | `a880cab` |

Timing caveat: the machine was under lower load for this run than for round 1 (round 1 normalize: 1 300 s workbench, 133 s YADG). Durations are observations only, not benchmarks, and are not comparable with the initial 299.858 s and 79.088 s.

**Diagnostics.** No CS-coded error or warning in either final build. Both original CS8600 sites are gone: workbench `src/DotNetAiWorkbench.Autoformat.Cli/Program.cs` `FindRoot` keeps `var directory = new DirectoryInfo(...)` (reassigned via `directory = directory.Parent`); YADG `tests/Yadg.IntegrationTests/M0019FocusedTests.cs` `FindRepositoryRoot` keeps `var current = new DirectoryInfo(...)`, where the initial generation had `DirectoryInfo current = new(...)`.

**Overlong lines** (physical `.cs` lines > 120 characters, comment-only lines excluded): workbench 2 950 at base → 759 (round 1) → **762** (final, 3 more than round 1); YADG 1 945 → 1 410 → **265**. Files with a final long-line notice: workbench 79; YADG 28. Each file has exactly one notice.

**Focused inspection of the final generation (implementation-agent review, not a semantic review or owner approval).**

- Constructor argument with initializer (owner-flagged `Program.cs` `yoloAll`): correct. `Option<bool> yoloAll = new("--yolo-all")` stays on one line; the initializer follows on its own block. No hanging constructor argument.
- Boolean and conditional continuations (owner-flagged `GateLocalReview.AcceptedBeforeThisGate`): correct. `observations.Any(` on its own line, operands one level deeper, closing `);` at the call indentation. Conditional `?`/`:` levels in `ModernizationSourceExceptions` are one level per nesting.
- Nested invocations, lambdas and anonymous objects (`Program.cs`): correct. SDK-expanded anonymous members keep `new` / `{` / `}` at the anchor, and interiors shift with reflowed enclosing calls.
- Declaration groups and registrations (`Program.cs` `Build()`): correct. Option declarations are grouped; a blank line separates them from registrations and from `Command` declarations.

**Defect found — sticky over-wrap of constructor calls (material; returned for review, not fixed in this round).**

Mechanism. Pre-SDK canonicalization expands `var x = new T(...)` into an explicit `T x = new T(...)`, which lengthens the physical line. The pre-SDK layout pass then wraps the constructor argument list on that canonical text. The SDK's later implicit-object-creation fix shortens the call back to `new(...)`. Line breaks already in the input are sticky, so the wrap survives even though the call now fits. The round-2 contract ("short expressions that fit ... need not be wrapped") is not met for these.

Traced instances (file:line in the final generation; base form from `33f438a`):

- `src/DotNetAiCodeHygiene.Core/RepositorySession.cs:` `Dictionary<…> assigned = new(` / `StringComparer.OrdinalIgnoreCase` / `);`. Base: `var assigned = new Dictionary<…>(StringComparer.OrdinalIgnoreCase);` on one line. The call fits within 120 columns.
- `src/DotNetAiCodeHygiene.Core/Rules/SemanticReview/SharedModernizationBudget.cs:` `List<…> selected = new(` / `MaximumPackages` / `);`. Base: `var selected = new List<…>(MaximumPackages);`.
- `src/DotNetAiCodeHygiene.Cli/ToolInstallationScope.cs:41` `return new(` / `null,` / `null,` / `null` / `);`. Base: `if (…) { return new(null, null, null); }` on one line. The pre-SDK line was over 120 columns only because the `if` was not yet expanded.

Other candidates of the same measurable class (head ≤ 120 columns at their final column; not individually traced): workbench `src/DotNetAiCodeHygiene.Cli/Program.cs` `new("check", …)` and `new("expand", …)` on the line before `audit`/`check`; and several `new(StringComparer.OrdinalIgnoreCase)` sites in `ModernizationSourceExceptions.cs` and `Autoformat.Core/RepositorySession.cs`. A full count of such sites is pending the owner's decision. Wraps that are legitimate (block lambdas or multiline content as arguments) are not defects.

Remedy options for the owner (not implemented): make length decisions in the final pass only, so pre-SDK canonicalization geometry does not become sticky; or decide that SDK-shortened constructs should be re-measured after style. Either changes the layout architecture and is therefore not authorized in this round.

**Other residual limitations.** The spec's illustrative logical-chain example (about 105 columns) remains inline under the 120-column rule; owner interpretation pending. Overlong lines without a supported boundary remain. The policy checkpoint and source-output commit SHAs recorded above (`57e0cd1`, `585f274`, `7310bce`, `9a9d3d0`) were produced by the disposable runs; the corresponding PR commits contain their trees.

**Deferred.** Release qualification, packaging and installed-consumer checks were not run, as the milestone requires.

## A3 planning decision — 2026-11-30

Owner authorized the single final custom layout architecture in M0034 A3: modernizations only before SDK style/whitespace, one custom readability pass afterward. No initial full layout is justified by existing evidence. Preserve the A2 final generations and their build results; no full target regeneration or target builds in this focused round. Further generation requires owner decision after focused implementation review. The binding requirements are in the milestone, not this research note.

## A3 implementation status (2026-11-30)

- Production sequence now: `csharp-canonicalization` (modernizations only, `CSharpCanonicalizer.Modernize`), `sdk-style`, `sdk-whitespace`, then one `final-csharp-layout` (`CSharpCanonicalizer.ApplyReadabilityLayout`) per eligible file. The preliminary full custom layout is removed from the production pipeline.
- Focused verification on PR #51: Autoformat suite 57/57 passed. This includes the SDK-input ordering test (`SdkStylePhaseReceivesModernizedSourceWithoutReadabilityLayout`), the real-SDK fixture (format then normalize from a clean input, byte-identical second normalize), compact-flow convergence and short/long argument-list tests.
- Two tests that failed after the removal (`EngineNormalizesDisposableSdkProjectAndSecondPassIsStable`, `EngineCanonicalizesCompactFlowBoundariesInOnePass`) were traced to their test setup, not to the layout engine: they ran without the managed `.editorconfig` policy that the CLI always requires (`init`). With the policy initialized as production does, both pass; no layout-engine change was needed for them.
- Hygiene CLI: `NormalizeMutatesAcrossBatchedProjectsAndReportsActualChanges` passes. Three Hygiene CLI tests fail identically on the committed accepted revision `da07279`, so they predate A3: `IsolatedRepositorySupportsJsonExplainAndIgnoreLifecycle`, `ModernizationReviewDecideRecordsOneOccurrenceAndItemAcceptanceIsRejected`, `NativeSuppressionsAreValidatedSeparatelyAndDoNotDisableOtherSdkFixes`.
- No experimental repository was regenerated, built or modified. CORR-07 (A3 regeneration) is deferred pending owner review. No new experiment output is claimed.


## A3 focused verification (2026-11-30, `f68f12a`)

**Scope.** Focused correction only. The real-SDK fixture `SdkFixtureFormatAndNormalizeShareACleanInputAndNormalizeReachesAFixedPoint` gained two regression inputs that reproduce the observed sticky over-wrap class (the `ToolInstallationScope` and `RepositorySession`/`SharedModernizationBudget` shapes above). No production change, no new fixture, no per-case SDK process, and no experiment regeneration, diagnostic build or branch change.

**Regression cases and assertions (single fixture run).**

- Intermediate explicit-type expansion: `var report = new ReportDefinitionCollectionBuilder(sourceDocument, outputPath, enabled);` expands to an explicit declaration of 126 columns before SDK implicit object creation shortens it. Final output must contain `        ReportDefinitionCollectionBuilder report = new(sourceDocument, outputPath, enabled);` and must not contain `= new(` followed by a line break.
- Compact control flow: `if (workingDirectory.Length > 0 && selectedScope.Length > 0 && enabledForCurrentUser) { return new(null, null, null); }` (127 columns, constructor starting at column 104). Final output must contain `            return new(null, null, null);` and must not contain `return new(` followed by a line break.

**Discrimination against the previous generation.** The same fixture file was run against the accepted A2 generation `9aba26a` in a temporary worktree (removed afterwards; no branch or experiment touched):

| Case | A2 generation (`9aba26a`) | A3 (`f68f12a`) |
|---|---|---|
| Intermediate explicit type | `ReportDefinitionCollectionBuilder report = new(` with vertical arguments (assertion fails) | inline `new(sourceDocument, outputPath, enabled)` |
| Compact control-flow return | `return new(` with vertical arguments (output inspected) | inline `return new(null, null, null);` |

Earlier candidate shapes were rejected because they did not discriminate: a compact `return new(null, null, null)` with a long literal before it (A2 left it inline), and an `if` one-liner whose `Prepare(...)` call was wrapped by A2 but whose assertion was not the spec's return statement. The final shape reproduces the observed `ToolInstallationScope` defect. A2 emitted a blank line before the return in an intermediate probe, but A3 emits that blank line too, so it is not a distinguishing feature and was not asserted.

**Focused verification run.** Documented command `eng/autoformat/validate.ps1` (Release build of the Autoformat CLI, then the focused Autoformat test project) at `f68f12a`: **57 / 57 passed**, including the modified fixture. The fixture alone was also run under A3 (`1 / 1`) before and after the final assertion shape.

**Outcome of the verification.** No regression in the production A3 pipeline was revealed. The fixture reproduces the observed defect class and A3 resolves both cases; A2 fails them. No production defect is returned for review from this round.

**Not claimed.** Experimental regeneration (CORR-07), owner review (REVIEW-01) and the completion note (DOC-01) remain outstanding. The three pre-existing Hygiene CLI failures on `da07279` are unchanged and out of scope.
