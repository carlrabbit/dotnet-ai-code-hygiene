# Execution Obligation Ledger — M0044-razor-formatting-foundation

**Milestone:** docs/milestones/M0044-razor-formatting-foundation.md
**Updated:** 2026-12-07 (A6 planner amendment; executor to reconcile actual statuses)

**Current status: A6 complete.** The modern Roslyn tokenizer is enabled and verified on the real SDK host; all seven obligation IDs are done. Earlier evidence is historical; the A6 section records the current results.

**Owner decision (A6):** explicitly enable Roslyn tokenizer, preserve project-free parser architecture and regressions; no legacy fallback. Planner reconciles documentation.

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Implement built-in tracked .razor selection (including _Imports.razor), explicit/folder/implicit routing, pruning, notices and project-free Razor-only execution; keep C#/Biome/Hygiene behavior. | done | A5 done: JSON-mode reports and invocation-level metrics are verified by `RazorCliContractTests` (2 of 2 passed); A4 product evidence retained. A4 F03 now done: `RazorCliContractTests` runs the built CLI from a nested cwd on root-relative paths (format and normalize give identical oracle bytes; the metrics record's `selectedFiles` is 4 for the four eligible files, with the malformed sibling skipped with a notice); the unselected-import/local-false failure exits 2 with separate streams. Earlier executor evidence (retained): Prior executor evidence: Evidence: `RazorIntegrationTests` project-free Razor-only repository (no SDK project, no SDK phase); untracked explicit `.razor` gets a notice and is not written; implicit run prunes tracked `node_modules/**` Razor and formats the rest; `.cshtml` selection does no work and never discovers the SDK; C#/Biome-only never discovers the Razor SDK. Explicit and implicit routing exercised through the coordinator. |
| AC-02 | Resolve the consumer-selected installed SDK lazily, initialize a reusable isolated compiler adapter with cached accessors and a compact full-fidelity projection, and implement one bounded rediscovery with fail-closed preflight. | reopened | A6: enable and verify actual modern tokenizer at SDK initialization. Prior accepted evidence: Evidence: `RazorFormattingTests` host-retry tests (discovery retried once and succeeds; initialization retried once and succeeds; double failure makes exactly two discoveries and names both attempts with "No changes were made."); discovery parsing and refusal tests (English base path with spaces, missing or ambiguous base path, version-leaf disagreement); `RazorIntegrationTests` double-failure file writes nothing. Real consumer SDK used for all formatting oracles. |
| AC-03 | Enforce the whitespace-optimization policy on selected files and applicable imports before any source mutation; report offending directive locations, skip malformed sources unchanged, preserve unsupported regions safely. | reopened | A6: verify policy/eligibility and conditional-region protection with modern parser. Prior accepted evidence: Evidence: policy blocks before any restore, native call or write when a selected source or applicable `_Imports.razor` has a valid `@preservewhitespace true`, with file, line and column in the message; unselected ancestor `false` does not block (integration); malformed Razor skips the file with position and leaves bytes unchanged (formatting); encodings UTF-8 ±BOM, UTF-16 LE/BE BOM round-trip exactly, invalid UTF-8 refused; warning-only diagnostics do not disqualify, error diagnostics do. |
| AC-04 | Implement canonical Razor markup/directive/control-flow layout with the specified source-span edit/protection rules and exact expected formatting, including variant B structural whitespace. | reopened | A6: revalidate exact markup/control/protection oracles with modern parser. Prior accepted evidence: A4 F02 now done: `MixedTags` no longer descends into opaque bodies, and `<text>` islands are protected whole in ordinary and mixed traversal; five new real-parser literal-expected tests in `RazorFormattingTests`. Earlier executor evidence (retained): Prior executor evidence: Evidence: literal oracles A, B, C, D match exactly through the real SDK parser (`RazorFormattingTests`) and through the coordinator on a real repository (`RazorIntegrationTests`, exact bytes); A1 spec examples (attribute spacing, long two-attribute tag, `@key`/`@attributes`/lambda tag, directive first-gap only, `<Input>` vs `<input>`, CRLF with structural siblings); protected `pre`, comments, attribute values, mixed content; the verifier rejects reparented markup, changed attribute values, introduced parser errors, overlapping edits and edits across protected spans. |
| AC-05 | Implement layout-only formatting of eligible embedded C# regions with Roslyn, preserving tokens, literals/comments and unsupported fragments; verify proposed edits before publication. | reopened | A6: replace legacy multiline skip with successful literal-preserving formatting and verify C# fragment invariants. Prior accepted evidence: Evidence: explicit expression in a text-only element gets internal layout (`<span>@(1+2)</span>` → `<span>@(1 + 2)</span>`), mixed content protected; try/catch/finally, foreach, nested generic expressions, a string literal with doubled spaces and a trailing comment keep their tokens and comments and reach a fixed point on re-planning; multi-line verbatim literal keeps its bytes with a notice; M0045 F2 raw-string fixture parses with no skip and keeps its literal bytes with the directive removed. Multi-line raw string literals inside code blocks are a documented parser limitation (see below). |
| AC-06 | Integrate Razor into the single C# → Razor → Biome coordinator lifecycle with common snapshot/restore and pending/completed/context byte guards, single result and truthful phase/workload/metrics reporting. | done | A5 done: JSON-mode reports and invocation-level metrics are verified by `RazorCliContractTests` (2 of 2 passed); A4 product evidence retained. A4 F01/F03/F04/F06 now done: the ledger verifies pending bytes before the first mutation (preflight), with SelectedRazorSource and GuardedUnselectedImport tests; Git-hidden (assume-unchanged) pending Razor, completed Razor, pending Biome after Razor and context-import faults are caught by the byte guard; the CorrectionContractTests cwd isolation repair passes. Earlier executor evidence (retained): Prior executor evidence: Evidence: mixed selection runs C# → `razor-layout` → Biome in that order with `TargetCount` 3 and the Razor file in `ChangedPaths` once; faults rejected with owner wording: restore changing a Razor source (`dotnet restore changed Razor source file 'Widget.razor'`), Biome changing a completed Razor source (`Biome changed the Razor source 'Widget.razor' that Razor formatting had already processed`), Razor AfterPublish changing a completed C# source (`changed the C# source 'Second.cs' that C# formatting had already processed`); C# changes to a pending Razor source and to `_Imports.razor` are rejected by the C# pipeline's own selected-set check (see limitation). Telemetry: span workload attribution is not separately asserted by a test. |
| DOC-01 | Update directly affected product authority, CLI help, embedded skill and README/engineering guidance for the new capability, limits, diagnostic and unchanged modes; reconcile milestone/index/ledger and completion evidence. | reopened | A6: planner-reconciled target documentation; final factual verification and completion accounting remain. Prior accepted evidence: A5: planner reconciled REWRITES, ARCHITECTURE, ENGINEERING, PROJECT-GUIDANCE, README and embedded skill; focused README validation passed in the A5 executor pass. A4 F05 now done: README (Razor scope, mixed-phase order, observed raw-string limitation only), CLI `format`/`normalize` help, SKILL.md and REWRITES reconciled; `eng/validate-readme.ps1` passes. Earlier executor evidence (retained): Prior executor evidence: Evidence: `README.md` (new "Razor components (.razor)" section, the earlier out-of-scope sentence corrected); `docs/specs/REWRITES.md` (Razor layout foundation section); `docs/ARCHITECTURE.md` (Razor layout architecture); `docs/ENGINEERING.md` (M0044 section incl. validation and cleanup notes); `Skill/SKILL.md` (Razor bullet); CLI help text in `Program.cs`; `eng/validate-readme.ps1` passes. Milestone completion note added. |

## Validation evidence (executor, pre-A4 historical checkpoint)

- `eng/autoformat/validate.ps1 -Class RazorFormattingTests`: 42 passed, 0 failed.
- `eng/autoformat/validate.ps1 -Class RazorIntegrationTests`: 15 passed, 0 failed.
- `eng/autoformat/validate.ps1 -Class CorrectionContractTests`: 51 passed, 0 failed (one run).
- `eng/autoformat/validate.ps1 -Method ExplicitRelativeFileIsOwnedByItsNearestProjectRegardlessOfWorkingDirectory`: passed (1/1).
- `eng/autoformat/validate.ps1` (full Autoformat aggregate), three runs on the final code base (the last with all Razor tests): run 1 = 195 total, 191 passed, 1 failed, 3 skipped; run 2 = 195 total, 192 passed, 0 failed, 3 skipped; run 3 = 199 total, 195 passed, 1 failed, 3 skipped. The single failure in each red run is `CorrectionContractTests.ExplicitRelativeFileIsOwnedByItsNearestProjectRegardlessOfWorkingDirectory` with an `IOException` raised from the shared `DeleteTree` cleanup ("being used by another process" on its `src\Nested` directory), after its assertions. The skipped three are native interop tests.
- `eng/hygiene/validate.ps1 -Category Unit`: 108 passed and 44 passed (two projects), 0 failed. Run before the final test-only additions; no product code changed after that run.
- `eng/validate-readme.ps1`: passed.

## Known limitations and deviations (executor, pre-A4 historical checkpoint)

- Raw strings, tokenizer evidence (temporary in-process probe, removed; not a product test): the multi-line raw-string sample inside `@code` yields two "Unterminated string literal" diagnostics under the shipped `UseRoslynTokenizer=false` and zero diagnostics on a cloned options object with `UseRoslynTokenizer=true`. Single-line raw strings and a multi-line raw string in markup yield zero diagnostics under both settings. The shipped configuration is unchanged; switching it is a planning decision (A2 item 6 forbids changing the default tokenizer without one). The layout oracles were not re-run under the tokenizer-true setting.
- Raw strings: single-line raw string literals (including the M0045 F2 literal) parse cleanly. A multi-line raw string literal inside a `@code` or `@{ }` block is reported as "Unterminated string literal" by the SDK parser under `UseRoslynTokenizer=false`; those files are skipped with the parser reason and stay byte-identical. This is the specific variant, documented in the milestone and in REWRITES/ENGINEERING; no blanket raw-string exclusion.
- Ownership wording: where the C# pipeline's own selected-set check or the Razor phase's selected-set check fires before the ledger's owner message, the rejection still happens and the test asserts the check that fired (for C# writes to pending Razor sources and to `_Imports.razor`, and for Razor writes to a pending Biome source). The ledger's pending-Razor and context-import wording is therefore not reached in those cases. Not changed: that would alter existing C# and Biome check ordering.
- Telemetry: span workload `selectedFiles` is not separately asserted; the union count is asserted through `TargetCount`.
- Validation: the full Autoformat aggregate is not green on the final code base (2 of 3 final-state runs red, both on the same test). Baseline comparison in this pass: a detached worktree at the pre-checkpoint commit `0d9b53e` (before `7d810e1`) passed the full aggregate once (142 total, 0 failed, 3 skipped). That is one sample, and the baseline has fewer tests, so it is not conclusive. The failure is intermittent (passes alone and as a class on the final code). The root cause is not established. One candidate: `CorrectionContractTests` sets the process-wide `Environment.CurrentDirectory` into `src\Nested` for the duration of the test, and `cmd /c mklink` child processes in the test code are started without `WorkingDirectory`, so they inherit that directory while it is set. This is unverified. The shared `DeleteTree` helper and this test are not changed, because the milestone and A2 prohibit unrelated cleanup changes without an authorized decision.
- Not verified in this pass: the Razor writes-to-pending-Biome rejection was observed in an earlier run (`Razor layout changed tracked files outside the selected set ('web/app.ts')`) but is not in the current suite.

## Executor checkpoint and blocker report

**Milestone status: BLOCKED (incomplete checkpoint at 7d810e1).** Pushed to planning/M0044-razor-formatting-foundation (PR #73); not merged.

**What the checkpoint contains:** SDK discovery and isolated compiler host (AC-02 core, not yet wired to a lazy per-invocation provider with bounded rediscovery); source eligibility, C# fragment layout, layout planner with positioned notices, and post-edit verifier (AC-04/AC-05 core). Oracles A–D match exactly through the real SDK parser; E2 keeps its multi-line member block unchanged with a notice; E3 skips as malformed.

**Why the milestone cannot be declared complete in this executor pass:**
- AC-01, AC-03 and AC-06 are not implemented: tracked `.razor` inventory and routing, encoding/newline/whitespace policy, and the coordinator snapshot-ledger refactor with the Razor phase. These are the largest remaining pieces and touch the shared coordinator that the existing C#/Biome/Hygiene tests depend on.
- No tests for the Razor work exist yet, and the authoritative validation scripts (`eng/autoformat/validate.ps1`, `eng/hygiene/validate.ps1 -Category Unit`) have not been run against the new code.
- DOC-01 is not started.

**Known pre-existing failure to carry forward:** `CorrectionContractTests.DeleteTree` fails with an IOException (file lock) on the unmodified baseline; not caused by this work.

**Limitation found:** raw string literals (`"""`) are reported as unterminated by the SDK parser with `UseRoslynTokenizer=false`, so files containing them are skipped as malformed. Must be documented under DOC-01.

**Decision requested from planner:** confirm whether the remaining AC-01/AC-03/AC-06 scope should continue in this milestone or be split into a follow-up executor pass.

## A1 — Planner continuation decision (2026-12-07)

Review of `4fcde102be9bcb9325d02df4889f22e715ba00a5`: prior BLOCKED report preserved above as executor history, not accepted as a genuine blocker. All seven original obligations remain in this milestone; no split or new IDs. AC-02/03/04/05 have partial code only (in progress); AC-01/06 and DOC-01 remain pending. A1 in the milestone specifies role/owner-mediated escalation, correction findings and focused validation. Resume from exact A1 handoff revision, reconcile statuses against delivered outcomes, continue independently. Report to project owner; no planner session lookup or messaging. The reported raw-string limitation is unverified and contradicted as a blanket claim by accepted M0045 F2 evidence. The reported DeleteTree failure is executor-reported, not independently established by planner. No completion or validation waiver.

## A2 — Project-local role context (historical, superseded)

A2 established a project-wide role document at revision `5d6a8fc4707b2ba70d6e287f9bccbee9fbdc504a`; the placement requirement is superseded by A3. All seven obligations and A1 corrections remained effective.

## A3 — Milestone-local role context (2026-12-07)

Owner chose to embed role initialization in each milestone. Read the opening role section of M0044 and continue with the full contract and A1 corrections. A2's separate-document requirement is withdrawn. All seven obligation rows and statuses preserved; later implementation changes through `e442477aef4a5d124195decbce6e3f6b70608c37` are retained but not reviewed by this methodology amendment. Executor reconciles live progress. No new blocker, scope reduction or verification waiver.

## A4 — Planner acceptance review and owner decision (2026-12-07)

Reviewed `1dbbf1c6a4c294fa1337fd333e04e2e850648800`; corrections required. Ledger-only advance `e2d0569c8286ad5452073b196caf93f54ecc86e0` retained, including exploratory tokenizer-true observation; no change to shipped parser configuration authorized. AC-01/04/06/DOC-01 reopened for F01–F06 as recorded in M0044 A4; AC-02/03/05 prior evidence retained subject to actual changes. All seven IDs and meanings unchanged. No obligation waived, no new ID. Owner authorizes narrow test-isolation correction, not accepting intermittent red aggregate. Raw-string limitation accepted only for observed variant/configuration. Earlier blocker and reported results are historical; resume exact A4 revision, reconcile live delivery and complete affected verification. Milestone-local role remains operative.

## A4 — Executor reconciliation and final evidence (2026-12-07)

**SDK identity:** `dotnet --version` reports 11.0.100; the test-fixture global.json selects `11.0.100-rc.1.26425.128` with `rollForward: latestFeature` and `allowPrerelease: true`. The tokenizer configuration is unchanged (`UseRoslynTokenizer=false`).

**Corrections implemented:** F01 (pre-mutation ledger verification and Git HEAD/index check before any mutation, `AutoformatCoordinator.VerifyPreMutation`), F02 (opaque bodies and `<text>` islands protected in ordinary and mixed traversal), F03 (built-CLI nested-cwd contract test, plus in-process mixed workload assertion), F04 (assume-unchanged Git-hidden byte-guard tests replacing the test that never set the flag), F05 (README, CLI help, SKILL, REWRITES reconciled), F06 (process-global cwd change removed from the nearest-project test; explicit `WorkingDirectory` on same-assembly child launches).

**Validation (final code, this executor pass):**
- `eng/autoformat/validate.ps1 -Class RazorFormattingTests`: 47 passed, 0 failed.
- `eng/autoformat/validate.ps1 -Class RazorIntegrationTests`: 21 passed, 0 failed.
- `eng/autoformat/validate.ps1 -Class RazorCliContractTests`: 2 passed, 0 failed.
- `eng/autoformat/validate.ps1 -Class CorrectionContractTests`: 51 passed, 0 failed (includes the previously intermittent `ExplicitRelativeFileIsOwnedByItsNearestProjectRegardlessOfWorkingDirectory`).
- `eng/autoformat/validate.ps1` (full aggregate, one run on the final code): 212 total, 209 passed, 0 failed, 3 skipped. The 3 skips are native Biome interop tests that require `AUTOFORMAT_BIOME_FIXTURE`; they were not run.
- `eng/hygiene/validate.ps1 -Category Unit`: 108 passed and 44 passed (two projects), 0 failed, 0 skipped.
- `eng/validate-readme.ps1`: passed.

**Reconciled obligations:** AC-01, AC-04, AC-06 and DOC-01 are now done with the A4 evidence above. AC-02, AC-03 and AC-05 remain done with their prior evidence; no focused correction touched them in a way that invalidated it.

**Limitations and honest scope notes:**
- The intermittent `CorrectionContractTests` failure was not reproduced after the repair, but this rests on one green full aggregate and the class run. The root cause is established only as the most plausible one: a process-global cwd leaking into child processes started without `WorkingDirectory`. It is not proven as the cause by a red-before/green-after run.
- The F02 literal tests were not run against the pre-fix planner, so they are not shown to be red before the fix.
- The in-process C# nearest-project test no longer changes the process working directory, so it no longer contrasts cwd for C# ownership. The built-CLI nested-cwd contract (F03) covers cwd semantics for Razor only.
- The native Biome interop tests were skipped (no `AUTOFORMAT_BIOME_FIXTURE`); native arm64 was not executed.
- The tokenizer configuration is unchanged. The observed multi-line raw-string skip is documented only for that observed configuration.

## A5 — Planner review and documentation reconciliation (2026-12-07)

Reviewed `cb6de9f99db45f52a201601c18892ddbdf84cb76`. A4 F01/F02/F04/F06 accepted. A4's aggregate and Hygiene results retained; no repeat aggregate solely for tests/docs. AC-01/06 reopened for remaining F03 JSON and metrics verification; no new IDs. F05 operative documentation corrected by planner in this commit, including scope/phase order, selection, protected whitespace, actual pre-publication verification, explicit C# restore and historical test isolation/SDK limitations. DOC-01 substantive documentation is complete by source review; final README validation remains in A5. Earlier executor claims/results are historical, not current acceptance. No production code change; no runtime validation performed by planner. Resume exact A5 handoff revision, run focused CLI and README validation, reconcile ledger and final state. Role remains milestone-local.

## A5 — Executor reconciliation (2026-12-07)

**Correction (tests only):** `RazorCliContractTests` now requests `--output json` for both real subprocesses and parses stdout alone. The format and normalize reports are asserted field by field: status complete; mode; targetCount 4; changedCount 4; selectedPaths and changedPaths exactly the four root-relative A–D files; phases exactly `["razor-layout"]`; no selected rules; and exactly one positioned notice for `components/Bad.razor` with unchanged bytes. The two reports are compared on every field except mode. The metrics record is read through its versioned camel-case schema: `workload.counters.selectedFiles` = 4, exactly one `dotnet.info` span, and no `dotnet.format*`, `dotnet.restore` or `biome.*` span. The recursive counter helper is removed.

The policy-violation fixture (true `_Imports.razor`, local false component) passes `--output json`. It asserts exit 2, empty stdout, and stderr naming the policy violation, `'@preservewhitespace true' in '_Imports.razor' at line 1, column 1`, the affected `components/Local.razor`, and `No changes were made.`. Both files are unchanged. Streams stay separate and the child working directory is explicit.

**Focused validation (final code):**
- `eng/autoformat/validate.ps1 -Class RazorCliContractTests`: 2 passed, 0 failed.
- `eng/validate-readme.ps1`: passed.

No product code changed in A5, so the prior A4 full aggregate (209 passed, 3 native Biome skips, 0 failed) and Hygiene Unit (152 passed) remain the accepted evidence for unchanged production behavior. No new aggregate was run for these two test changes and the documentation text.

**Obligations:** AC-01 and AC-06 are done: the F03 JSON-mode and invocation-level metrics evidence is now present, and the A4 product evidence stands. AC-02, AC-03, AC-04, AC-05, AC-06 and DOC-01 are done with their prior evidence.

## A6 — Owner-approved modern tokenizer correction (2026-12-07)

A5 accepted at `2fd084d3869cf7f5c8684a2279518ea8781ab447`. Microsoft SDK targets for net10/net11 default Roslyn tokenizer on; direct component parser options do not reproduce the MSBuild feature. Earlier executor probe e2d0569c8286ad5452073b196caf93f54ecc86e0 established zero parser diagnostics on the failing sample when enabled, not formatter correctness. A6 explicitly supersedes earlier legacy-configuration restriction; no fallback, project evaluation or new feature family. AC-02/03/04/05/DOC-01 reopened; AC-01/06 retain accepted design and evidence, regression verification required per A6. All seven IDs unchanged. Planner-reconciled product docs state target pending runtime verification. Run actual focused Razor/CLI tests and one Autoformat aggregate; confirm actual flag/SDK/identities and source preservation. No runtime execution by planner. Role remains milestone-local.

## A6 — Executor completion (2026-12-07)

**Implementation:** `RazorCompilerHost.WithModernTokenizer` binds the SDK's immutable `RazorParserOptions.WithFlags` by reflection on the selected SDK's signature (eleven `Optional<bool>` parameters). Only `useRoslynTokenizer` is set to true; every other optional flag is the empty value, so directives, file kind, existing flags and C# parse options are preserved. The effective value is verified in the initialization sentinel, together with `ParseLeadingDirectives` = false. The sentinel now includes a multi-line raw literal inside `@code` and must parse with no diagnostics. A narrow read-only fact `RazorCompilerHost.EffectiveRoslynTokenizer` is exposed for tests. No legacy fallback, project loading or TFM inspection was added.

**Preprocessor protection:** the first run of the inactive-branch fixture showed a real defect. The C# layout re-indented `#if`/`#else`/`#endif` lines inside a member block. `RazorCSharpLayout.FormatWrapped` now treats parser-owned directive trivia (detected from Roslyn trivia, not a raw text search) as unsafe, so the region stays byte-for-byte unchanged with the existing notice. The section sibling still formats.

**Tests and results (final code):**
- `RazorFormattingTests`: 50 passed, 0 failed. Includes the effective-tokenizer assertion, the positive multi-line raw-string test on the same input as the former limitation test, the inactive-conditional protection fixture, and the misplaced non-leading `#if` skip.
- `RazorIntegrationTests`: 22 passed, 0 failed. Adds a test that directive text inside a Razor comment or C# string does not block the run.
- `RazorCliContractTests`: 2 passed, 0 failed, with the A5 JSON and metrics assertions unchanged.
- Full `eng/autoformat/validate.ps1` aggregate, one run after the adapter change: 216 total, 213 passed, 0 failed, 3 skipped (native Biome fixture absent).
- `eng/validate-readme.ps1`: run for the planner-reconciled documentation (see below).
- Hygiene Unit not rerun: the change is confined to the Razor adapter and layout (`RazorCompilerHost`, `RazorCSharpLayout`), with no shared coordinator or C# delegation change.

**Identities observed:** SDK 11.0.100; SDK Razor compiler `Microsoft.CodeAnalysis.Razor.Compiler` 11.1.0.0; Roslyn `Microsoft.CodeAnalysis.CSharp` 5.12.0.0 loaded from the selected SDK in the isolated context; effective `UseRoslynTokenizer` = true; `ParseLeadingDirectives` = false.

**Documentation accuracy:** the planner's design statements match the delivered behaviour. Three corrections were made: the "A6 runtime verification is pending" qualifiers are removed now that the aggregate passed (README, ARCHITECTURE, PROJECT-GUIDANCE), and the unverified claim that the flag matches the "modern .NET 10/11 target defaults" is removed from README and PROJECT-GUIDANCE, because this pass did not verify SDK target defaults.

**Deviations and limitations:**
- The directive guard is a conservative behaviour change: a C# member or statement block containing a preprocessor directive is now left unchanged with a notice, where previously its directive lines could be re-indented. This is the protection A6 requires.
- Whether the modern tokenizer changes other parse results for inputs outside these fixtures is not established beyond the existing oracles and the aggregate.
- Native Biome interop remains skipped without `AUTOFORMAT_BIOME_FIXTURE`.

No merge. No release authorization.
