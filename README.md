# .NET AI Workbench

This repository keeps the historical GitHub name `carlrabbit/dotnet-ai-code-hygiene` and builds the `DotNetAiWorkbench.slnx` monorepo. The workbench provides three commands: `dotnet autoformat` (mechanical C# formatting), `dotnet hygiene` (transitional semantic review and repository lifecycle), and `agenttrace` (local event recording). Hygiene delegates formatting to Autoformat. The three tools share one workbench version. Supported development environments use Windows 11, PowerShell 7, Git and the .NET 11 SDK.

The normal distribution mechanism is a local deployment from committed source. NuGet packages are the fallback distribution mechanism and the intended route for a proper public release; preparation is explicit; the tools never discover or install updates to themselves.

## Local workbench setup

### Configure the workstation once

Choose an ordinary local, user-owned directory for the workbench source clone and a separate local installation root outside all source and consumer worktrees. Clone the [workbench repository](https://github.com/carlrabbit/dotnet-ai-code-hygiene) into the chosen source directory (or use an existing checkout). In PowerShell, replace the two placeholders below with your own absolute paths. Do not copy these values into a project repository, shared document or issue.

```powershell
$env:WORKBENCH_SOURCE = '<absolute path to workbench checkout>'
$env:WORKBENCH_HOME = '<absolute path to local installation root>'
```

Set these two variables in your user environment if they should persist across shells. The installation root must be absent, empty, or already owned by the workbench. Use a normal local directory, not a network share or redirected junction. No administrative install is needed. This is a trusted local developer installation, not a tamper-resistant package manager. Choose and maintain the root yourself; the workbench never changes your persistent environment or PATH.

From a clean committed source checkout, build and explicitly activate the first deployment:

```powershell
& (Join-Path $env:WORKBENCH_SOURCE 'eng/deploy.ps1') -Activate
$env:Path = "$(Join-Path $env:WORKBENCH_HOME 'bin');$env:Path"
& (Join-Path $env:WORKBENCH_SOURCE 'eng/status.ps1')
```

The PATH assignment affects only this PowerShell process and its children. To make the commands available in future independent shells, add the resolved installation's `bin` directory to your user PATH using Windows environment settings and open a fresh shell. Keep actual paths local.

### Use the workbench from any consumer repository

From the consumer repository, verify command resolution before doing mutating work:

```powershell
dotnet autoformat --build-info
dotnet hygiene --build-info
agenttrace --build-info
```

All three should report the same deployment ID, full source revision and workbench version. Each also provides `--help` and the scalar `--version`. No copy of the workbench source, executable, or tool manifest is required in a consumer repository. Project-local configuration and optional synchronized agent skills remain local to the consumer.

For a milestone, pin the effective deployment before work begins:

```powershell
& (Join-Path $env:WORKBENCH_SOURCE 'eng/use.ps1')
dotnet autoformat --build-info
```

Record the deployment ID and source revision in the milestone handoff or existing AgentTrace notes. The selection applies to this shell and its child processes. If your agent executes commands in independent shells, set the same revision in each shell or provide the environment to the agent process before starting it. Do not assume one command's environment survives a separate invocation. An explicit but invalid revision fails rather than falling back to another tool. The ordinary commands below are then available from the consumer directory.

### Deploy a newer revision or roll back

Update the workbench source checkout deliberately through the normal Git workflow, and ensure it is clean. Deployment does not fetch, switch branches, increment versions, pack, publish, or run release qualification. The following commands build a complete candidate, inspect it and explicitly select it:

```powershell
& (Join-Path $env:WORKBENCH_SOURCE 'eng/deploy.ps1')
& (Join-Path $env:WORKBENCH_SOURCE 'eng/status.ps1')
& (Join-Path $env:WORKBENCH_SOURCE 'eng/activate.ps1') -Revision '<candidate deployment ID>'
```

The deploy command returns a new deployment ID. The default does not change until activation. `-Activate` on deploy combines these two explicit steps. Activation is an operator decision; it does not change already-pinned sessions or running processes. To roll back, run the same activate command with a previous complete deployment ID. A failed build or activation leaves the previous default unchanged. Old deployments are not automatically deleted. Activate serially as the operator. Compatible installed launchers are reused unchanged across source checkouts and hotfix deployments; they are not rebuilt on ordinary deploys.

### Fix a workbench defect during a consumer milestone

An implementer may correct an unambiguous workbench defect or a narrow gap within already settled policy. Create a separate branch/worktree of the workbench, implement the correction there, run focused workbench checks and commit the correction. Keep consumer source and workbench changes in separate repositories and PRs. For example, from the configured workbench checkout, choose an unused local worktree path outside the installation and consumer worktrees:

```powershell
$hotfix = '<absolute path to separate hotfix worktree>'
git -C $env:WORKBENCH_SOURCE worktree add -b fix/<topic> $hotfix <approved-workbench-commit>
# Implement, validate and commit the correction in $hotfix.
& (Join-Path $hotfix 'eng/deploy.ps1')
& (Join-Path $env:WORKBENCH_SOURCE 'eng/use.ps1') -Revision '<hotfix deployment ID>'
```

Replace the branch topic, base commit and returned deployment ID with actual values. Continue in the consumer repository in the pinned shell. If necessary, explicitly synchronize relevant existing skills using the selected tools; never overwrite local edits automatically. Rerun the affected consumer task and checks, submit the separate workbench PR, and disclose that PR and effective deployment ID in the consumer handoff. New policy, architecture or unclear behavior requires a planner decision. Do not use `-Activate` for an unreviewed hotfix, and do not activate a shared default merely because a PR was merged.

To leave the override and use the current default:

```powershell
& (Join-Path $env:WORKBENCH_SOURCE 'eng/use.ps1') -Clear
```

### Diagnose command conflicts and migrate an existing installation

Old global tools, explicit tool paths, or ancestor local manifests may resolve before the intended command. Inspect resolution from the actual consumer directory:

```powershell
& (Join-Path $env:WORKBENCH_SOURCE 'eng/status.ps1')
Get-Command dotnet-autoformat,dotnet-hygiene,agenttrace -All -ErrorAction SilentlyContinue
dotnet tool list --global
dotnet tool list --local
dotnet autoformat --build-info
dotnet hygiene --build-info
agenttrace --build-info
```

Inspect ancestor manifests and any previously configured tool paths too; a PATH listing alone does not establish which command `dotnet` actually runs. Compare with the intended launcher directly:

```powershell
& (Join-Path $env:WORKBENCH_HOME 'bin/dotnet-autoformat.exe') --build-info
& (Join-Path $env:WORKBENCH_HOME 'bin/dotnet-hygiene.exe') --build-info
& (Join-Path $env:WORKBENCH_HOME 'bin/agenttrace.exe') --build-info
```

If an older installation shadows the launcher, correct your user PATH or explicitly uninstall only the conflicting workbench package in its original scope. For example, if the global listing shows the old Hygiene package, an authorized operator can run `dotnet tool uninstall --global DotNetAiCodeHygiene.Tool`. For a local manifest use `dotnet tool uninstall --local <workbench-package-id> --tool-manifest <manifest-path>` only after confirming the manifest and reviewing its change; for a tool path use `dotnet tool uninstall --tool-path <old-tool-path> <workbench-package-id>`. Preserve unrelated packages and local configuration. Do not remove installations automatically. Use the direct configured launcher until conflicts are resolved. Recheck all three build-info outputs; do not proceed with an unexpected revision.

Missing configuration, missing or invalid deployments and inconsistent launcher metadata are errors with actionable diagnostics. Restore a complete deployment or select a known good one explicitly. For implementation and verification details see [Engineering](docs/ENGINEERING.md#local-workbench-deployment-m0038) and [Architecture](docs/ARCHITECTURE.md#local-workbench-deployment-architecture).

## Local AgentTrace

`agenttrace` is an independent local append-only event recorder. It has no agent hooks, process runner, transcript/model integration, MCP client, background service, or Autoformat/Hygiene dependency. The caller chooses a shared work key and optional actor key; lifecycle markers do not register or gate sessions:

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

`init` establishes or validates Autoformat's fixed .NET 11 mechanical EditorConfig policy and does not normalize source. Default mode and `normalize` apply the nine opinionated modernization families and readability layout, run SDK style and whitespace passes, then reapply final syntax layout. Source-local retain exceptions are respected throughout. `format` remains SDK whitespace-only. Mutating runs perform one explicit dependency restore per batch root before formatting; pass `--no-restore` to skip that restore explicitly. Every formatter invocation mutates source in place; `--check` and `--changed` are rejected. Autoformat has no check-only command because a simulated formatter duplicates SDK/project execution and can drift from the real write path. To verify without changing a working repository, run Autoformat in a disposable clean checkout and inspect its Git diff. Autoformat does not read Hygiene profiles, approvals or review state. Mutating runs require a clean Git checkpoint; inspect partial edits after formatter failures. If initialization reports conflicting or malformed policy, resolve the `.editorconfig` ownership conflict without deleting unrelated settings.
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

Skill distribution is intentionally limited to these embedded skills. There is no skill registry, agent auto-detection, global installation, background synchronization, plugin or hook. Installing a skill is an explicit local write to the target you name.

## Deferred Work

`--review-all` remains a bounded inspection request, not exhaustive authorization. No hosted CI/workflow, provider integration, or public package publication is part of this release.
