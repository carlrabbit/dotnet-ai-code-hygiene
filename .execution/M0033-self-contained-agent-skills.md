# Execution Obligation Ledger — M0033: Self-Contained Agent Skills

**Milestone:** `docs/milestones/M0033-self-contained-agent-skills.md`  
**Status:** implementation complete; awaiting review  
**Scope:** portable bundled skills + show/sync for Autoformat, transitional Hygiene and AgentTrace. The **guide 1.1.1 snapshot/pin upgrade is completed by planning** and is not an implementer obligation.

## Material obligations

| ID | Outcome to account for | Status | Brief implementation result / blocker |
|---|---|---|---|
| CLI-01 | Three tools expose common skill show/sync command surfaces, help and parsing without altering existing CLI behavior | done | `skill` group with `show` and `sync --target <root> [--force]` registered on each root (`Program.cs` of each CLI). Existing root/subcommand routing preserved: Autoformat `--version` prints 0.1.0 and skill dispatch precedes its positional default; Hygiene `RootHelpListsAllReservedCommands` passes; AgentTrace suite (12) passes. |
| CONTENT-01 | One checked-in canonical embedded portable SKILL.md per tool with valid distinct frontmatter and truthful app-specific guidance | done | `src/<tool>/Skill/SKILL.md` embedded as `dotnet-autoformat.SKILL.md`, `dotnet-hygiene.SKILL.md`, `agenttrace.SKILL.md`. Names `dotnet-autoformat`, `dotnet-hygiene`, `dotnet-agenttrace`. Frontmatter validated at load time and in tests. |
| SHOW-01 | Byte-exact stdout skill content from any working directory including outside Git, with no side effects | done | `skill show` output is byte-identical to each canonical file from a non-repository directory (CLI test, and manual run of all three DLLs). Working directory stays empty afterwards. |
| SYNC-01 | Explicit relative/absolute skills-root targets install correct named directories and preserve other skills | done | Relative `.agents/skills` and absolute roots tested; three skills coexist in one root; sibling bytes and mtimes unchanged on update. |
| UPDATE-01 | Fingerprint ownership, idempotent no-op, managed content update, local modification/unowned conflict and explicit scoped force | done | `.workbench-skill.json` (schemaVersion, owner, skill, skillSha256). Repeat sync is `unchanged` with unchanged mtime; owned unmodified content is `updated`; byte-identical unowned content is `adopted`; locally edited or unowned content exits 3 with no write; `--force` replaces only `SKILL.md` and the manifest in that skill directory. |
| SAFE-01 | Reject invalid/colliding/redirected destinations safely; stage replacements and never alter unrelated files or implicit global targets | done | Invalid/empty target, target that is a file, skill path that is a file: exit 2, no change. Junction and symbolic-link redirection at the skill directory and at `SKILL.md`: exit 3, linked destination untouched (both exercised on this Windows host). Writes go to deterministic staging names and then replace; interrupted staging leftovers are recovered only for the tool's own names. No `--target` default and no global location. |
| PACKAGE-01 | Each tool owns embedded skill bytes without source-tree dependency, preserving tool identities; one local packed execution confirms behavior | done | `dotnet pack` of `DotNetAiWorkbench.AgentTrace.Cli` produced `DotNetAiWorkbench.AgentTrace.Tool.0.1.0.nupkg` (no package identity change, no new dependency). Installed from a scratch feed to a separate tool path; the `agenttrace.exe` shim's `skill show` matched the canonical bytes, `skill sync` created then reported `unchanged` from an unrelated directory. Built DLL checks cover the other two tools. |
| INTEGRATION-01 | Existing Autoformat, Hygiene and AgentTrace routing/state remain unaffected; skill commands do not execute product work | done | `skill` commands never construct `TraceService`, Autoformat `RewriteEngine`/policy or Hygiene engine. CLI test runs `show`/`sync` for all three tools in a dirty Git repository: `git status` shows only `.agents/skills/` additions, the dirty file is untouched, and no `.editorconfig`, `.hygiene` or `.agenttrace` is created. Focused existing suites pass: Autoformat `validate.ps1` (35/35), AgentTrace (12/12), Hygiene root-help contract (1/1). |
| DOC-01 | Product usage/help/architecture/engineering documents match the skill interface, target root semantics and no-registry distribution | done | `README.md` (Self-Contained Agent Skills), `docs/ARCHITECTURE.md` (Agent skill distribution), `docs/ENGINEERING.md` (workbench monorepo validation note), `docs/specs/AGENT-HELP.md`, command `--help` text for `skill`, `show`, `sync`, `--target`, `--force`. |
| TEST-01 | Focused deterministic/CLI tests for resource parity, frontmatter, sync safety/update, no product side effects and packaged boundary | done | `tests/DotNetAiWorkbench.AgentSkills.Tests`: 13/13 pass (frontmatter, idempotence, adoption, conflict/force scope, invalid targets, junction and symlink redirection, staging leftovers, CLI show parity and purity, relative/absolute sync, coexistence, Git non-mutation, help/routing). Packaged-boundary evidence is the manual disposable pack/install check recorded under PACKAGE-01. |

## Implementation progress / resume context

- Shared mechanism: `src/DotNetAiWorkbench.AgentSkills/` (`.projitems` shared-source project imported by the three CLI projects; no new package reference). Files: `AgentSkillDefinition`, `AgentSkillException` (exit codes 2 invalid target, 3 conflict or unsafe), `AgentSkillFiles` (redirection checks and atomic staged writes), `AgentSkillManifest` (ownership record), `AgentSkillSync` (decision table), `AgentSkillCommand` (System.CommandLine wiring).
- Canonical skills: `src/DotNetAiWorkbench.Autoformat.Cli/Skill/SKILL.md`, `src/DotNetAiCodeHygiene.Cli/Skill/SKILL.md`, `src/DotNetAiWorkbench.AgentTrace.Cli/Skill/SKILL.md`.
- Solution: `DotNetAiWorkbench.slnx` includes `tests/DotNetAiWorkbench.AgentSkills.Tests`.
- Not run, deliberately: full Hygiene CLI suite (only its root-help test), full `eng/validate.ps1`, release/consumer validators, and installed-package checks for Autoformat and Hygiene. These fall under the deferred release qualification named in the milestone.

## Amendments

None. When a future planning correction changes material obligation meaning, preserve IDs where appropriate, record traceable replacements/superseded entries and use `reopened` for newly invalidated implementation evidence under 1.1.1. Do not silently drop obligations.

## Completion accounting

All ten effective obligations are reconciled as done with the observed outcomes above. No blocker remains for the milestone's focused acceptance scope. Release-only checks (installed-consumer matrix for all three packages, registry publication, historical upgrade behavior, platforms beyond documented Windows 11) remain deferred as the milestone states. This is a material-outcomes ledger, not a proof registry, per-obligation test matrix or aggregate release gate.
