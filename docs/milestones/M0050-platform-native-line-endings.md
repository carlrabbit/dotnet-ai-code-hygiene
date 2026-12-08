# Milestone — Platform-native line endings

**ID:** M0050-platform-native-line-endings
**State:** ready
**Type:** migration
**Planning baseline:** main `a3a152ed517178593fddf66fb7a2bf2986211019`; pinned Guide 1.3.0, base + cli-tool, Windows 11 executor.

## Implementation responsibility

You own delivery of this milestone as a whole. It contains the condensed results of planning: product intent, project knowledge, design rationale, findings, assumptions and expected outcomes. Think independently, investigate, experiment and adapt technical details within the owner-approved scope. You are the detached implementer, not the planner or product owner; do not seek a live planner session or load planning-only guide metadata. Continue independent obligations through difficulties; escalate only a genuine missing prerequisite or consequential product decision. Keep the seeded ledger current. Do not merge, publish, deploy, alter persistent host configuration or modify actual consumer repositories.

## Goal and target capability

All workbench tools must write ordinary text using platform-native line endings. Git stores LF; Windows working trees use CRLF, Linux/macOS LF. The owner explicitly requires failure during initialization or checking when the policy is violated, including after an update. Prevent oscillation between Git, SDK/Roslyn, custom C#/Razor writers and Biome. This is a narrow correction, not a new linting capability.

## Architecture and invariants

- Repository root .gitattributes uses `* text=auto`, without a blanket `eol=lf` (there is no root .gitattributes on the planning baseline). Windows effective `core.autocrlf=true`; Unix effective settings must not force CRLF. Git index ordinary text uses LF. No implicit modification of global or repository Git configuration by the tool. A missing terminal newline or a file without line breaks is not an EOL violation.
- Set both `formatter.lineEnding` and `yaml.formatter.lineEnding` in the embedded Biome template to `auto`. Confirm the pinned Biome version accepts these settings with a real small disposable fixture. Seed files must themselves be native on creation; currently AutoformatPolicy.SeedText hardcodes LF and BiomePolicy emits the resource text. Use Environment.NewLine or equivalent native construction for ordinary text output. For EditorConfig, avoid a platform-fixed end_of_line in the portable seed; configure native formatting at the invocation/writer boundary as needed. Ensure C#, Razor and Biome cooperate without normalizing unrelated files or changing formatting scope. Preserve encodings/BOM behavior, protected content and established mutation safety; do not change bytes inside semantic literal data merely to satisfy text output policy. Inspect active AgentTrace/AgentSkills writers as well; ordinary generated text follows the invariant, but explicitly specified machine formats and binary data retain their existing contract. Do not reactivate dormant Hygiene.
- M0049 project ownership remains: existing .editorconfig, biome.json and biome.jsonc are not overwritten or merged, and native selection remains native. Do not introduce a custom EditorConfig or Biome effective-configuration interpreter, structural equality test, allowlist or generic policy framework. Document the required auto setting for existing Biome configs, including language overrides; do not claim the Git preflight validates all native formatter settings. Existing explicit contradictory configuration that would emit non-native output must be corrected by the operator; use existing native capabilities to ensure outputs are native, not a new config engine. If a material conflict cannot be resolved without additional product policy, report it.
- Reuse AutoformatGit.Git and Git's `git ls-files --eol -z` for one read-only repository inspection per invocation, plus effective Git config lookup. Reject incompatible effective Windows autocrlf, explicit contradictory Git EOL attributes on ordinary tracked text, non-LF index text, and non-native or mixed working-tree ordinary text. No custom recursive file scanner, no byte-by-byte second inspection of the entire repository. Handle Git's no-line-ending, binary, absent/deleted and non-regular entries without false positives. Intentionally non-native test fixtures must be explicitly classified as fixture data (e.g. Git -text where applicable), not silently exempted by broad directory or extension heuristics. Keep diagnostics short and actionable, with representative offending paths and expected/actual state. Use existing failure/exit convention and metrics observation. No automatic checkout, renormalization, config fix, or staging.
- Apply the same narrow preflight before source/config writes in both init modes and standalone format/normalize (including default normalize). Preserve existing no-overwrite, clean-checkpoint, native selection and language dispatch behavior. Do not introduce any new post-format product validation framework, additional per-file gates, whole-repository formatter conformity checks or new commands. Existing init supports non-Git directories: preserve that seed behavior; explicitly document that Git validation only applies in a Git repository. Do not add a check subcommand: inspection of current Autoformat.Cli/Program.cs confirms only init, format, normalize and skill/version-related paths; the earlier assumption that check existed was incorrect. Post-update read-only consumer verification uses init (and init --biome if adopted) with existing config; do not present init as a general source-format check. eng/status.ps1 remains installation-health reporting only.
- Existing native policy on Linux/macOS is a design target; current configured executor is Windows only. No new platform provisioning or CI mandate.

## Scope and exclusions

In scope: active workbench ordinary text generation, portable Git policy, Autoformat seeds and narrow Git preflight, focused regression coverage, documentation. Out of scope: new commands, broad product validation, independent linting or custom config parsers, new deployment machinery, automatic migration of consumer files or machine configuration, dormant Hygiene development, unrelated formatter changes.

## Acceptance and material obligations

- **AC-01:** Root Git attributes and portable Autoformat seeds implement the stated policy, including both Biome lineEnding values and native seed bytes. No existing consumer configuration overwritten.
- **AC-02:** Active workbench ordinary text writers emit native line endings; C#/Razor/SDK/Biome formatting does not introduce foreign or mixed line endings in ordinary selected source. Existing semantic literal, binary, explicit machine-format and protected-content contracts remain intact.
- **AC-03:** Existing Autoformat init (both modes) and format/normalize fail before mutation on the narrowly defined Git policy violations, with actionable diagnostics and existing exit conventions. Valid Git repositories and legitimate binary/fixture/no-newline cases pass. Non-Git seed initialization remains supported. No new validation command or native-config interpretation.
- **DOC-01:** Promote native EOL policy into engineering/project guidance for all future tools, reconcile relevant Autoformat specs/help/skill and setup/update documentation. Explain manual migration for existing consumers (effective Git settings, attributes, existing Biome overrides, safe clean checkout or fresh clone, intentional fixture exceptions), and post-update init verification. Do not prescribe destructive reset or silently change persistent settings.

## Execution obligation ledger

**Ledger:** .execution/M0050-platform-native-line-endings.md. Keep all four obligations current.

## Validation

Use focused authoritative eng/autoformat/validate.ps1 selections (-Help, -Project, -Class, -Method) for changed seed/writer and preflight tests; use eng/agenttrace/validate.ps1 or eng/agentskills/validate.ps1 focused selections only when their implementation changes. No raw dotnet test. Reuse one disposable real Git fixture for contrasts: native checkout versus deliberately wrong/mixed working-tree text, incompatible effective autocrlf/attributes, LF index versus explicitly non-text fixture, binary and no-newline files; assert nonzero and no source/config mutation for refusal, and success for valid setup. Use disposable repository-local Git configuration only. Exercise a small real selected-source formatter fixture with pinned local Biome 2.6.10 and installed SDK where relevant; inspect output bytes independently, including C#/Razor and YAML where applicable, and ensure unrelated paths unchanged. Reuse existing interop fixtures; no repeated expensive end-to-end gates or new performance thresholds. Check workbench diff whitespace via eng/check-diff-whitespace.ps1. Do not require unrelated complete aggregate or deployment qualification.

**Feasibility:** Checked repository sources: AutoformatGit already observes Git processes, coordinator has pre-mutation lifecycle, AutoformatPolicy and BiomePolicy have non-overwriting seed paths, canonical Biome has two fixed LF settings; eng/status.ps1 reports installation identity and PATH, not consumer policy. Documented executor Windows 11/.NET 11/PowerShell/Git, existing focused test scripts and project-local Biome dependency. Actual available installed SDK/Biome versions are routine local preflights; restore established dependencies in disposable fixtures only. Linux execution is not assumed available; use platform-independent tests of expected values where economical and disclose unexecuted Unix integration. No release gate added.

## Operational instructions

Follow AGENTS.md and existing engineering commands. Use the existing AgentTrace skill/session workflow if applicable to the execution environment; trace session entry and exit, keep command events paired, record factual evidence in ledger. No new tracing infrastructure. Commit implementation to this planning PR branch for independent review; do not merge.

## Completion note

Pending implementation.
