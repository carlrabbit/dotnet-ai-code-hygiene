# Milestone — M0033: Self-Contained Agent Skills for Workbench CLIs

**ID:** M0033  
**State:** implementation complete; awaiting review  
**Type:** feature  
**Planning base:** `main` at `27c39e61a9c47f8c81d6b1839d12678fb1efd488`  
**Methodology:** repository-pinned **Agentic Project Guides 1.1.1**, tag `v1.1.1`, peeled upstream commit `29589dc860a57b077a619a52cfe33f9f933713b8`, fully vendored under `.guide/system/`; project `docs/PROJECT-GUIDANCE.md`

## Goal and target capability

Make **every existing .NET AI Workbench executable self-contained for its agent-facing instructions**, with no separately distributed skills or registries. Each tool includes one canonical portable Agent Skills `SKILL.md` and exposes the same content in two modes:

1. **`skill show`** — output the complete skill to stdout, without needing a repository or modifying files.
2. **`skill sync --target <skills-root> [--force]`** — create or safely update a skill directory under an explicitly chosen local target root.

Deliver one coherent capability for the **three current independent executables**, rather than separate human-scale slices:

| Current tool invocation | Embedded skill folder and required frontmatter `name` |
|---|---|
| `dotnet autoformat` (dotnet tool command `dotnet-autoformat`) | `dotnet-autoformat` |
| Transitional `dotnet hygiene` (tool command `dotnet-hygiene`) | `dotnet-hygiene` |
| `agenttrace` | `dotnet-agenttrace` |

This is one skill per current executable, **not a permanent requirement that executable and skill/workflow boundaries always coincide**.

## Architecture and invariants

### 1. Portable skill format and canonical ownership

- Adopt the current open **Agent Skills** directory/frontmatter contract instead of inventing a substitute: https://agentskills.io/specification . A skill consists of `<name>/SKILL.md` with YAML frontmatter containing a unique compliant lowercase/hyphenated `name` equal to its directory and a nonempty task-specific `description`, followed by useful Markdown instructions. Use the portable subset; do not make behavior require vendor-specific frontmatter extensions, hooks or invocation syntax.
- Each **application** owns its checked-in, human-editable canonical `SKILL.md` in its source tree, embedded as a reliable resource in its corresponding tool assembly/distribution. The exact same canonical bytes back both stdout and local sync: no duplicate templates, alternate agent-specific copies, GitHub skill repository or live download.
- **Scope the deliverable to a single file per skill.** No supporting scripts, auxiliary assets, broken relative links, unshipped references, skill bundles with multiple nested skills or generation of dynamically parameterized Markdown in M0033. Shared mechanisms may leave room for future bundles without building a plugin SDK now.
- The skill body should tell an agent **when and how** to use the executable, not duplicate its entire `--help`. It must be accurate to the current source, not a reconstruction of historical CLI behavior, and must avoid implied permissions or machine-global assumptions.
  - **Autoformat:** mutating `format` versus `normalize`, explicit path scope, clean Git checkpoint requirement, default mutation, SDK-style/whitespace behavior, safe reaction to failures, no removed `--check`/`--changed` or shadow-copy workflow.
  - **Transitional Hygiene:** current review/audit and available CLI/reporting behavior as actually implemented, and the difference between Hygiene semantic review and the independent Autoformat mutator. Do not invent removed tool flags or claim unattended project changes are safe.
  - **AgentTrace:** caller-chosen `--session` and optional actor, event-only `command start/end` (agent executes commands itself), same exact text at both boundaries, optional labels, full-command SHA-256 for correlation, hash-only `--sensitive` events with no command `--name`, lifecycle annotation semantics, reports/exports, JSONL/SQLite configuration, and qualified timing/privacy claims.
- The skill is instructional only: it does not confer authority to escape sandboxing, read secrets, mutate user repositories, install global packages, perform real consumer tests or send data elsewhere. No user-specific paths or secrets are embedded.

### 2. CLI command contract

Every tool adds the same `skill` command group and exactly these mandatory actions:

```powershell
dotnet autoformat skill show
dotnet autoformat skill sync --target .agents/skills

dotnet hygiene skill show
dotnet hygiene skill sync --target .claude/skills

agenttrace skill show
agenttrace skill sync --target .agents/skills
```

- **`show`** writes the complete **original SKILL.md UTF-8 bytes** (including frontmatter) to stdout. It must not depend on `.git`, working directory, adjacent source files, an agent runtime, network access, prior `sync` or application configuration. It is read-only and writes no progress/diagnostics into the skill stream. Errors use stderr and nonzero exit.
- **`sync`** requires `--target <skills-root>`, which denotes a containing directory for skills, **not** a particular skill directory. It supports explicit absolute paths and relative paths resolved against the process's working directory; no automatic agent detection, home-directory default or project-root guess. It creates `<target>/<skill-name>/SKILL.md` and its minimal ownership metadata.
- Supported target examples: `.agents/skills` for Codex and `.claude/skills` for Claude Code. These are **illustrations**, not runtime preferences or agent integrations. Both use the same skill content.
- A **current managed installation** is byte-for-byte unchanged on repeated sync (no rewriting/timestamp churn). An **older unmodified managed installation** is replaced with the current embedded content. A target containing locally edited content or a different/unowned skill **fails without overwriting anything** unless the caller explicitly supplies `--force`. An unowned but byte-identical skill may be adopted non-destructively.
- **`--force`** is available only on `sync` and overrides conflicts only within the tool's own named skill directory, never sibling skills or other files. It does not recursively delete unrelated content and does not silently treat an entire `--target` root as tool-owned. An unrelated unowned directory with the same skill name must not be destroyed simply because `--force` was supplied; preserve unrelated files. There is no separate install/update command.
- Ownership is established by a **small deterministic per-skill manifest** (e.g. `.workbench-skill.json`) recording a schema version, owning tool/skill ID and SHA-256 fingerprint of the installed `SKILL.md`. This is a local conflict-detection record, **not** an authorization token, plugin catalog, agent registry or new application configuration layer.
- Reject invalid/unwritable destinations, file/directory collisions and managed-path symlink/reparse-point redirection **without modifying unrelated targets**. Stage/replace only owned files and avoid leaving a truncated `SKILL.md` during interrupted writes; on restart, safely detect/reject or repair an inconsistent managed state rather than silently overwriting edits. No promise of cross-file filesystem transactions is required. Treat all non-disposable target writes as requiring the caller's explicit choice of `--target`.
- On success, `sync` reports a concise status such as `created`, `updated` or `unchanged`; conflicts and errors use a meaningful nonzero exit and explain the target without dumping unrelated files. Existing CLI argument parsing/help/default modes remain intact. **No application-specific work occurs on a `skill` invocation**—in particular Autoformat must not perform its default normalization or `init` policy changes, Hygiene must not run a review, and AgentTrace must not create a session or event/store.

### 3. Shared mechanics and packaging boundary

- Implement a **small shared .NET library/module** used by the three CLI projects for resource output, safe path handling, owned updates and manifest comparison. Three real consumers justify one shared mechanism. Tool-specific skill text and `System.CommandLine` command registration remain app-owned. Internal composition and file staging mechanics are the implementer's reversible decisions, provided the observable safety and equality contracts hold.
- The canonical `SKILL.md` is part of each executable's **standalone binary/package asset closure** (prefer embedded resource in its CLI assembly). `skill show` and `sync` must succeed when the assembly/package is run from a location that does **not** have the source tree or skill text files.
- Keep existing NuGet package identifiers, tool command names, target framework, supported platforms and shared-repository architecture unchanged. No new central host, invocation agent adapter, plugin framework or agent service.

### 4. Change-impact and protected behavior

**Intended changes:** add three app-owned `SKILL.md` resources, a shared implementation seam, `skill show/sync` parser registrations, focused tests and current usage/architecture docs.

**Permitted secondary changes:** new .NET shared-project/test project, solution references, embedded-resource declarations, help output and CLI usage docs; no backward compatibility for a nonexistent earlier `skill` command.

**Protected invariants:** Autoformat's clean Git checkpoint/source-safety rules and mutating default; Hygiene's review/profile/format delegation; AgentTrace's event-only, caller-keyed, sensitive SHA-256/label storage and chosen JSONL/SQLite backends; existing public tool/package identities and supported operating environment. Skill installation is a separate explicitly targeted filesystem action, **not** Autoformat normalization and does not require Autoformat's Git checkpoint.

**Interactions:** Autoformat currently has a positional `paths` default action; ensure `skill` dispatch does not parse as a source target. Existing `--output` flags must not corrupt raw `show` stdout. Hygiene and AgentTrace must not initialize their product state to serve skill content. Multiple skills installed in one root must coexist; updates to one cannot alter other skill folders.

**Exclusions:** registry or package publication; agent auto-detection, global user installation, vendor-specific plugins/hooks, skill execution scripts, multi-file/reference bundles, model prompting/effectiveness experiments, new data stores, CI pipelines, broad package consumers or upgrades to runtime/SDK.

## Acceptance and material obligations

- **CLI-01 — Shared command surface.** All three tools implement `skill show` and `skill sync --target [--force]` with consistent documented syntax, correct dispatch/help/errors, and all prior CLI entrypoints preserved.
- **CONTENT-01 — Three useful portable skills.** Exactly one canonical SKILL.md per app, valid Agent Skills frontmatter and unique correct names, with practical accurate use/safety instructions for current Autoformat, Hygiene and AgentTrace.
- **SHOW-01 — Pure output.** Each `skill show` writes only exact canonical Markdown bytes and has no observable filesystem/product/network side effects, including outside a Git repository.
- **SYNC-01 — Explicit materialization.** Each sync writes the exact embedded resource into its named directory under explicit relative/absolute skills-root targets, coexisting with other installed skills.
- **UPDATE-01 — Idempotence and ownership.** Current managed sync no-ops; older unmodified managed content updates; user modifications/unowned conflicts are rejected; `--force` is explicit and scoped; ownership metadata is deterministic.
- **SAFE-01 — Filesystem boundary safety.** Invalid targets, name collisions, symlinks/reparse redirects, interrupted updates and unrelated files are safely handled; no implicit global/repository mutation.
- **PACKAGE-01 — Self-contained distribution.** All three built CLIs carry their own skill bytes without a source-tree dependency or package identity change; one representative locally packed executable proves this boundary.
- **INTEGRATION-01 — Protected product behavior.** Existing Autoformat, Hygiene and AgentTrace operations remain available and their persistent/source state is not changed by skill commands.
- **DOC-01 — Product documentation and CLI help.** README, relevant architecture and engineering authority, and `--help` reflect exact show/sync semantics, paths, safe updates and intentional no-registry distribution.
- **TEST-01 — Focused verification.** A compact deterministic/CLI-process test suite demonstrates content parity/frontmatter, path behavior, update/conflict/force, side-effect protection, and one real local package-integrity check.

## Execution obligation ledger

Planner-seeded `.execution/M0033-self-contained-agent-skills.md` carries exactly these ten obligation IDs. It is a completeness inventory, not a test-by-ID matrix.

## Validation and executor feasibility

**Checked by planner:** `main` at the recorded base contains the three independent .NET 11 `System.CommandLine` 2.0.0 executables, per-tool NuGet pack settings, TUnit test projects and the root `DotNetAiWorkbench.slnx`. Current Autoformat default invocation mutates source and AgentTrace records events into its selected local store; a new `skill` command must dispatch before these paths. The old local guide snapshot matched upstream v1.0.0 byte-for-byte; this planning PR installs an unmodified exact upstream v1.1.1 snapshot and matching pin. Portable Agent Skills required fields and agent-local path examples were verified from their respective published documentation.

**Documented intended executor:** the repository's Windows 11 / .NET 11 SDK / PowerShell implementation workstation with local disposable Git fixtures and available .NET restore/build/test and `dotnet pack` commands, as described in `docs/ENGINEERING.md` and prior CLI milestones. **Not checked from this planning environment:** the implementer's currently installed SDK or permissions to a particular destination. Begin with `dotnet --info` and a disposable target-directory write preflight. If only a user-provided destination is unavailable, exercise the equivalent authorized disposable directory; if a required SDK/toolchain is missing, report a blocker instead of provisioning machine-wide software or downgrading acceptance. No CI, external registry, network service, admin access or agent installation is required.

**During implementation:** focused unit checks of resource/metadata consistency and ownership decisions; a few actual CLI-process tests for show/sync across tools using temporary directories; build affected projects. No processing of real consumer repositories or full Hygiene/Autoformat validation suite.

**At milestone completion:** favor these discriminating checks rather than a full combinatorial matrix:
1. Invoke all three built CLIs' `skill show` **outside Git**, compare exact bytes with their synced `SKILL.md` files, validate required `name`/`description` and accurate example command syntax. Confirm no trace store creation or Autoformat source/policy mutation.
2. Install all three into the **same disposable target root**; a second sync is a no-op. Simulate an older **unmodified** installed bundle and verify update. Modify one installed skill and verify default sync conflicts without modifying it or siblings; explicit force replaces only owned skill content. A collision with an unowned same-name skill also fails safely.
3. Verify relative and absolute roots, invalid-file destinations, and a symlink/reparse-point redirection case on Windows where authorized. The test target is always owned and disposable; do not run adversarial fixtures in actual user skill directories.
4. Verify one representative **local `dotnet pack` + disposable tool invocation** includes functional `skill show/sync` without adjacent source files. Built DLL/CLI checks cover the other two applications. This narrow package check is justified because self-contained compiled distribution is the feature, not as a general release test.
5. Spot-check existing command `--help` and routing for each tool, especially Autoformat default mutator and AgentTrace recording. No broad consumer-repository tests are needed.

**Plausible consequential mistakes:** `skill` accidentally entering Autoformat's default source-rewrite path; packing a reference to source files instead of embedded content; inconsistent Markdown between show and sync; incorrectly treating `--target` as the skill folder rather than its parent; overwriting locally edited/unowned files or siblings; following symlink/reparse redirects; stale usage in one skill; implicit global writes or network requirements. A passing build alone would not reveal these.

**Deferred to release:** installed-consumer matrix for all three packages, platform compatibility beyond documented Windows 11, historical published-package upgrade behavior, registry/feed publication and consumer-repository trials. Do not run unrelated full tool validators merely because the shared skill library touches three CLIs.

## Guide adoption, documentation, handoff and authorization

This planning PR performs the **straightforward direct guide upgrade** from v1.0.0 to v1.1.1 **as planning/metadata work**, separately from the M0033 product implementation. The complete unchanged upstream `v1.1.1` tree is vendored at `.guide/system/` and `.guide-profile.json` is synchronized with tag `v1.1.1`, the peeled commit and applied shared-profile versions. No customizations inside the vendored guide; no retrospective changes to completed milestones or empty planner-feedback file. The 1.1.0 migration's conditional revisit does not require rebuilding M0032, now merged in main.

Implementation authority: current `AGENTS.md`, `docs/PROJECT-GUIDANCE.md`, `docs/ARCHITECTURE.md`, `docs/ENGINEERING.md`, this milestone, current source and its seeded ledger. **Ordinary implementers do not re-upgrade the guide or depend on external guide reading.** Implementation updates relevant product documentation as needed; planning does **not** add source, skill assets, test code, build changes or CI.

Use a separate implementation branch based on the **exact accepted planning commit**, targeting the planning branch until merged or reconciled. The current planning PR is a handoff, not permission to merge/implement. Authorized execution and filesystem modifications are limited to the implementation worktree, built artifacts and owned disposable skill folders used for focused checks; no changes to real users' skill trees, installed agent configuration, shared drives, remote registries or production repositories without additional authorization.

## Completion note (implementer fills after delivery)

**Delivered.** `dotnet autoformat`, `dotnet hygiene` and `agenttrace` each expose `skill show` (exact embedded canonical `SKILL.md` bytes to stdout, read-only) and `skill sync --target <skills-root> [--force]` (explicit, ownership-checked creation or update of `<root>/<skill-name>/`). The canonical skills are `dotnet-autoformat`, `dotnet-hygiene` and `dotnet-agenttrace`. Shared mechanics live in `src/DotNetAiWorkbench.AgentSkills/`, imported as shared source so no package identity or dependency changes. Ownership is a per-skill `.workbench-skill.json` with a SHA-256 of the installed `SKILL.md`.

**Focused verification (this implementation):**
- `tests/DotNetAiWorkbench.AgentSkills.Tests`: 16 of 16 passed after the review corrections. Covers CRLF validation of all three real skills and of a CRLF frontmatter sample with exact-byte install, exclusive-lock refusal of unreadable `SKILL.md` and manifest with exit 3 and no change, frontmatter, idempotence, adoption, conflict and scoped `--force`, invalid and colliding targets, junction and symbolic-link redirection, staging recovery, CLI `show` byte parity from a non-repository directory, relative and absolute `sync`, coexistence of three skills, Git non-mutation in a dirty repository, and help/routing.
- Existing focused suites: Autoformat `eng/autoformat/validate.ps1` (35 of 35), AgentTrace test project (12 of 12), Hygiene `CliProcessTests/RootHelpListsAllReservedCommands` (1 of 1).
- Local package: `dotnet pack` of AgentTrace, installed from a scratch feed into a separate tool path. The installed `agenttrace` reproduced the canonical bytes for `skill show`, and `skill sync` created then reported `unchanged`, from an unrelated directory.

**Known limitations:**
- Ownership detects local edits; it is not authentication. A user who edits both `SKILL.md` and its manifest bypasses detection, by design.
- The target root itself may be a link, because the caller names it explicitly. Redirection is refused at the skill directory and its managed files.
- Concurrent syncs to the same skill directory are not coordinated; the last atomic replacement wins.
- An update interrupted between the two managed writes can leave the new `SKILL.md` with the previous ownership record. The next sync sees canonical content and reports `updated`, repairing only the record. An interrupted first install leaves either staging leftovers, which the next sync removes, or a canonical `SKILL.md` without a record, which the next sync adopts.
- Installing into a folder that already holds an unowned same-name skill requires explicit `--force`, which replaces that skill's two managed files only.
- Unreadable managed files are detected through their access failure, which the regression test induces with a Windows exclusive lock. Other access-denial shapes (ACL-only denial) are handled by the same catch path but were not separately exercised.
- Both LF and CRLF canonical files were exercised on this host: the three CLIs were rebuilt and started with CRLF `SKILL.md` working copies, and their `show` output matched the file bytes.

**Deferred release qualification:** installed-consumer matrix for all three packages (Autoformat and Hygiene installs were not run), registry or feed publication, historical package upgrade behavior, platforms beyond documented Windows 11, and the full `eng/validate.ps1` and release validators. These were not run because the milestone excludes them from implementation acceptance.
