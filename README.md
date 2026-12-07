# .NET AI Workbench

This repository keeps the historical GitHub name `carlrabbit/dotnet-ai-code-hygiene` and builds the `DotNetAiWorkbench.slnx` monorepo. The workbench provides three commands: `dotnet autoformat` (mechanical C# formatting), `dotnet hygiene` (transitional semantic review and repository lifecycle), and `agenttrace` (local event recording). Hygiene delegates formatting to Autoformat. The three tools share one workbench version. Supported development environments use Windows 11, PowerShell 7, Git and the .NET 11 SDK.

The normal distribution mechanism is a local deployment from committed source. NuGet packages are the fallback distribution mechanism and the intended route for a proper public release; preparation is explicit; the tools never discover or install updates to themselves.

## Local workbench setup

### Workstation setup (operator only)

Use Windows 11, PowerShell 7, Git and the .NET 11 SDK. Choose an ordinary local source checkout and a separate installation root on a fixed local volume, outside all source and consumer worktrees. Clone the [workbench repository](https://github.com/carlrabbit/dotnet-ai-code-hygiene) or reuse your clean checkout. Replace the placeholders below with your own absolute paths; do not track actual machine paths.

Save the installation root once. Setup writes only that root to an operator-local setup file under your local application data folder. It changes no environment variable, PATH entry or hook:

```powershell
& '<absolute path to workbench checkout>\eng\setup.ps1' -InstallationRoot '<absolute path to installation root>'
```

The root must be absent, empty, or an existing owned installation. An existing owned protocol-2 root is accepted by setup: setup only records the root and never changes its installation files, and ordinary deploy still refuses a protocol-2 root until `-UpgradeLauncher` (below) is run. From a clean committed checkout of main, deploy and check the result:

```powershell
& '<absolute path to workbench checkout>\eng\deploy.ps1'
& '<absolute path to workbench checkout>\eng\status.ps1'
```

Add `<absolute path to installation root>\bin` to your user PATH once, then open a fresh shell. The scripts never change persistent PATH or environment variables. Ordinary commands do not read any Workbench environment variable: the launchers find their installation from their own location and always use the default channel, except that a leading `--workbench-dev` argument selects the development channel for that one invocation. Setting `WORKBENCH_HOME`, `WORKBENCH_DEV`, `WORKBENCH_SOURCE` or `WORKBENCH_REVISION` has no effect; status reports any that remain set. Set `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false` on a dedicated development workstation if SDK first-run initialization grows your user PATH; the workbench does not change that setting itself.

**Persistence and overrides.** `eng\setup.ps1 -InstallationRoot <path>` is the only command that persists the installation root; it saves that root to the setup file, and it never creates, repairs or modifies installation files. `-InstallationRoot <path>` on deploy or status is an invocation override for that one run and is never saved. `-SettingsPath <path>` replaces the setup file location for disposable administration and tests.

**Upgrading a protocol-2 installation (before M0043).** Ordinary deploy refuses a protocol-2 root with this instruction. Close every agent runtime and other Workbench tool, then run the explicit in-place upgrade against the same root:

```powershell
& '<absolute path to workbench checkout>\eng\deploy.ps1' -UpgradeLauncher
```

The upgrade builds the complete new deployment and the complete new launcher set first, and verifies them in a staged copy before anything installed is touched. It then backs up the previous ownership marker, default pointer and bin directory into an identified folder under the root, installs the new set, and verifies all three entrypoints under absent and contradictory stale variables. If the switch cannot be verified, the previous marker, pointer and bin are restored byte-for-byte and the old launcher is checked again. The upgrade never changes the development channel and is not combined with `-Dev`. Old deployments are retained and remain unused. A protocol-1 installation (the earlier revision-pinning launchers) is not upgraded in place. Migrate it by deploying to a new absent or empty root, replacing the old bin entry in user PATH, and clear obsolete WORKBENCH_REVISION settings, leaving the old root untouched until no tools are running.

**Recovering from an upgrade that was interrupted abruptly (manual, operator only).** A caught failure is rolled back automatically: the deploy output then says `restored exactly`, and the previous files are already back in place and verified; no manual step is needed. If the output instead says the previous installation `could not be fully restored`, follow the recovery locations it names with this procedure. Use this procedure also when a process was killed or the machine stopped during `-UpgradeLauncher` and no rollback message was printed.

1. Stop all Workbench activity: agent runtimes, `dotnet autoformat`, `dotnet hygiene`, `agenttrace`, and any shell that has the installation's `bin` on its PATH. Do not run deploy or upgrade while anything is still running.
2. Identify the backup belonging to the interrupted attempt, using the recovery path printed by deploy if available. Otherwise identify the unique directory created during that invocation under `<root>\upgrade-backups\<UTC stamp>-<id>\`. The timestamp records the switch/backup creation time **after** the build and staging checks, not the command start time. Never use an older backup merely because it is complete. If no backup exists for the attempt and the original installation is demonstrably intact, no switch recovery is necessary. If the attempt or original state cannot be identified, stop and report rather than guess.
3. Inspect the state before moving or overwriting anything. The backup marker and optional default pointer are written before the original bin is moved. Compare the marker, pointer and bin at the root and in the identified backup:
   - If the original protocol-2 bin is still at the root and the backup has no bin, the move may not have occurred, or rollback may already have returned it. Confirm the original marker and default pointer are intact against known prior state or complete backup copies. If they are intact, proceed to verification without replacing the bin. Otherwise stop and report.
   - If the backup contains the complete original protocol-2 bin and marker, and the root bin is missing, restore the original bin as below.
   - If the backup contains the complete original protocol-2 bin and marker, and the root bin exists, preserve the current root bin by moving it to a new, unused sibling location inside this attempt's backup before restoring the original bin. Never overwrite an earlier preserved directory.
   - If the backup is incomplete or it is not clear which bin or pointer is original, stop and report.
4. When restoration is necessary, move the identified original backup bin to `<root>\bin`. Copy the exact saved `workbench-installation.json` over the root marker. Copy the saved `active.json` over the root default pointer, or remove the root default pointer only if its original absence is established. Leave `dev.json`, deployment directories and other backups untouched.
5. Verify the restored original installation in a separate disposable PowerShell process. Within that process set `WORKBENCH_HOME` to the installation root and `WORKBENCH_DEV` to `0`; invoke the original launcher by absolute path (`& '<root>\bin\agenttrace.exe' --build-info`). Confirm its deployment ID matches the established original default pointer. Close that process without changing persistent environment settings or PATH. If the original default pointer was absent, there is no default deployment to verify: confirm its absence and the original marker/bin instead. A mismatch or uncertain state means stop and report.
6. Only after establishing the original state may the operator retry the explicit upgrade, or leave the original installation in place. Retain the backup and staging evidence until recovery is confirmed; no cleanup is required to retry.

### Ordinary use

Run the installed commands directly from your project. All three use the current default workbench. Users and planners do not select, pin or report revisions as part of normal work. The operator maintains the installation.

```powershell
dotnet autoformat --help
dotnet hygiene --help
agenttrace --help
```

Use these read-only commands if you need to diagnose which build is executing:

```powershell
dotnet autoformat --build-info
dotnet hygiene --build-info
agenttrace --build-info
```

All three should identify the same deployment in the selected channel. No consumer source copy, local tool manifest or mandatory skill sync is required. See [planning extension](#planning-for-workbench-usage) for planner responsibilities.

### Update the default workbench (operator only)

Update the source checkout to the desired clean committed main revision using the normal Git workflow, then run:

```powershell
& '<absolute path to workbench checkout>\eng\deploy.ps1'
& '<absolute path to workbench checkout>\eng\status.ps1'
```

Deploy builds all three tools and makes the complete result the default in one explicit operation. It does not fetch, switch branches, increment versions, pack, publish or run release qualification. A failed deployment leaves the previous selected version unchanged. No separate activation step. To restore an earlier main revision, deploy again from a clean checkout of that known-good commit. Running processes keep their already-selected executable; later invocations follow the current channel. Old build directories are not selectable through the launcher and are not automatically deleted; an operator may remove unused ones when no commands are running. No automatic rollback or retained-version management.

### Workbench development (exceptional)

There is one shared development channel, separate from the default. An explicitly authorized workbench developer can build from a clean committed development branch/worktree:

```powershell
& '<absolute path to hotfix worktree>\eng\deploy.ps1' -Dev
agenttrace --workbench-dev --build-info
# Run only the authorized development or hotfix task with the leading --workbench-dev argument.
```

Deploy -Dev changes only the development channel; it never changes the default. Selection is per invocation: a leading `--workbench-dev` argument selects the development channel for that one command and nothing else, and no environment variable selects it. Ordinary invocations always use the default channel. Selecting development before it has been deployed fails with exit code 70 and a message to deploy it; it never silently falls back. Both channels are deliberately mutable: the next invocation sees the latest deployment of its channel. Coordinate development-channel updates serially; no per-agent versions. Ordinary consumer milestones do not prescribe hotfixes, channel selection or version pinning.

A workbench defect can be fixed in a separately authorized workbench branch and PR; use the dev channel to test it without changing the default, disclose the fix to the consumer reviewer if relevant, then return to default use. New policy and architecture remain planner decisions. A merge does not itself deploy anything.

### Diagnose command conflicts and migrate an existing installation

Old global tools, explicit tool paths, or ancestor local manifests may resolve before the intended command. Inspect resolution from the actual consumer directory:

```powershell
& '<absolute path to workbench checkout>\eng\status.ps1'
Get-Command dotnet-autoformat,dotnet-hygiene,agenttrace -All -ErrorAction SilentlyContinue
dotnet tool list --global
dotnet tool list --local
dotnet autoformat --build-info
dotnet hygiene --build-info
agenttrace --build-info
```

Inspect ancestor manifests and any previously configured tool paths too; a PATH listing alone does not establish which command `dotnet` actually runs. Compare with the intended launcher directly:

```powershell
& '<absolute path to installation root>\bin\dotnet-autoformat.exe' --build-info
& '<absolute path to installation root>\bin\dotnet-hygiene.exe' --build-info
& '<absolute path to installation root>\bin\agenttrace.exe' --build-info
```

If an older installation shadows the launcher, correct your user PATH or explicitly uninstall only the conflicting workbench package in its original scope. For example, if the global listing shows the old Hygiene package, an authorized operator can run `dotnet tool uninstall --global DotNetAiCodeHygiene.Tool`. For a local manifest use `dotnet tool uninstall --local <workbench-package-id> --tool-manifest <manifest-path>` only after confirming the manifest and reviewing its change; for a tool path use `dotnet tool uninstall --tool-path <old-tool-path> <workbench-package-id>`. Preserve unrelated packages and local configuration. Do not remove installations automatically. Use the direct configured launcher until conflicts are resolved. Recheck all three build-info outputs; do not proceed with an unexpected revision.

Missing configuration or selected channel, invalid deployments and incompatible launchers are errors with actionable diagnostics. Redeploy the intended channel from a known-good committed checkout, or correct local setup. For implementation and verification details see [Engineering](docs/ENGINEERING.md#local-workbench-deployment-m0039) and [Architecture](docs/ARCHITECTURE.md#local-workbench-deployment-architecture).

## Local AgentTrace

Agents **use AgentTrace directly during their work**. This is an execution instruction, not a request to add tracing to a product. Prefer installed native hooks for Claude Code and Codex; otherwise use the installed CLI and skill to record actual development commands and outcomes. Do not create consumer wrappers, custom hooks, scripts or application integration. Do not trace AgentTrace's own recording calls.

`agenttrace` is an independent local append-only event recorder. It has no process runner, transcript or model integration, MCP client, background service, or Autoformat/Hygiene dependency. Its only automatic source is the explicitly installed native hook registration for Claude Code and Codex described under [Hook-first recording](#hook-first-recording); it never blocks or changes a runtime decision. The caller chooses a shared work key and optional actor key; lifecycle markers do not register or gate sessions. The following commands illustrate manual mode:

```powershell
agenttrace start --session PR-45 --actor agent-a
agenttrace command start --session PR-45 --actor agent-a --command "dotnet test --no-restore"
# Run the command yourself using your normal shell or tool.
agenttrace command end --session PR-45 --actor agent-a --command "dotnet test --no-restore" --exit-code 1 --status failed
agenttrace operation start --session PR-45 --actor agent-a --kind mcp --name github.create_pull_request
agenttrace operation end --session PR-45 --actor agent-a --kind mcp --name github.create_pull_request --status complete
agenttrace mark --session PR-45 --actor agent-b --note "Investigating a failure"
agenttrace pause --session PR-45 --actor agent-a
agenttrace resume --session PR-45 --actor agent-a
agenttrace stop --session PR-45 --actor agent-a
agenttrace report --session PR-45 --format markdown --out trace-report.md
agenttrace export --session PR-45 --format json
```

`command start` records the exact command text and SHA-256 fingerprint; it never runs it. `command end` supplies the same command text so the event can be correlated by session, actor, fingerprint, and optional matching `--label`. Identical overlapping commands pair FIFO and are reported as ambiguous; labels can disambiguate them. `start`, `pause`, `resume`, and `stop` are ordinary annotations, so repeated or late recording remains valid. If agents omit `--actor`, their events share an undifferentiated stream.

For a sensitive command, pass `--sensitive` on both start and end. A `--label` is optional and may identify or disambiguate the event; AgentTrace stores only the unkeyed SHA-256 fingerprint, sensitivity flag, optional label and end outcome. It does not store command text, parameters, executable names or inferred names. The hash supports equality matching but does not protect low-entropy secrets against guessing; command text may also appear in shell history or process listings. The `--name` option belongs only to declared `operation` events, not commands.

With no config, events append to JSONL under ignored `.agenttrace/sessions/`. Optional root `.agenttrace.json` can select JSONL or SQLite. Repository-relative and explicit absolute paths are supported; a shared local SQLite example is `{"schemaVersion":1,"storage":{"provider":"sqlite","path":"C:/AgentTrace/traces.db"}}`. Changing stores does not migrate or combine previous events. SQLite WAL is intended for a local database, not a shared network filesystem.

Command durations are differences between separate UTC event timestamps; they include the interval between the agent's start and end logging calls and are not precise process-runtime measurements. Actor pauses are annotations that affect only that actor's interpreted coverage. Reports show observed event windows, pairing anomalies and unattributed gaps; these gaps are not model thinking time and do not prove no work occurred.

### Hook-first recording

For Claude Code and Codex, an operator can register AgentTrace as a native hook so that shell commands and tool operations are recorded at the documented hook callbacks, without per-command calls. Runtime lifecycle is observed automatically too; do not duplicate it with manual start/stop calls. Optional marks describe milestone outcomes independently of runtime termination. Straightforward direct AgentTrace CLI invocations are excluded from hook observation; compound shell commands remain outside that exclusion contract. Manual recording stays available for any other runtime and for repositories where hooks are not installed. Hook observations carry `source` `claude` or `codex` in exports; reports say which activity is hook-observed and which is agent-reported.

**Operator installation (explicit, per user).** Registration writes only the handler groups AgentTrace owns and preserves all unrelated settings and hooks:

```powershell
agenttrace hooks install claude
agenttrace hooks install codex
agenttrace hooks status claude
agenttrace hooks status codex
```

Run these commands only for the runtimes you use, after deploying the updated Workbench and confirming `agenttrace` resolves on the runtime's PATH. Claude uses `$env:CLAUDE_CONFIG_DIR\settings.json` if configured, otherwise `$HOME\.claude\settings.json`; Codex uses `$env:CODEX_HOME\hooks.json` if configured, otherwise `$HOME\.codex\hooks.json`. To remove registration, run `agenttrace hooks uninstall claude` or `agenttrace hooks uninstall codex`. If Codex already defines inline hooks in `config.toml`, reconcile those settings manually; AgentTrace does not edit TOML. Use `--config <absolute file>` to target a disposable or non-default file. Install is idempotent: a second install with nothing to add leaves the file byte-identical. A customized handler that runs `agenttrace ingest <runtime>`, invalid JSON, or an unexpected `hooks` shape is reported as a conflict and never overwritten. Registration alone does not activate trusted hook execution. `status` does not verify runtime trust or live execution.

**Runtime approval (operator, required for Codex).** In Codex Desktop, open **Settings > Hooks** after registration, review the AgentTrace entries (`agenttrace ingest codex`) and explicitly approve/trust them. Do not wait for a chat approval prompt: Windows field testing confirmed that the hooks needed approval in settings without an automatic prompt. If the composer offers **Review hooks**, that is an alternative entry point. In Codex CLI, use `/hooks` to review and trust the registered definitions. Codex skips new or changed unmanaged hooks until trusted; review them again when their definitions change. See the [official Codex hook trust documentation](https://learn.chatgpt.com/docs/hooks). For Claude Code, review the registration using the runtime's `/hooks` interface. Do not bypass hook trust or ask an implementation agent to approve hooks. Verify actual recording in an adopted repository after approval.

**Adoption (per repository, explicit).** Automatic recording happens only in a Git repository that opts in, with either a valid root `.agenttrace.json` or a root `.gitignore` entry covering the default store (`.agenttrace/`). With default JSONL storage, add `.agenttrace/` to the root `.gitignore`. Other repositories are skipped without creating any files. Each callback is routed to the Git root of its payload's working directory, so a runtime that moves between repositories records each callback in the repository it reports.

**Native identity (no launch variables).** Each hook event carries the runtime's own identity. The session is `<runtime>:<native session id>` (for example `claude:<id>` or `codex:<id>`), and the actor is that session, or `<session>:<agent id>` for a subagent. Two concurrent sessions therefore never share a stream, even when they use the same tool-use identifier. Use the printed key with reports: `agenttrace sessions` lists them, `agenttrace report --session <key>` reports one session (add `--actor <actor>` to select a subagent), and `agenttrace report --all` reports every session with no cross-session pairing. Launch keys such as `AGENTTRACE_SESSION`, `AGENTTRACE_ACTOR` and `AGENTTRACE_CAPTURE_COMMANDS` are no longer read and are reported by status if they remain set.

**Command capture policy (operator, per repository).** By default a hook records the command fingerprint, never the command text. Full command text on command starts is an explicit operator setting stored outside the repository, in `DotNetAiWorkbench/agenttrace-settings.json` under your local application data folder, for one canonical repository root:

```powershell
agenttrace config capture --repo '<absolute path to repository>' --mode full
agenttrace config capture --repo '<absolute path to repository>' --mode fingerprint
```

Matching is an exact, case-insensitive canonical-root comparison on Windows. A malformed, duplicate or unknown policy fails closed to fingerprint capture, and the hook prints a sanitized warning on stderr; the runtime is never blocked.

Launch from the adopted repository. After the runtime exits, from that same repository run `agenttrace sessions`, identify the recorded native session that is yours, and run `agenttrace report --session <that key>`; if several concurrent sessions make yours uncertain, use `agenttrace report --all` and disclose the uncertainty. For another repository, append `--repo` followed by its actual path. No launch variables are needed; use the `claude:<native session id>` or `codex:<native session id>` keys that `sessions` lists.

**Recording policy.** By default a hook records the command fingerprint with the sensitivity flag, never the command text. The operator capture policy above stores the full text on command starts only for a repository configured with `--mode full`. Tool responses, error strings, prompts, file contents, patch text, transcript paths, arbitrary tool arguments and raw hook JSON are never persisted. Hooks never print decisions and never exit 2. A malformed supported payload or recorder failure exits 1 with a sanitized stderr message; the runtime is not blocked. Hooks are synchronous with a 5-second timeout.

**Coverage limits.** Hook observation is not complete process monitoring. Background commands, cancellations before a hook fires, input rewrites, missing terminal hooks and runtime switches can leave gaps, which reports show as unmatched or unattributed. Claude `PostToolUseFailure` is used only for Claude. Codex `PostToolUse` means a result arrived and has no reliable native exit code, so its outcome is recorded as `observed-result`. Native exit codes are never inferred from text. Compaction pairs first in, first out by actor, scoped to the native session.

**Field testing (deferred, not a milestone gate).** For one repository: install the hooks for the runtime you use, trust them in that runtime, launch it normally, do ordinary work that runs shell commands and reads or edits files, then run `agenttrace sessions` and report the recorded native session that is yours (`agenttrace report --session <key>`), or `agenttrace report --all` if concurrent sessions leave attribution uncertain. Compare event counts, fingerprints or opted-in command text, and observed pairs with the work performed. Default fingerprint-only traces cannot display readable command text. Record gaps such as commands missing from the trace, unexpected manual/hook duplicates, or missing ends. Keep registration for ongoing use, or remove it with the matching uninstall command above. Report any dispatch or coverage problems; successful registration is not proof of actual runtime compatibility.

## Independent Autoformat

After [local setup](#local-workbench-setup), use the standalone formatter from the target repository:

```powershell
dotnet autoformat init
dotnet autoformat
dotnet autoformat format src/Example.cs
dotnet autoformat normalize src/Example.cs --output json
dotnet autoformat normalize --no-restore
```

To record local execution metrics for one run, pass `--metrics <new-file>` (the file must not exist and must be outside the repository and working directory). The file receives one versioned JSON record and a short stderr summary; stdout and the exit code are unchanged. Deployed binaries include their embedded source revision and deployment ID in the record, matching `--build-info`. See [docs/specs/EXECUTION-METRICS.md](docs/specs/EXECUTION-METRICS.md).

`init` establishes or validates Autoformat's fixed .NET 11 mechanical EditorConfig policy and does not normalize source. A repository initialized with a previous managed policy block runs `dotnet autoformat init` explicitly to migrate it (retired IDE0004 and IDE0005 severities are removed); commit that policy change before a standalone `format` or `normalize` run. Default mode and `normalize` apply the nine opinionated modernization families, run one combined SDK invocation per batch (SDK whitespace plus the approved style diagnostics; unused-import and unnecessary-cast removal are not performed), then apply the final readability layout. Source-local retain exceptions are respected throughout. For C#, `format` remains SDK whitespace-only. Both modes also run the built-in Razor layout and the selected adopted Biome phase where eligible. Mutating runs requiring evaluated C# projects perform one explicit dependency restore per C# batch root before formatting; pass `--no-restore` to skip that restore explicitly. Every formatter invocation mutates source in place; `--check` and `--changed` are rejected. Autoformat has no check-only command because a simulated formatter duplicates SDK/project execution and can drift from the real write path. To verify without changing a working repository, run Autoformat in a disposable clean checkout and inspect its Git diff. Autoformat does not read Hygiene profiles, approvals or review state. Mutating runs require a clean Git checkpoint; inspect partial edits after formatter failures. If initialization reports conflicting or malformed policy, resolve the `.editorconfig` ownership conflict without deleting unrelated settings.
### Opt-in Biome (JS/TS, JSON, CSS/SCSS, HTML, Markdown, YAML)

Biome is an explicitly adopted, project-local dependency of the repository being formatted; the workbench does not distribute it. Adopt it once at the repository root and commit the result:

```powershell
dotnet autoformat init --biome
bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10
git add biome.json package.json bun.lock
git commit -m "Adopt Biome formatting policy"
dotnet autoformat format src/app.ts assets/site.css
dotnet autoformat normalize
```

`init --biome` creates the canonical root `biome.json` and never touches `.editorconfig`. An existing `biome.json` whose Workbench-owned settings differ from the fixed policy is repaired in place: the owned settings are replaced and the root `files.includes` negative exclusions (`!` or `!!` patterns that the project added, such as generated output directories) are preserved with their original spelling and order. Only current Biome 2.x configuration is supported; migrate any older configuration using Biome itself before adopting Autoformat. Workbench never performs that migration. A `biome.jsonc`, both files, duplicate or malformed JSON, `extends`, `overrides`, per-feature `includes`, ignore-file or scanner selection, or a restricted positive scope other than the canonical scope (broad `**` or `**/*` is accepted for explicit adoption) is refused without changes, with reconciliation instructions. Project exclusions are honored during source selection: an excluded file is never sent to Biome, never preflighted for size, and never batched, and an explicit excluded path is skipped with a notice. Exclusion patterns use the supported subset (literal segments, `*` within one segment, whole-segment `**`); brace alternatives, character classes, `?`, backslashes and absolute paths are refused with an actionable message, so write one pattern per expanded alternative. Supported Biome is exactly the 2.6.x line at patch 10 or later, resolved only from the repository-local native package on Windows x64 or arm64; Autoformat never installs Biome, never invokes Bun to format, and never falls back to PATH. `format` applies Biome formatting only. `normalize` also applies a curated JS/TS mechanical rule set (`let`/`var` to `const`, `import type`, optional chaining, enum initializers, array shorthand and similar) plus import organization. Those fixes include rewrites Biome classifies as unsafe, so review the diff and use a native `biome-ignore` comment for a local exception. Semantic type checking and a Biome distribution are out of scope. `.razor` components are formatted by the built-in Razor layout described below, which does not depend on `init --biome`; `.cshtml` is not formatted.

Explicit paths resolve from the repository root, not from the directory you run the command in. Mixed selections run the C# phases first, then the Razor layout, then Biome, under one checkpoint, and a standalone folder run skips `node_modules`. Native Biome diagnostics are printed as notices; a clean run prints none. Native execution was verified on Windows x64 only; the arm64 layout is resolved but was not executed.

### Razor components (.razor)

`dotnet autoformat normalize` (and `format`) lays out explicitly selected or discovered tracked regular `.razor` files (including `_Imports.razor`) with the Razor parser of the consumer's installed .NET SDK, selected from `dotnet --info` (exactly one base path, version-consistent, with the compiler, utilities and Roslyn files present). The SDK is selected from the consumer repository root and discovered lazily when a selected Razor source requires parsing; and C#-only or Biome-only runs never do. A failed discovery or host initialization is retried once with fresh discovery; a second failure stops the run with both reasons and no changes. The Razor pass runs after the C# phases and before Biome, inside the same checkpoint.

The layout is structural only: tag attribute separators, element and control-flow headers and braces, directive spacing, and embedded C# inside `@code` and `@{ }` blocks (syntax-only Roslyn formatting with the fixed Allman, four-space policy). Attribute values, comments, the bodies of `pre`, `textarea`, `script` and `style` (their descendant tags included), explicit `<text>` and `@:` literal islands, mixed text adjacency, and explicit `@( )` expressions in mixed or opaque regions are protected byte-for-byte. Ordinary structural sibling whitespace may change. Explicit expressions inside a text-only element receive internal spacing only. Proposed edits are verified by an independent reparse, structural signature and protected-span comparison before publication; an inconsistent plan is rejected before writing.

A `.razor` file is skipped with its position when the SDK parser reports an error, and the rest of the selection continues. The adapter enables the SDK's modern Roslyn tokenizer explicitly, without evaluating projects. The demonstrated multi-line raw-string sample must parse and retain its literal bytes while independent markup formats; conditional C# regions remain protected without resolving project symbols. A6 runtime verification passed; the earlier legacy-tokenizer raw-string skip is historical evidence. `.cshtml`, component extraction, organizing usings, and any Razor file whose encoding is not UTF-8 (with or without BOM) or UTF-16 LE/BE with BOM are not formatted. Autoformat never writes a Razor file when a selected source or an applicable `_Imports.razor` in its ancestry (up to the Git root) contains a valid `@preservewhitespace true` directive; the run stops before any mutation. Set that directive to `false` or remove it deliberately, then rerun.

## First Bootstrap

In a Git repository with a known, clean `HEAD`, ask an implementation agent to run `dotnet hygiene` and follow the emitted steps. On first use, the tool initializes Autoformat's mechanical policy, installs the Hygiene `dotnet-11` v3 analysis profile, and applies Autoformat normalization over eligible repository C# projects. It writes a baseline report under `.hygiene/reports/` with changed paths and observed validation. The report remains **approval-required** until an authorized external approver reviews and accepts the baseline. The tool cannot determine who has that authority.

Review the baseline report and source diff before accepting it. Bootstrap preserves content outside the profile-owned sections in `.editorconfig` and `Directory.Build.props`; malformed or incompatible profile state requires a safe manual decision. The pre-hygiene formatter assessment reports current drift; it does not infer whether a formatter was previously run.

```powershell
dotnet hygiene --output json
dotnet hygiene bootstrap --output json  # manual bootstrap/diagnostics
$baseline = dotnet hygiene --output json | ConvertFrom-Json
dotnet hygiene baseline accept --approver '<authorized identity>' --report-sha256 $baseline.reportSha256
```

Baseline acceptance names the SHA-256 of the exact report reviewed. The tool refuses acceptance if the report or its relevant source/configuration/policy snapshot changes before approval. After acceptance, ordinary source edits remain allowed; a material policy change needs a new approval. A profile marker by itself never authorizes normal gate execution.

## Run on Gates

After the baseline is approved, start autonomous mutation from a clean Git worktree and index with an identifiable `HEAD`, then run `dotnet hygiene` from the repository. It runs Autoformat canonicalization and SDK formatting, infers a trusted local gate where possible, and reports deterministic findings plus selected semantic-review work grouped by source file. Follow only the selected work order. Inspect each rule's questions independently; remediation or acceptance for one rule does not satisfy another. On failure, inspect and recover the partial worktree explicitly; the tool does not roll back or create commits.

```powershell
dotnet hygiene
dotnet hygiene check --base origin/main --output json
dotnet hygiene review accept <batch-handle> <item-id>...
dotnet hygiene review accept <batch-handle> --all
```

Accept only items whose fixed questions you inspected and answered positively. Leave negative or uncertain items unaccepted and use the rule's escalation guidance. Rerun `dotnet hygiene` after source changes. `complete` means the selected gate obligations were processed; it does not certify the full repository population as defect-free. A successful command execution is not itself a complete gate.

The 17 focused general semantic-review rules share a gate budget of at most ten distinct rule-subject obligations, including at most two context-affected obligations. Each obligation is independently judged, and a candidate signal is not proof of a defect. The nine Hygiene modernization review rules retain their separate five-package budget across all families; Autoformat's transformations are applied independently during normalization. Hygiene-only retained candidates may use `// hygiene:retain modernization.<rule-id> -- <reason>`. Autoformat uses `// autoformat:retain <rule-id> -- <reason>` for a construct-specific canonicalization exception. `--review-all` remains bounded.

## Manual Inspection and Debugging

The normal workflow needs no subcommand knowledge. Use these commands for nonmutating diagnostics and review handoffs:

```powershell
dotnet hygiene check src/Example.cs
dotnet hygiene check --changed --output json
dotnet hygiene check --base origin/main --output json
dotnet hygiene check --review-all --output json
dotnet hygiene rules --output json
dotnet hygiene explain <finding-handle>
dotnet hygiene review expand <batch-handle>
dotnet hygiene review handoff <batch-handle> --output json
dotnet hygiene format
dotnet hygiene normalize
```

Use `review handoff` for negative or uncertain items that need the rule's designated reviewer. Its report is `escalation-required`; handed-off items remain outstanding until a reviewer decision returns. Semantic `check` targets `paths`, `--changed`, `--base`, and `--review-all` are mutually exclusive. If gate context is ambiguous, provide a trusted base; the tool does not fetch or invent a remote. Hygiene `format` and `normalize` mutate through Autoformat and require a clean checkpoint. They reject formatter `--check` and `--changed`; `hygiene check --changed` remains read-only semantic review. Normal autonomous cleanup runs SDK format across all eligible project sources. Failures leave edits inspectable and recovery is explicit from Git. The tool does not roll back, commit, reset, or clean.

## Exhaustive read-only audit

`dotnet hygiene --yolo-all` is a separate full audit. The first call asks whether the calling agent was explicitly tasked by the user. If yes, rerun with `--attest-explicit-task`; if no, stop or pass `--deny-explicit-task`. Without affirmative attestation, the scan does not start. The assertion is recorded but not authenticated.

An authorized audit requires a valid initialized profile and accepted baseline; it never creates or refreshes either. It evaluates every enabled deterministic rule without applying changes and enumerates every eligible semantic rule/subject pair, including previously accepted or normally ignored items. It does not bootstrap or update the profile/tool, format or normalize code, change normal review state, ask for fixes, or call an AI provider. The external agent supplies `acceptable`, `problem`, or `uncertain` judgments; the last two require rationale.

The tool creates a local audit directory under `.hygiene/audits/` by default. `dotnet hygiene audit next --run <audit-dir>` returns bounded work with source context. Record agent judgments using `dotnet hygiene audit record --run <audit-dir> --file <judgments.json>`, then create `report.json` and `report.md` with `dotnet hygiene audit finish --run <audit-dir>`. Work and valid judgments remain in that audit directory so collection can resume. Reports disclose that source changes during collection are not tracked and that the inventory is not an atomic repository snapshot. Source text is embedded in audit work; choose a local destination appropriate for that content.

```powershell
dotnet hygiene --yolo-all --attest-explicit-task
dotnet hygiene audit next --run <audit-dir>
dotnet hygiene audit record --run <audit-dir> --file <judgments.json>
dotnet hygiene audit finish --run <audit-dir>
```

## Release Versions and Publication

Optional NuGet distribution is separate from local deployment. Maintainers prepare and publish the three packages with one shared version. Preparation is local and never publishes, tags or creates a release:

```powershell
.\eng\release.ps1 -List
.\eng\release.ps1
.\eng\release.ps1 -Stable
.\eng\publish.ps1 -Manifest <candidate-manifest-path> -Source <feed>
.\eng\publish.ps1 -Manifest <candidate-manifest-path> -Source <feed> -Stable
```

`eng/release.ps1` prepares a prerelease candidate by default; `-Stable` is the only way to prepare the suffix-free version. Each candidate is built from a clean checkout, tested, packed into a new directory under `artifacts/release/candidates/`, qualified by installing each exact package in isolation, and recorded in `manifest.json`. `eng/publish.ps1` publishes only that qualified candidate to the single feed named by `-Source`, requires `-Stable` for a stable candidate, and resumes safely after a partial publication. Remote credentials come from `WORKBENCH_NUGET_API_KEY` and are never stored. The operator procedure, statuses and recovery rules are in [Engineering](docs/ENGINEERING.md#m0035-unified-workbench-release). Install or update a package only by explicit operator action, with the exact approved common version, package ID and trusted source. For example, for an intentionally separate tool path use `dotnet tool install --tool-path <tool-path> DotNetAiCodeHygiene.Tool --version <workbench-version> --add-source <trusted-feed>`. Use `dotnet tool update` with the same scope and exact version to update an existing package installation. Do not mix package commands with a local deployment on the same effective PATH. The executables never check feeds or update themselves. `dotnet hygiene update` reconciles the repository profile, not the executable. Do not use floating prerelease versions or arbitrary package feeds.

## Planning and Semantic Rule Development

The pre-1.0 planning policy is in [Project Guidance](docs/PROJECT-GUIDANCE.md), with the rationale in [Semantic Rule Portfolio Strategy](docs/research/SEMANTIC-RULE-PORTFOLIO-STRATEGY.md). Rule development favors broad agent-implemented candidate portfolios followed by consolidation; it does not preserve experimental rule contracts for compatibility. Deterministic candidate and handoff contracts are tested, but invented fixed-label LLM judgments are not treated as repeatable semantic regression tests.

## Planning for workbench usage

The provider's [planning extension](docs/planning-extension/EXTENSION.md) explains when and how planners prescribe existing workbench operations in a consumer milestone. It is declarative Markdown for Agentic Project Guides 1.2.0, not executable integration. When a project explicitly adopts it, copy the file at an approved provider commit to `.guide/extensions/dotnet-ai-workbench/EXTENSION.md`, record that commit and any local modifications in its provenance, and add `{"id":"dotnet-ai-workbench","version":"0.3.0"}` to the project's schema-2 `planningExtensions` array in `.guide-profile.json`. Preserve existing registrations. Select tool scopes and local skills during adoption. The planner resolves the extension into ordinary milestone authority and concrete prompt instructions; the implementer uses the tools directly. No automatic activation, installer or registry.

## Self-Contained Agent Skills

Each executable carries one canonical, portable [Agent Skills](https://agentskills.io/specification) `SKILL.md` describing when and how to use it. The skill is embedded in the executable, so no separate skill package, registry or source checkout is needed. The same bytes are served by two commands:

```powershell
dotnet autoformat skill show
dotnet autoformat skill sync --target .agents/skills
dotnet hygiene skill show
dotnet hygiene skill sync --target .claude/skills
agenttrace skill show
agenttrace skill sync --target .agents/skills
```

- `skill show` writes the exact `SKILL.md` UTF-8 bytes, frontmatter included, to stdout. It reads and writes no files, needs no Git repository or network access, and creates no Autoformat policy, Hygiene state or AgentTrace store.
- `skill sync --target <skills-root>` creates or updates `<skills-root>/<skill-name>/SKILL.md`. `--target` names the parent skills directory, not a skill folder. Relative paths resolve from the current directory, and absolute paths are accepted. The tool never guesses an agent or home directory.
- Skill names are `dotnet-autoformat`, `dotnet-hygiene` and `dotnet-agenttrace`. Each sync also writes `.workbench-skill.json`, a small ownership record holding the owning tool and the SHA-256 of the installed `SKILL.md`.
- Repeating a sync on a current installation changes nothing (`unchanged`). An older installation whose `SKILL.md` was never edited is updated (`updated`). An unowned, byte-identical skill is adopted (`adopted`) by writing only the ownership record.
- A locally edited skill, or an unowned or differently owned skill with the same name, makes sync fail with exit code 3 and changes nothing. Inspect the target, then rerun with `--force` to replace only that skill's `SKILL.md` and ownership record. Sibling skills and unrelated files in the same folder are preserved.
- Symbolic links and junctions at the skill directory or its managed files are refused. An invalid target or a file in the way exits with code 2.

Skill distribution is intentionally limited to these embedded skills. There is no skill registry, agent auto-detection, global installation, background synchronization or executable plugin/hook. The planning extension above is a separate, explicitly adopted Markdown document. Installing a skill is an explicit local write to the target you name.

## Deferred Work

`--review-all` remains a bounded inspection request, not exhaustive authorization. No hosted CI/workflow, provider integration, or public package publication is part of this release.
