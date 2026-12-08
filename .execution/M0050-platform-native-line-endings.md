# Execution Obligation Ledger — M0050-platform-native-line-endings

**Milestone:** docs/milestones/M0050-platform-native-line-endings.md
**Updated:** 2026-12-08 (implementation)

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Platform-native repository policy and Autoformat default seeds | done | Root `.gitattributes` `* text=auto` (no eol override, file created CRLF). `AutoformatPolicy.SeedText` and `BiomePolicy.CanonicalText` write native newlines; embedded `biome.json` sets `formatter.lineEnding` and `yaml.formatter.lineEnding` to `auto`. Real Biome 2.6.10 fixture: CRLF input stays CRLF, LF input written as platform CRLF, YAML CRLF kept. Existing consumer configuration is not overwritten (unchanged code path). Tests: `LineEndingPolicyTests.SeedAndBiomeTemplateUseNativeNewlinesAndAutoLineEnding`, `AutoformatPolicyTests`, `BiomeIntegrationTests.InitCreatesOnlyTheCanonicalRootPolicyAndIsByteStable`. |
| AC-02 | Native line endings from active workbench source/configuration writers | done | Writers reviewed: Autoformat seeds and Biome template (changed); C#/Razor layout keeps each file's existing newline (unchanged, verified by Razor oracle bytes and real SDK normalize smoke: CRLF only); Biome output CRLF (verified); AgentSkills canonical `SKILL.md` now native at embedded-resource load (`AgentSkillDefinition`, changed; installed SHA matches written bytes; AgentSkills validation 36/36). Retained by explicit machine-format contract: AgentSkills manifest JSON (documented LF), AgentTrace `export` JSON/JSONL and the JSONL trace store. AgentTrace text/markdown reports already use `Environment.NewLine`. ExecutionMetrics console summary left unchanged (stream diagnostic, not an ordinary text file writer). Source/binary/semantic literal contracts untouched. |
| AC-03 | Narrow fail-fast Git line-ending preflight in existing Autoformat entrypoints | done | `LineEndingPolicy.Require` (one `rev-parse --is-inside-work-tree` gate, effective `core.autocrlf`, one `git ls-files --eol -z`) wired into the coordinator after the zero-eligible shortcut (before snapshot, checkpoint, restore or write) and into CLI `init` and `init --biome` before any write. Refusal: ProductException, existing exit 2, no changes; diagnostics name counts and up to three paths with state. Non-Git and Git-invisible `.git` entries are not checked. Binary (`-text`), absent/deleted and no-line-break entries are not violations. Evidence: pure-evaluation tests on both platforms, real Git fixture refusals with snapshot-equal state, coordinator refusal with zero SDK phases, CLI smoke (format, normalize, init refused; fixed file accepted). |
| DOC-01 | Durable engineering policy and explicit consumer migration/post-update procedure | done | `docs/ENGINEERING.md` section 'Platform-native line endings (M0050)' with policy, exceptions, Biome auto, preflight scope and the manual consumer migration (no destructive reset). README Autoformat section, embedded `SKILL.md` command bullet and `docs/specs/REWRITES.md` M0050 record reconciled. `docs/PROJECT-GUIDANCE.md` owner decision was already present (planner-owned, unchanged). |

## Implementation evidence

- Working tree normalization before implementation: eight tracked source and planning files were LF in the Windows working tree (`git ls-files --eol`: `i/lf w/lf`). Each was deleted and re-checked-out (clean files, no local edits) so the working tree is native. No commit was needed for this.
- Autoformat full project (`eng/autoformat/validate.ps1`, no selection) on the planning baseline: 223 total, 218 passed, 5 skipped, 0 failed.
- Autoformat full project on the final implementation (`eng/autoformat/validate.ps1`, no selection): 240 total, 235 passed, 5 skipped (the same skips as the baseline), 0 failed. Includes 17 new M0050 tests in `LineEndingPolicyTests`.
- AgentSkills full project (`eng/agentskills/validate.ps1`): 36 total, 36 passed, 0 failed.
- `eng/check-diff-whitespace.ps1`: fails only on a pre-existing trailing space in `.guide/system/templates/prompts/special/plan-release-readiness.md` (planning-branch guide content, not changed here). No implementation file is flagged; the planner owns that guide text.
- Disposable Biome 2.6.10 fixture (`npm` exact install in scratch): `lineEnding: auto` accepted; output bytes inspected independently.
- Disposable end-to-end CLI smoke (Release build, scratch Git repo, `core.autocrlf=true`): `init` created native `.editorconfig` and `biome.json` with index LF and working CRLF; `normalize` changed C#, YAML, JSON and TypeScript sources with CRLF-only output and left `.gitignore`, `Fixture.csproj` and `.editorconfig` unchanged; a working-tree LF file made `format`, `normalize` and `init` refuse (exit 2, no changes); restoring the file to CRLF made `init` succeed.

## Consequential deviations and limitations

- Existing test fixtures set `core.autocrlf=false` and wrote LF text; on Windows that is now a policy violation. Git-backed fixtures use the native newline and the platform `core.autocrlf` (`NativeText`); content assertions read LF-normalized text, while byte and policy assertions compare native bytes. The Git-invisible-path, no-mutation and refusal tests were kept and are not weakened.
- The preflight uses one extra `git rev-parse --is-inside-work-tree` (repository detection) beyond the milestone's config and `ls-files --eol` inspection, so fake `.git` directories are not treated as repositories.
- The Autoformat CLI discovers a Git repository for every command (existing behaviour). `init` therefore still requires one; the core seed API still supports a non-Git root.
- Unix (Linux/macOS) behaviour is covered only by platform-independent evaluation tests; the Unix Git integration was not executed on this Windows executor.
- Hygiene is dormant; its C# delegation enters the same lifecycle and therefore the same preflight, but Hygiene tests were not run (not routine per M0049 A3).
- Consumer repositories are not migrated; consumers follow the ENGINEERING migration steps. Existing installed AgentSkills `SKILL.md` files will be updated once on the next sync because the canonical bytes changed.
- Not done: no merge, publish, deploy, persistent host configuration change, or consumer repository change.
