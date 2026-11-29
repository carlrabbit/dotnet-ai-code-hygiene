# M0034 Two-Repository Autoformat Experiments

## Status

**AWAITING HUMAN REVIEW.** Both experimental Draft PRs are published and unmerged. Milestone closure requires the project owner's review decision. Nothing here authorizes merging, repairing generated source or release qualification.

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
