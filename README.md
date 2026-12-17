# .NET AI Workbench

This repository keeps the historical GitHub name `carlrabbit/dotnet-ai-code-hygiene` and builds the `DotNetAiWorkbench.slnx` monorepo. The active commands are `dotnet autoformat` (C#, Razor and opt-in Biome mechanical formatting) and `agenttrace` (local event recording). They share one workbench version. Hygiene is retained as dormant source, outside active builds, validation, distribution and deployment. Supported development environments use Windows 11, PowerShell 7, Git and the .NET 11 SDK.

The normal distribution mechanism is a local deployment from committed source. NuGet packages are the fallback distribution mechanism and the intended route for a proper public release; preparation is explicit; the tools never discover or install updates to themselves.

## Local workbench setup

### Workstation setup (operator only)

Use Windows 11, PowerShell 7, Git and the .NET 11 SDK. Keep a clean source checkout and an installation root on a fixed local volume outside source and consumer worktrees. Save the root once; deploy publishes both active tools:

```powershell
& '<absolute path to workbench checkout>\eng\setup.ps1' -InstallationRoot '<absolute path to installation root>'
& '<absolute path to workbench checkout>\eng\deploy.ps1'
```

The root holds two independent fixed directories, `default` and optional `dev`. Autoformat is a managed framework-dependent apphost; AgentTrace is a single-file local Native AOT win-x64 executable. Add only `<absolute path to installation root>\default` to user PATH and open a fresh shell. There is no launcher or runtime selection. Setup saves the root under LocalApplicationData in `DotNetAiWorkbench/setup.json`. Deploy and status accept `-InstallationRoot` as a one-invocation override; `-SettingsPath` selects a disposable settings file. None changes persistent PATH, hooks or environment settings. The local AgentTrace publish requires the installed Windows Native AOT C++ toolchain; the separate managed NuGet tool remains the distribution fallback and is not qualified by local deployment.

For an existing launcher-based installation, use the same configured root or a fresh root. After deploying default, replace its old `bin` entry in user PATH with the new `default` entry exactly once; leave historical files and deployments untouched. Existing environment selectors have no effect. Restart terminals and agent runtimes so they inherit the new PATH. Do not put dev on persistent PATH. If SDK first-run initialization grows PATH, `DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false` is an operator setting, not a Workbench deployment requirement.

### Ordinary use

Run the real default tools directly from a consumer repository. Diagnose the executing build when needed:

```powershell
dotnet autoformat --help
agenttrace --help
dotnet autoformat --build-info
agenttrace --build-info
& '<absolute path to workbench checkout>\eng\status.ps1'
```

Both should report the same source revision, version and deployment identity. No per-milestone version selection or mandatory skill sync. Status also diagnoses missing executables, old PATH entries and conflicting local tool manifests.

### Update the default workbench (operator only)

Close running Workbench tools first, then update the source checkout to the desired clean committed revision and run:

```powershell
& '<absolute path to workbench checkout>\eng\deploy.ps1'
& '<absolute path to workbench checkout>\eng\status.ps1'
```

Deploy publishes both active products to disposable staging, checks their embedded identities and replaces only the default directory. Failed publish leaves existing output unchanged; a failed replacement attempts to restore the previous directory and reports recovery locations if needed. No launcher, channel pointer, version archive or separate activation step. To return to an earlier build, explicitly deploy known-good source. Deploy does not fetch, switch branches, increment versions, pack or publish packages.

### Workbench development (exceptional)

A separately authorized workbench development assignment may publish into the shared dev directory without touching default:

```powershell
& '<absolute path to workbench checkout>\eng\deploy.ps1' -Dev
& '<absolute path to installation root>\dev\dotnet-autoformat.exe' --build-info
& '<absolute path to installation root>\dev\agenttrace.exe' --build-info
```

Invoke development commands by full path. Default commands continue to resolve through PATH. Coordinate deployments serially and close tools running from the selected directory before replacing it. No arbitrary revision selection or per-agent deployment.

### Diagnose command conflicts

Run status and inspect the actual command resolution from the consumer directory:

```powershell
& '<absolute path to workbench checkout>\eng\status.ps1'
Get-Command dotnet-autoformat,agenttrace -All -ErrorAction SilentlyContinue
dotnet tool list --global
dotnet tool list --local
dotnet autoformat --build-info
agenttrace --build-info
```

If an older tool or ancestor local manifest shadows the intended executable, correct only the identified conflict after review. Compare build-info with the real executable under the configured `default` directory. Do not automatically uninstall or delete older tools or unrelated PATH entries. See [Engineering](docs/ENGINEERING.md#local-workbench-deployment-m0039) and [Architecture](docs/ARCHITECTURE.md#local-workbench-deployment-architecture).

## Local AgentTrace

Agents **use AgentTrace directly during their work**. This is an execution instruction, not a request to add tracing to a product. Prefer installed native hooks for Claude Code and Codex; otherwise use the installed CLI and skill to record actual development commands and outcomes. Do not create consumer wrappers, custom hooks, scripts or application integration. Do not trace AgentTrace's own recording calls.

`agenttrace` is an independent local append-only event recorder. It has no process runner, model client, MCP client, background service, or Autoformat/Hygiene dependency. Native token accounting reads allowlisted provider counters from the transcript path named by eligible Claude Code and Codex callbacks; it does not retain transcript content or paths. Other automatic observations come from the explicitly installed native hooks described under [Hook-first recording](#hook-first-recording); they never block or change a runtime decision. The caller chooses a shared work key and optional actor key; lifecycle markers do not register or gate sessions. The following commands illustrate manual mode:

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

`command start` applies the repository capture policy and never runs the command. In the default fingerprint mode it stores the SHA-256 fingerprint and sensitivity flag; `commandCapture: "full"` additionally stores exact text on starts. `command end` supplies the same text so events can be correlated by session, actor, fingerprint and optional `--label`. Identical overlapping commands pair FIFO and are reported as ambiguous; labels can disambiguate them. `start`, `pause`, `resume`, and `stop` are ordinary annotations, so repeated or late recording remains valid. If agents omit `--actor`, their events share an undifferentiated stream.

For a sensitive command, pass `--sensitive` on both start and end. A `--label` is optional and may identify or disambiguate the event; AgentTrace stores only the unkeyed SHA-256 fingerprint, sensitivity flag, optional label and end outcome. It does not store command text, parameters, executable names or inferred names. The hash supports equality matching but does not protect low-entropy secrets against guessing; command text may also appear in shell history or process listings. The `--name` option belongs only to declared `operation` events, not commands.

With no config, events append to JSONL under ignored `.agenttrace/sessions/`. Root `.agenttrace.json` schema 2 selects JSONL or a named operator-local SQLite mapping, for example `{"schemaVersion":2,"storage":{"provider":"sqlite","identifier":"team"},"capture":{"commandCapture":"fingerprint"}}`. Use `agenttrace config storage set|list|remove` to manage physical database mappings and `agenttrace config show --repo <path>` to inspect effective settings without opening the store. Changing stores does not migrate or combine previous events. SQLite WAL is intended for a local database, not a shared network filesystem.

Command durations are differences between separate UTC event timestamps; they include the interval between the agent's start and end logging calls and are not precise process-runtime measurements. Actor pauses are annotations that affect only that actor's interpreted coverage. Reports show observed event windows, pairing anomalies and unattributed gaps; these gaps are not model thinking time and do not prove no work occurred.

**Analytical reporting (M0051).** `agenttrace report [summary|commands|operations|timeline|failures|sessions|gaps|raw]` reads one transient in-memory snapshot of the configured store and renders text, markdown, json or csv. Without a selection it reports the most recently active session. Select with `--session <key>`, `--last [N]`, `--all`, `--today`, `--yesterday`, `--since`, `--until`, `--actor`, `--source`, `--command`, `--kind`, `--status`, `--min-duration`, `--top` or `--detailed`; `agenttrace report --help` lists the options accepted by each report, their meanings and selection defaults. Agents can discover the complete operating instructions with `agenttrace skill show`; neither source access nor separate documentation is required. Prefer a predefined report for standard analysis and `--format json` for machine consumption. Use `agenttrace sql --schema --format json` before composing custom SQL.

```powershell
agenttrace report --session PR-45 --detailed
agenttrace report commands --all --since 7d --top 10 --format csv --out commands.csv
agenttrace report --last 2 --format json
agenttrace sql "SELECT command_fingerprint, COUNT(*) AS runs FROM commands WHERE pairing_status = 'matched' GROUP BY command_fingerprint ORDER BY runs DESC"
agenttrace sql --file analysis.sql --format csv
agenttrace sql --schema --format json
```

`agenttrace sql` runs SQLite SQL over a transient in-memory copy of every configured event. Use one SQL argument, `--file`, or `--schema`, which lists each analytical table and column with its meaning and type; `--schema` also works on an empty store. AgentTrace itself never attaches the configured store to the analytical connection or writes analytical results back to it. A `DELETE` or `DROP` targeting an analytical table affects only the disposable copy. This is trusted local SQL, not a sandbox: explicit SQLite operations such as `ATTACH` can access external files, including the persistent store if you deliberately target it. Every predefined `report` is also a SQL query over this same engine: it selects sessions, time windows and listed records in SQL, and only the interval union and pause subtraction for coverage and gaps are computed in C#. In `sessions` and `actors`, `events` counts the records that pass the `--command`, `--kind` and `--status` listing predicates and `context_events` counts the records in the contextual scope. `--min-duration` applies only to executions, so `command_pairs`, `operation_pairs`, `failures` and `anomalies` honor it while the record counts do not. `sources` counts the normalized sources of the selected records, and `execution_sources` names the sources of the selected executions, including executions that overlap the window without an endpoint inside it. `contains_text(text, pattern)` is the case-insensitive, Unicode-aware substring test behind `--command`, and it is available in SQL. Sensitive commands expose only their fingerprint, sensitivity flag and optional label.

Timestamps are UTC ISO 8601 with fractional seconds. `--today` and `--yesterday` use the local calendar day in the machine's timezone; offsetless `--since` and `--until` values are local, while an explicit offset or `Z` is honored. Windows are half-open. Durations are differences between UTC endpoints and are not process runtimes. Coverage is an interval union per session after that actor's own pauses are removed, and cross-session totals are sums of per-session figures, so overlapping sessions are not wall-clock time.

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

**Adoption and routing (per repository, explicit).** Automatic recording happens only in a Git repository that opts in, with either a valid root `.agenttrace.json` or a root `.gitignore` entry covering the default store (`.agenttrace/`). With default JSONL storage, add `.agenttrace/` to the root `.gitignore`. A supported `SessionStart` binds that provider-native session to the adopted Git root and destination. Later callbacks, including callbacks after a process restart or a cwd change, stay with that original session destination. Unknown sessions and unattributable starts quietly skip without creating a store. A known session still records ordinary events when cwd is absent or unusable; an observed different Git root is marked `cwdOutsideSessionRoot: true` in export and SQL without retaining the path. Restore the original destination mapping to resume a session after a mapping change, or start a new native session.

**Native identity (no launch variables).** Each hook event carries the runtime's own identity. The session is `<runtime>:<native session id>` (for example `claude:<id>` or `codex:<id>`), and the actor is that session, or `<session>:<agent id>` for a subagent. Two concurrent sessions therefore never share a stream, even when they use the same tool-use identifier. Use the printed key with reports: `agenttrace sessions` lists them, `agenttrace report --session <key>` reports one session (add `--actor <actor>` to select a subagent), and `agenttrace report --all` reports every session with no cross-session pairing. Launch keys such as `AGENTTRACE_SESSION`, `AGENTTRACE_ACTOR` and `AGENTTRACE_CAPTURE_COMMANDS` are no longer read and are reported by status if they remain set.

**Provider-native token accounting.** The installed native hooks collect provider-recorded token counters on `Stop`, subagent stops, compaction and session boundaries. `Stop` triggers a usage read; it does not append another session-stop event. Transcript reads are limited to eligible lifecycle callbacks and the path named by that callback. Claude subagent collection uses `agent_transcript_path`; it does not assign the parent's transcript to the child. Existing registrations are partial until you explicitly run `agenttrace hooks install claude` and/or `agenttrace hooks install codex` for the updated tool, then review and trust the new Stop handler using the runtime's normal approval flow. `agenttrace hooks status` reports registration only, not trust or live execution.

Run `agenttrace report tokens [--session <key>|--last [N]|--all] [--source claude|codex] [--actor <key>] [--today|--yesterday|--since <time>|--until <time>]`. It keeps Claude and Codex metrics separate, groups by session/actor/model, and reports current capture quality by provider and AgentTrace version. Raw `token_captures` retains every sanitized observation; `capture_quality` counts stable logical capture identities, marks matching recovered gaps, and leaves unrelated gaps outstanding. Claude request snapshots reconcile by request/message identity. Codex additive usage comes only from each native `token_usage_record.payload.usage`, deduplicated by original thread and response identity; cumulative `turn_token_usage` and `thread_token_usage` fields and legacy `event_msg.payload.type=token_count` never add consumption. `payload.model` is used per response and remains unknown when absent. Optional Codex `cache_write_input_tokens` is retained only when observed. Cache and reasoning values keep each provider's definitions and are not added into total counters. Unknown values remain unknown; a report with no usage says no data, not zero consumption. A partial capture can still show known attributable sums, with status alongside them. Provider timestamps drive time filters when present; collection time is labeled when used as a fallback. Context capacity from token_count is a gauge and is never summed.

SQL uses the same transient analytical database: `claude_usage` contains effective request snapshots, `codex_usage` contains effective response usage, and `token_captures` contains usage observations and sanitized capture diagnostics. For example:

```sql
SELECT session, model, SUM(cache_read_input_tokens) AS cache_read, SUM(cache_creation_input_tokens) AS cache_created
FROM claude_usage WHERE capture_status = 'complete' GROUP BY session, model;

SELECT session, model, SUM(cache_write_input_tokens) AS cache_write, SUM(reasoning_output_tokens) AS reasoning
FROM codex_usage GROUP BY session, model;

SELECT provider, provider_version, agenttrace_version, capture_status, COUNT(*) AS observations
FROM token_captures GROUP BY provider, provider_version, agenttrace_version, capture_status;
```

Use `agenttrace sql --schema` to inspect the full table and column definitions. Raw reports and `agenttrace export` retain recorded usage facts and snapshot revisions; sum the effective provider tables instead. AgentTrace stores recognized numeric metrics, bounded model/version labels, offsets and counters. It does not retain transcript paths, prompts, responses or tool output, estimate costs, combine provider totals, or allocate tokens to commands. Codex threads remain separate; existing copied/forked history is baselined at the first eligible callback, and ambiguous cross-thread parentage is not inferred. Source counters can omit work upstream, and a process that cannot run its final hook cannot be observed. Capture status describes parsing and accounting coverage, not a guarantee of billed usage.

**Configuration and command capture policy.** Repository storage and capture policy live in a versioned root `.agenttrace.json`. The default needs no file: it uses local JSONL under `.agenttrace/sessions` and fingerprint-only command capture. For example:

```json
{
  "schemaVersion": 2,
  "storage": { "provider": "jsonl", "path": ".agenttrace/sessions" },
  "capture": { "commandCapture": "fingerprint" }
}
```

Full command text on command starts is an explicit repository choice (`"commandCapture": "full"`). The file is versioned project configuration; review its capture choice before committing it. A manual `--sensitive` flag always reduces capture for that one event. Tool responses, prompts, file contents, transcript paths and raw hook JSON are never persisted.

For SQLite, first set a named local mapping in the operator settings file under LocalApplicationData (`DotNetAiWorkbench/agenttrace-settings.json` by default), then reference only its identifier from repository configuration:

```powershell
agenttrace config storage set team C:\traces\team.db
agenttrace config storage list
agenttrace config show --repo '<absolute path to repository>'
```

```json
{"schemaVersion":2,"storage":{"provider":"sqlite","identifier":"team"},"capture":{"commandCapture":"fingerprint"}}
```

`config storage remove team` removes only the mapping; it never deletes the database. `config show` is read-only and reports the effective destination without opening it. Manual recording, reports, export, SQL, hooks and metrics protection use the same resolved store. Do not copy a physical SQLite path into the repository file.

Schema-1 repository/operator configuration is intentionally rejected. For the one-time manual transition, back up and rename the old operator settings, add a named mapping for each SQLite file you want to keep, edit each repository's `.agenttrace.json` to schema 2 with its provider/identifier and capture choice, run `agenttrace config show --repo <root>`, then start a new native session. Existing records remain in their files; no automatic migration or history rewrite occurs.

Launch from the adopted repository. After the runtime exits, from that same repository run `agenttrace sessions`, identify the recorded native session that is yours, and run `agenttrace report --session <that key>`; if several concurrent sessions make yours uncertain, use `agenttrace report --all` and disclose the uncertainty. For another repository, append `--repo` followed by its actual path. No launch variables are needed; use the `claude:<native session id>` or `codex:<native session id>` keys that `sessions` lists.

**Recording policy.** By default a hook records the command fingerprint with the sensitivity flag, never the command text. Source-local full capture stores the text only on command starts. Manual recording and hooks apply the same policy. Invalid supported configuration and recorder faults produce a sanitized stderr message and exit 1; valid unattributable sessions quietly skip. A contended session-route lock fails with a retry message after at most three seconds, leaving margin within the runtime's five-second hook timeout. Hooks remain synchronous.

**Optional process benchmarks.** Maintainers can measure an exact published executable with fresh disposable processes; this is not routine validation and has no timing assertions. Scenarios cover startup and a Windows empty-process control, quiet skip, JSONL/SQLite first use and existing-store appends, PreToolUse/PostToolUse, a populated 10k-row SQLite file, Claude and Codex-shaped payloads, and changed-CWD/unknown-session routing. The harness verifies event types, counts and destination outside the timed interval. It labels M0053 routing results that are behaviorally different as non-equivalent:

```powershell
pwsh -NoProfile -File ./eng/agenttrace/benchmark.ps1 `
  -Executable '<absolute path to agenttrace.exe>' `
  -WorkDirectory '<absolute disposable work directory>' `
  -Variant 'M0054-native' -Scenario sqlite -Count 20
```

Use the accepted M0053 published apphost with `-Variant M0053-published -SchemaVersion 1` for the old configuration shape. Keep each variant on the same host and inspect median (mean of the middle two for even sample counts), nearest-rank p95, first invocation and individual samples. Results measure direct process launch on this host; native runtime dispatch latency is not inferred. `sqlite-populated` uses Python 3's standard-library SQLite module to seed synthetic rows outside the timer.

The 2026-12-17 C1 run on Windows 11 / Intel i7-8650U measured final Native AOT medians of 24.747 ms for quiet skip, 43.413 ms for an existing JSONL edge and 59.538 ms for an existing SQLite edge (20 fresh processes each). Skip met its provisional 25 ms objective; ordinary JSONL/SQLite medians remain above the provisional 30/50 ms objectives while measured ordinary-hook p95 stayed below 100 ms. The full baseline/candidate samples, verification and latency-stage diagnosis are in [the M0054 benchmark results](docs/research/experiments/M0054/benchmark-results.json) and [latency diagnostic](docs/research/experiments/M0054/latency-diagnostic.json). Managed stage instrumentation and an empty process control are context only; neither yields a subtraction-based dispatch estimate. Real agent dispatch remains unmeasured.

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

`init` creates an ordinary opinionated `.editorconfig` only when the root file is absent. Existing configuration is preserved byte-for-byte; initialization evaluates no project and does not normalize source. C# `normalize` rejects known explicit effective settings that conflict with its fixed custom transformations (for example a preference for `var`, block-bodied methods or two-space indentation) before any restore or source write. The diagnostic identifies the setting, affected source and compatible value. Missing settings are allowed; use `format` for SDK whitespace without this custom-normalization gate. Correct incompatible native preferences in the appropriate project configuration rather than re-running init. Normalize applies the nine custom modernization families, the allowlisted combined SDK phase and final readability layout; IDE0004 and IDE0005 are retired. Both commands also route Razor and adopted Biome sources in scope. `--no-restore` skips explicit C# restore. Mutating runs require a clean Git checkpoint; no `--check` or `--changed`, no implicit commits, and partial edits remain inspectable on failure. JSON success is `{status, mode, changedPaths, notices}`; inspect actual changed paths and the Git diff.

Biome is an explicitly adopted, project-local dependency of the repository being formatted; the workbench does not distribute it. Adopt it once at the repository root and commit the result:

```powershell
dotnet autoformat init --biome
bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10
git add biome.json package.json bun.lock
git commit -m "Adopt Biome formatting policy"
dotnet autoformat format src/app.ts assets/site.css
dotnet autoformat normalize
```

`init --biome` seeds the embedded root `biome.json` only if neither `biome.json` nor `biome.jsonc` exists. Exactly one existing root opts in and is never rewritten or structurally validated by Autoformat; both roots are ambiguous and fail. Biome owns eligibility, ignores, native positive/negative patterns, nested configuration, feature overrides, VCS ignores and size limits. Autoformat passes explicitly scoped tracked regular-file candidates with fixed Workbench exclusions; it does not reproduce Biome's matcher or claim exact native processed counts. The local native executable is required (supported 2.6.x, patch 10 or later; Windows x64 verified, arm64 layout supported but not executed); no download, PATH or Bun execution fallback. `format` calls native formatting only; `normalize` calls native check/write without global `--unsafe`. The seed supplies opinionated JS/TS modernization and import organization, but actual native settings are project-owned. An ignored-only invocation can succeed without changes; native nonzero exit is a failure, and native warnings are retained. The embedded seed enables Markdown formatting, which has previously damaged YAML front matter in a consumer field test. To protect such files, use project-owned native exclusions or disable Markdown formatting in applicable Biome configuration; inspect exact source diffs before committing. Do not run competing mechanical formatters on the same sources.

Line endings follow the platform policy (M0050). In a Git repository, `init` (both modes), `format` and `normalize` first inspect the tracked text once and refuse, before any write, a repository whose effective Windows `core.autocrlf` is not `true`, whose ordinary text is not LF in the index or native in the working tree, or whose `eol` attribute contradicts the platform. The seeds use native newlines, and the embedded Biome template sets `lineEnding` to `auto`. Restore refused files from a clean checkout; the migration steps are in [ENGINEERING](docs/ENGINEERING.md#platform-native-line-endings-m0050). Autoformat never checks out, renormalizes, configures or stages files.

`.razor` components use built-in layout independently of Biome; `.cshtml` is not formatted.

Explicit paths resolve from the repository root, not from the directory you run the command in. Mixed selections run the C# phases first, then the Razor layout, then Biome, under one checkpoint, and a standalone folder run skips `node_modules`. Native Biome diagnostics are printed as notices; a clean run prints none. Native execution was verified on Windows x64 only; the arm64 layout is resolved but was not executed.

### Razor components (.razor)

`dotnet autoformat normalize` (and `format`) lays out explicitly selected or discovered tracked regular `.razor` files (including `_Imports.razor`) with the Razor parser of the consumer's installed .NET SDK, selected from `dotnet --info` (exactly one base path, version-consistent, with the compiler, utilities and Roslyn files present). The SDK is selected from the consumer repository root and discovered lazily when a selected Razor source requires parsing; and C#-only or Biome-only runs never do. A failed discovery or host initialization is retried once with fresh discovery; a second failure stops the run with both reasons and no changes. The Razor pass runs after the C# phases and before Biome, inside the same checkpoint.

The layout is structural only: tag attribute separators, element and control-flow headers and braces, directive spacing, and embedded C# inside `@code` and `@{ }` blocks (syntax-only Roslyn formatting with the fixed Allman, four-space policy). Attribute values, comments, the bodies of `pre`, `textarea`, `script` and `style` (their descendant tags included), explicit `<text>` and `@:` literal islands, mixed text adjacency, and explicit `@( )` expressions in mixed or opaque regions are protected byte-for-byte. Ordinary structural sibling whitespace may change. Explicit expressions inside a text-only element receive internal spacing only. Proposed edits are verified by an independent reparse, structural signature and protected-span comparison before publication; an inconsistent plan is rejected before writing.

A `.razor` file is skipped with its position when the SDK parser reports an error, and the rest of the selection continues. The adapter enables the SDK's modern Roslyn tokenizer explicitly, without evaluating projects. The demonstrated multi-line raw-string sample must parse and retain its literal bytes while independent markup formats; conditional C# regions remain protected without resolving project symbols. A6 runtime verification passed; the earlier legacy-tokenizer raw-string skip is historical evidence. `.cshtml`, component extraction, organizing usings, and any Razor file whose encoding is not UTF-8 (with or without BOM) or UTF-16 LE/BE with BOM are not formatted. Autoformat never writes a Razor file when a selected source or an applicable `_Imports.razor` in its ancestry (up to the Git root) contains a valid `@preservewhitespace true` directive; the run stops before any mutation. Set that directive to `false` or remove it deliberately, then rerun.

## Hygiene (dormant)

Hygiene is not currently used and is excluded from active solution builds, routine tests, release preparation, publication and local deployment. Source, tests, [previous lifecycle guidance](docs/HYGIENE-DORMANT.md) and the explicit `eng/hygiene/validate.ps1` development entrypoint remain. Resumption requires an explicit owner decision and assessment of the [Roslyn hosting risk](docs/research/HYGIENE-ROSLYN-HOSTING.md).

## Release Versions and Publication

Optional NuGet distribution is separate from local deployment. Maintainers may explicitly prepare and publish the two active packages (`DotNetAiWorkbench.Autoformat.Tool` and `DotNetAiWorkbench.AgentTrace.Tool`) with one shared version. Hygiene is not packable or registered. Preparation is local and never publishes, tags or creates a release:

```powershell
.\eng\release.ps1 -List
.\eng\release.ps1
.\eng\release.ps1 -Stable
.\eng\publish.ps1 -Manifest <candidate-manifest-path> -Source <feed>
.\eng\publish.ps1 -Manifest <candidate-manifest-path> -Source <feed> -Stable
```

`eng/release.ps1` prepares a prerelease candidate by default; `-Stable` is the only way to prepare the suffix-free version. Each candidate is built from a clean checkout, tested, packed into a new directory under `artifacts/release/candidates/`, qualified by installing each exact package in isolation, and recorded in `manifest.json`. `eng/publish.ps1` publishes only that qualified candidate to the single feed named by `-Source`, requires `-Stable` for a stable candidate, and resumes safely after a partial publication. Remote credentials come from `WORKBENCH_NUGET_API_KEY` and are never stored. The operator procedure, statuses and recovery rules are in [Engineering](docs/ENGINEERING.md#m0035-unified-workbench-release). Install or update a package only by explicit operator action, with the exact approved common version, package ID and trusted source. For example, for an intentionally separate tool path use `dotnet tool install --tool-path <tool-path> DotNetAiWorkbench.Autoformat.Tool --version <workbench-version> --add-source <trusted-feed>`. Use `dotnet tool update` with the same scope and exact version to update an existing package installation. Do not mix package commands with a local deployment on the same effective PATH. The executables never check feeds or update themselves. Do not use floating prerelease versions or arbitrary package feeds.

## Planning and Semantic Rule Development

The pre-1.0 planning policy is in [Project Guidance](docs/PROJECT-GUIDANCE.md), with the rationale in [Semantic Rule Portfolio Strategy](docs/research/SEMANTIC-RULE-PORTFOLIO-STRATEGY.md). Rule development favors broad agent-implemented candidate portfolios followed by consolidation; it does not preserve experimental rule contracts for compatibility. Deterministic candidate and handoff contracts are tested, but invented fixed-label LLM judgments are not treated as repeatable semantic regression tests.

## Planning for workbench usage

The provider's [planning extension](docs/planning-extension/EXTENSION.md) explains when and how planners prescribe existing workbench operations in a consumer milestone. It is declarative Markdown for Agentic Project Guides 1.2.0, not executable integration. When a project explicitly adopts it, copy the file at an approved provider commit to `.guide/extensions/dotnet-ai-workbench/EXTENSION.md`, record that commit and any local modifications in its provenance, and add `{"id":"dotnet-ai-workbench","version":"0.4.0"}` to the project's schema-2 `planningExtensions` array in `.guide-profile.json`. Preserve existing registrations. Select tool scopes and local skills during adoption. The planner resolves the extension into ordinary milestone authority and concrete prompt instructions; the implementer uses the tools directly. No automatic activation, installer or registry.

## Self-Contained Agent Skills

Each executable carries one canonical, portable [Agent Skills](https://agentskills.io/specification) `SKILL.md` describing when and how to use it. The skill is embedded in the executable, so no separate skill package, registry or source checkout is needed. The same bytes are served by two commands:

```powershell
dotnet autoformat skill show
dotnet autoformat skill sync --target .agents/skills
agenttrace skill show
agenttrace skill sync --target .agents/skills
```

- `skill show` writes the exact `SKILL.md` UTF-8 bytes, frontmatter included, to stdout. It reads and writes no files, needs no Git repository or network access, and creates no Autoformat policy, Hygiene state or AgentTrace store.
- `skill sync --target <skills-root>` creates or updates `<skills-root>/<skill-name>/SKILL.md`. `--target` names the parent skills directory, not a skill folder. Relative paths resolve from the current directory, and absolute paths are accepted. The tool never guesses an agent or home directory.
- Active skill names are `dotnet-autoformat` and `dotnet-agenttrace`. The dormant Hygiene skill remains in source. Each sync also writes `.workbench-skill.json`, a small ownership record holding the owning tool and the SHA-256 of the installed `SKILL.md`.
- Repeating a sync on a current installation changes nothing (`unchanged`). An older installation whose `SKILL.md` was never edited is updated (`updated`). An unowned, byte-identical skill is adopted (`adopted`) by writing only the ownership record.
- A locally edited skill, or an unowned or differently owned skill with the same name, makes sync fail with exit code 3 and changes nothing. Inspect the target, then rerun with `--force` to replace only that skill's `SKILL.md` and ownership record. Sibling skills and unrelated files in the same folder are preserved.
- Symbolic links and junctions at the skill directory or its managed files are refused. An invalid target or a file in the way exits with code 2.

Skill distribution is intentionally limited to these embedded skills. There is no skill registry, agent auto-detection, global installation, background synchronization or executable plugin/hook. The planning extension above is a separate, explicitly adopted Markdown document. Installing a skill is an explicit local write to the target you name.

## Deferred Work

Hygiene resumption, broader validation performance optimization and public package release are separate assignments. No hosted CI/workflow or provider integration is implied.
