# Execution Obligation Ledger — M0046-biome-project-exclusions

**Milestone:** docs/milestones/M0046-biome-project-exclusions.md
**Updated:** 2026-12-07 (A1 planner amendment)

**Current status:** A1 ready — correction pending; prior implementation evidence retained.

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Explicitly adopt or update the canonical Biome policy while preserving consumer-owned root file exclusions in current Biome 2.x configurations; reject unsupported or ambiguous scope changes without writes. | reopened | A1: owner removes v1 migration; current-only adoption/refusal correction required. Historical evidence: `init --biome` repairs in place and preserves root `!`/`!!` negatives byte-stable in order; legacy Biome 1.x migrated via the installed exact Biome in a scratch copy and exclusions preserved (native test `NativeLegacyMigrationPreservesTheObservedRootExclusionsAndIsStableOnReinit`, 12 negatives). A 15-case refusal table (duplicate/malformed JSON, `biome.jsonc`, `extends`, `overrides`, per-feature includes, ignore-file/scanner selection, non-canonical positive scope, invalid negatives) is verified with no writes. Deterministic tests in `BiomeExclusionTests`. |
| AC-02 | Respect project exclusions before Biome preflight, batching and ownership calculation for implicit, directory and explicit selection, without parsing managed source languages or adding a redundant native analysis pass. | done | A1: accepted path-only selection evidence retained; no matcher change authorized. Historical evidence: Selection applies the compiled exclusions before size preflight, batching and ownership. Implicit/directory runs skip excluded candidates with one aggregate notice; explicit excluded paths are skipped with a per-file notice. Excluded files are read-only ledger context. Excluded oversized bundle (3,354,926 bytes) is never preflighted; an eligible oversized source still fails. |
| AC-03 | Preserve the existing shared execution, source guards, native completion verification and truthful counts/rules/metrics, including excluded-only and mixed-language runs. | reopened | A1: retain excluded context with zero eligible Biome targets, add mixed regression. Historical evidence: Shared coordinator unchanged in ordering; excluded-only folder/file runs execute zero phases; Git-hidden mutation of an excluded context file is caught (`changed context import 'gen/x.ts'`, ledger wording). Native exact-count verification unchanged. |
| AC-04 | Demonstrate the correction against real Biome 2.6.10 and the generated-bundle regression, with contrasting eligible oversized and normal source cases. | done | A1: prior actual native regression accepted; no native rerun authorized, narrow permanent parity loop and defer validation performance investigation. Historical evidence: Real Biome 2.6.10 on Windows x64 via the committed fixture (`AUTOFORMAT_BIOME_FIXTURE`). `NativeConsumerExclusionsSelectOnlyEligibleSourcesAndNeverTouchTheExcludedArtifacts`, `NativeOversizedEligibleSourceStillFailsWhileTheExcludedBundleIsNotPreflighted`, and `NativeProcessedSetAgreesWithTheExclusionMatcherForEverySupportedPatternShape` (25 patterns, parity against native `format --verbose`). |
| DOC-01 | Reconcile the direct product and agent-facing authority with the new configuration ownership, adoption and selection behavior; record final evidence and completion. | reopened | A1: planner owns reconciliation; target docs amended, final factual review pending. Historical evidence: Updated `README.md` (Biome section), `src/DotNetAiWorkbench.Autoformat.Cli/Skill/SKILL.md`, `docs/specs/REWRITES.md`, `docs/ARCHITECTURE.md`, `docs/ENGINEERING.md` (M0046 section), `docs/MILESTONES.md`. `eng/validate-readme.ps1` passed. |

**Final evidence**
- Autoformat aggregate with `AUTOFORMAT_BIOME_FIXTURE`: `eng/autoformat/validate.ps1` — 234 total, 234 passed, 0 failed, 0 skipped (12m 38s).
- Hygiene Unit (`eng/hygiene/validate.ps1 -Category Unit`): Core 108/108 passed, CLI 44/44 passed, exit 0.
- `eng/validate-readme.ps1`: passed.

**Deviations and limitations**
- Native eligibility-only enumeration is unavailable in Biome 2.6.10 (inspect output is a concrete syntax tree, with no bulk listing), so selection uses the specified path-only matcher. Parity with native formatting is verified over 25 pattern shapes; it is not a general proof.
- Supported exclusion subset is literal segments, `*` within one segment, and whole-segment `**`. Brace alternatives, character classes, `?`, backslashes, absolute paths, and embedded or consecutive `**` are refused with an actionable error rather than approximated.
- Legacy migration requires the exact installed Biome; it runs in a scratch copy and never on the consumer file directly.
- arm64 was not executed; only the Windows x64 native path was verified.
- The Hygiene Unit Core count is 108 in this run; an earlier M0042 record cited 110. The count is reported as measured here, not reconciled to that older figure.

## A1 — Planner correction and validation authorization

Reviewed `de6d4cafe57f26dd85a05b0044f91530e5b2db2e`: real native generated-bundle and path-only matcher evidence accepted; no v1 compatibility required. AC-01 narrowed with owner approval, AC-03 reopened for zero-Biome-target context loss and combined regression, DOC-01 reopened for planner reconciliation. AC-02/04 prior evidence retained; later parity test reduction does not change matcher. Original aggregate 234/234 and Hygiene Unit 152 are pre-A1 only. Owner explicitly forbids lengthy validation; A1 sets a total 180 s focused build/test budget and excludes the full aggregate, Hygiene Unit and all native fixture reruns. 710 s dominant test diagnosis and broader performance work deferred to the immediate next milestone. No new runtime evidence by planner. Do not represent a timed-out or omitted check as passed. Planner will review remaining acceptance.
