# Milestone — AgentTrace native Claude Code and Codex hooks

**ID:** M0041-agenttrace-native-hooks
**State:** complete — A1 review corrections delivered (deterministic scope; field testing and release qualification deferred)
**Type:** feature
**Mode:** AI-executed; ordinary PR review, no formal human gate.
**Planning baseline:** main at `b76e06741ae51600762b1c1edf483d4fcf94f72a`; Agentic Project Guides 1.2.0, base + cli-tool. Independent of M0040 / PR #69; preserve both milestone index entries on integration.

## Goal and target capability

Make native Claude Code and Codex hooks first-class recording sources so that ordinary agent activity is traced without repeated manual calls or dependence on instruction retention. Keep the existing event-only recorder, manual CLI, logical sessions, actors, reports and JSONL/SQLite providers. Target the documented local CLI hook protocol, not an exhaustive observability product. The owner explicitly chose deterministic documentation-based verification and subsequent field testing instead of actual model-driven sessions as milestone tests.

## Architecture and invariants

### Normalized model and correlation

Keep start/stop/pause/resume/mark, command-start/end and operation-start/end. Add optional Source (manual, claude, codex; absent historical value means manual) and InvocationId (opaque native correlation key; namespace by native runtime session, and native agent identity if needed to avoid collisions). Do not repurpose Label or require generated handles. Keep manual fingerprint+actor+label pairing and ambiguity disclosure; hook pairs use source+invocation ID within the logical session and event family, independently of command fingerprint or arrival of another identical command. A changed input at completion is not grounds to invent a new start; preserve actual observed start/end fingerprints where available. Do not match manual events to automatic ones. Missing correlation ID: do not guess an exact match; leave the observation unpaired and disclose it. For compaction (no tool ID in documented payload) use existing actor/kind/name FIFO with ambiguity disclosure, scoped to native runtime session; do not generate fake native IDs. Extend operation kinds to nonempty caller-selected names (existing external/mcp remain valid), with documented automatic kinds tool, file-read, file-edit, file-patch, mcp, compaction. No new event family, persistent session registry or generalized adapter/plugin architecture.

Use additive optional fields in existing schema 1 if supported by both stores; inspect SQLite serialization (existing JSON payload) and preserve historical readable events, manual commands, exports and store locks. If a truly necessary persisted schema change is discovered, return the concrete issue to planning before destructive migration. Reports must distinguish hook-observed tool boundaries from agent-declared activity, not assert all activity is agent-reported or exact native process runtime. Preserve repeated-command grouping by fingerprint/actor/label, not per-invocation ID; no new performance dashboard. Unpaired, late, interrupted and ambiguous events remain visible; no synthetic repair or false coverage. Avoid double-counting manual wrappers in hook mode by eliminating the wrapping instruction, not deleting historical records. Hook callback time is the observation timestamp; do not call unattributed gaps model thinking time. Preserve existing metrics behavior for manual CLI; no new metrics framework.

### Ingestion and documented mappings

Add `agenttrace ingest claude` and `agenttrace ingest codex` reading one JSON event from stdin. Two small provider-specific parsers map to shared normalized append/service logic. Never execute commands in payloads, change input/output, approve/deny requests or return agent context. Use the vendor references checked 2026-12-06: [Claude Code hooks](https://code.claude.com/docs/en/hooks), [Codex hooks](https://developers.openai.com/codex/hooks) (redirects to ChatGPT Learn). Contract fields: session_id, cwd, hook_event_name; tool_name, tool_use_id and tool_input for tool edges; tool_response on successful/post events; Claude failure adds error and is_interrupt. Use only documented typed fields; tolerate extra properties and unsupported hook names. Fixtures must be sanitized, self-contained examples of those documented structures, not recorded private transcripts.

| Hook | Mapping |
|---|---|
| SessionStart / SessionEnd | start / stop annotations for native session actor; repeated starts on resume/compact remain annotations, not state gates |
| SubagentStart / SubagentStop | start / stop annotations using documented native agent_id where present; do not infer parent hierarchy |
| PreToolUse | command-start for Claude Bash/PowerShell or Codex Bash, extracting string tool_input.command; all other observed tools become operation-start |
| PostToolUse | corresponding end; Claude success means observed tool completion; Codex post means a tool result arrived, not necessarily native command success |
| Claude PostToolUseFailure | corresponding end, failed or interrupted when is_interrupt is true |
| PreCompact / PostCompact | operation-start/end, kind compaction, name context |

For operations use tool name as name; Claude Read/Edit/Write/MultiEdit map to file-read/file-edit, Codex apply_patch to file-patch even though its input has a command field; mcp__ names map to mcp; otherwise tool. Do not log patch text, file contents or full arguments. Use structured native exit code only if the documented payload explicitly supplies it as a numeric process result; do not scrape arbitrary response or error text. Otherwise ExitCode null, and use status complete for documented Claude success, failed/interrupted for Claude failure, observed-result for Codex post without a reliable outcome. Missing shell command text is not an empty command: record generic tool operation if classifiable, or safely report a skipped malformed event. Hook observation is not complete process monitoring (background returns, missing terminal hooks, cancellations and input rewrites can leave gaps); document that limitation. Do not subscribe to Stop as SessionEnd, permission, prompt, turn, model, interrupt or miscellaneous hooks in this slice. No transcript access. Synchronous short command hooks; do not use async ordering assumptions.

### Routing and privacy (binding)

User-level registration is explicit operator opt-in, but it must not write trace files in unrelated repositories. Hook ingestion locates the nearest Git root (including worktree .git file) from documented payload cwd; outside a repository quietly skip. Automatic recording is enabled for an adopted repository with a valid root .agenttrace.json or a root .gitignore entry explicitly covering .agenttrace/ (accept .agenttrace/, /.agenttrace/, and .agenttrace/sessions/ variants; use simple documented recognition, not a general gitignore engine). If neither exists, skip without creating storage. Adoption with default storage adds the root ignore entry; configured local stores must be ignored or external per existing project authority. No repository-local runtime hooks or automatic repo changes. Existing manual --repo semantics remain unchanged. Use root selected for each observed callback; if a runtime switches repositories mid-invocation, missing counterparts are honest gaps; no cross-repository routing database. For consistent logical session/actor use inherited AGENTTRACE_SESSION and AGENTTRACE_ACTOR set before runtime launch, if nonempty; otherwise session = source + ':' + native session_id and actor = source + ':' + native session_id (subagent adds native agent_id when provided). Explicit actor is logical attribution, not correlation namespace. Both adapters use same routing; no mandatory agent initialization or persistent mapping. Document launch examples for PowerShell, native-session fallback and report discovery. For a resumed or separate session use same explicit milestone key if desired; native IDs stay in correlation key. Hook CLI requires documented native session ID and cwd for supported events. No generated session IDs.

Because automatic capture cannot depend on the agent flagging secrets, default hook shell recording is fingerprint-only with Sensitive=true (manual --sensitive unchanged). An explicit inherited AGENTTRACE_CAPTURE_COMMANDS=1 opts into full command-start text for that launched runtime; default/other values remain fingerprint-only. This is deliberately a simple operator policy, not heuristic redaction. Command end stores fingerprint only when available; correlate by native ID even if unavailable. Never persist raw hook JSON, tool responses, error strings, prompts, file contents, transcript paths, credentials or arbitrary tool arguments. Diagnostics identify provider/event and generic cause without echoing payload or secrets. No stdout for successful/skipped ingestion, no decision JSON, and never exit 2 from ingest (the current generic Catch returns 2, which can block both runtimes); use exit 0 on success/skip and nonblocking exit 1 with concise sanitized stderr on malformed supported input or recorder failure. Nonblocking recorder failure is not product failure. Other CLI error behavior stays unchanged. Protect existing metrics destinations; ingest should not enable metrics implicitly.

### Registration

Add `agenttrace hooks install claude|codex`, `agenttrace hooks status claude|codex`, and `agenttrace hooks uninstall claude|codex`. Default paths: Claude user settings under CLAUDE_CONFIG_DIR if set, otherwise user home .claude/settings.json; Codex CODEX_HOME if set, otherwise user home .codex/hooks.json. Provide an explicit --config <absolute file> override for disposable fixtures and non-default user setups, not a search across scopes. Claude and Codex JSON use hooks object, event arrays, matcher groups, command handlers. Install a dedicated group per mapped event (all tools, omit matcher); handler command exactly 'agenttrace ingest claude' or 'agenttrace ingest codex', type command, timeout 5 seconds; use documented Windows-compatible command resolution through existing PATH, no script or extra interpreter. Register only events in mapping table, with PostToolUseFailure Claude-only. Synchronous, no decision or blocking-failure option. Native runtime trust/approval remains operator responsibility; never bypass trust or alter permissions, config.toml, managed settings, unrelated plugin/hook entries, PATH or launchers. Document that status reports registration, not runtime trust or live hook availability. If Codex uses inline hooks instead, operator must reconcile manually; no TOML editing. No auto-registration by deploy, skill sync or agent startup.

Read JSON structurally, preserve unrelated values/groups/handlers; formatting may change. Own only exact generated dedicated groups; idempotent install adds missing groups, uninstall removes only exact owned groups, preserves unrelated fields and even empty pre-existing user containers where practical. If command matches ours in a customized group or an unexpected shape is encountered, report conflict rather than overwriting/removing it; status distinguishes complete, partial, absent, conflict. Invalid JSON or non-object hooks structure: no writes. Write changed content via existing same-directory atomic replace approach (or simple equivalent); no change if already satisfied, no elaborate concurrent configuration system. Preserve existing file if modification fails. Creating missing user config parent/file is permitted only on explicit install. Do not mutate actual operator settings during implementation/validation; fixture override or isolated home only. No uninstall of other hooks, no package/plugin registration.

## Scope and exclusions

In scope: event metadata, matching/projection, two documented ingress mappings, adopted-repository and inherited session/capture selection, explicit user hook registration lifecycle, minimal reporting adjustments, focused deterministic tests and consumer workflow documentation. Out: full event taxonomy, permission/turn/model tracking, custom agent runtime, process runner, raw payload store, daemon, dashboard, schema migration absent demonstrated need, runtime installs, actual operator config edits, live agent runs or model-driven durable tests, other Workbench tools and releases.

## Acceptance and material obligations

- **AC-01:** Preserve manual recording, JSONL/SQLite stores and historical events; add source attribution and exact native invocation correlation, with truthful mixed-source reports.
- **AC-02:** Implement documented Claude Code hook ingestion, including shell success/failure, generic tool operations, lifecycle and compaction.
- **AC-03:** Implement documented Codex hook ingestion, including shell and generic tool operations, lifecycle and compaction, with unknown outcomes represented honestly.
- **AC-04:** Resolve logical session, actor, repository and capture policy automatically and consistently; keep sensitive payloads and unrelated repositories out of traces.
- **AC-05:** Provide explicit user-level hook installation, status and removal for both runtimes, preserving unrelated configuration and never changing agent decisions.
- **AC-06:** Deliver deterministic documented-payload and disposable configuration/store verification, with no live agent session dependency.
- **DOC-01:** Reconcile active AgentTrace help, skill, engineering/specification, README and provider planning extension with hook-first and manual workflows; document operator field-test procedure.

## Execution obligation ledger

**Ledger:** `.execution/M0041-agenttrace-native-hooks.md`. All effective IDs seeded before ready; update as delivered, do not redefine scope.

## Validation

Use existing `eng/agenttrace/validate.ps1` with class selectors during work, once without selector near completion. No model invocation, credentials, Claude/Codex executable or live agent session required. Deterministic fixtures derive from referenced vendor documentation and are independent of installed runtime versions. Retain existing manual CLI and store tests.

- Documented payload cases: each provider shell pair, Claude failure/interruption, Codex post without exit code, same command concurrently with reversed ends, missing native ID/end, other tool/MCP and patch vs shell, session and compaction/subagent lifecycle. Assert exact normalized source, family, status, correlation and no invented exit code, not just count. Include a payload with secret-like sentinel in command, response, error, patch and transcript; inspect persisted JSONL/SQLite records and stderr/stdout for absence under default capture; explicit capture exposes only command-start text. Use synthetic data only. 
- Route from payload cwd (not recorder process cwd), compare adopted/unadopted Git roots, configured SQLite vs default JSONL, worktree root and no-repository case; explicit inherited keys vs native fallback across providers and sessions; malformed payload and unknown event do not block (no exit 2, no decision output). Exercise actual source CLI stdin/exit behavior once per provider in disposable Git fixtures, not a mocked runtime. Existing manual mode regression across both stores and mixed-source pairing.
- Registration: use temporary configuration path/home containing unrelated hook and setting, install twice (second byte-identical), status, remove only owned groups; malformed input and customized conflicting handler preserve bytes; check exact event groups and nonblocking configuration. Verify no real home configuration changes. Native hook trust and command dispatch are field-test items, not simulated claims.
- Verify report/export truth for mixed manual+hook observations, repeated commands, missing/ambiguous ends. No expanded benchmark or independent report framework.

**Execution and verification feasibility:** Windows 11 / PowerShell 7 / .NET 11 / Git configured AI-executed workstation documented in profile and prior implementation evidence. Checked repository source, existing CLI/service/store model and validator; vendor hook reference schemas checked, real hook behavior not verified. Implementation uses existing C# JSON, CLI, storage and deterministic fixture infrastructure. Routine preflight: verify SDK/Git/PowerShell and run existing focused AgentTrace validator; no native runtime availability requirement. Real CLI stdin and actual stores/config files are executable locally without external services. If essential SDK/test prerequisite missing, report actual blocker; no provisioning. Stop only for material persisted compatibility issue or documented protocol contradiction that invalidates a settled design; continue independent work. No model-driven session acceptance or durable live-runtime tests per owner. Later operator field test explicitly installs/trusts hooks on chosen workstation, launches each runtime in adopted repo, executes ordinary work, inspects report and reports gaps. This is post-milestone learning, not an acceptance gate. No release qualification or deployment required.

## Documentation and other obligations

Planner-authored direction in this milestone supersedes M0039 manual-only restriction for this capability. Update active AgentTrace skill, CLI help, README, relevant specs/architecture/engineering and provider extension to distinguish automatic vs manual recording. Bump provider extension to 0.2.0; consumers opt in explicitly, no retroactive obligation or automatic update. For configured hook mode planner supplies session/actor launch context when practical, otherwise runtime fallback, no manual per-command wrapping or duplicate lifecycle calls; manual mode retains direct recording and final report inspection, with gaps truthful and nonblocking. Operators configure hooks explicitly, approve runtime trust normally, and can remove them. Document default fingerprint-only policy and explicit full-command opt-in, adoption/ignore requirement, supported mapping and field-test instructions. No product repository integration scripts. Workbench itself has no registered extension; no tracing operations imposed on this milestone.

## A1 — Review corrections (2026-12-06)

State: complete. Review baseline `746ebfbe99c70fdc9baa60329e00593c76230e3b`. Preserve the original implementation and historical completion evidence below. Three narrow corrections and integration reconciliation are required before acceptance.

- **AC-02 / AC-03:** Exclude straightforward direct AgentTrace CLI shell invocations from hook ingestion on all applicable tool edges. Recognize a leading standalone executable token `agenttrace` or `agenttrace.exe` (case-insensitive on Windows), including a quoted executable or literal absolute executable path and PowerShell's leading call operator `&`. Skip only simple invocations; compound commands, shell wrappers and ambiguous syntax remain observed. Do not build a shell parser, scan arbitrary arguments for the name or exclude other executable names. Use the same recognition on pre/post/failure edges before storing/fingerprinting. Document the narrow boundary. Add deterministic fixtures covering both providers, both capture modes, applicable failure edges, direct quoted/path variants, and ordinary commands mentioning agenttrace or similarly named executables. No runtime test.
- **AC-01:** Add source attribution to every hook-observed timeline event and unmatched command/operation entry, retaining manual-only report wording. Reuse existing helpers. Verify mixed-source lifecycle, paired and unpaired events and source-specific output in focused deterministic tests. No report redesign.
- **DOC-01:** Planner supplies the corrected provider extension, embedded skill and README in this amendment. Hook-first mode observes runtime lifecycle, shell and tool events automatically; no duplicate manual lifecycle calls. Optional milestone marks and deliberate manual annotations remain. Inspect available report before completion; a missing runtime stop before reporting is expected. Preserve manual fallback and existing session routing. The implementer preserves these texts when reconciling with main.
- **Integration:** merge current main into this PR branch, preserving M0040's accepted formatter behavior, documentation, index and project guidance as well as M0041. Do not merge the PR itself. Resolve shared docs semantically rather than selecting one side. No changes to M0040 code or scope.

Validation: run affected AgentTrace tests (complete existing AgentTrace validator once after corrections), agent skills validator and README validator. Preserve the earlier actual test evidence as historical, record new results separately. No full workbench suite, qualification, real hook installation, live sessions, deployment or new architecture. Reconcile reopened AC-01, AC-02, AC-03, AC-06 and DOC-01; retain AC-04 and AC-05 evidence unless integration materially affects them.

### A1 completion

**Outcome:** COMPLETE for the A1 review corrections (deterministic scope). Delivered on PR #70 (`planning/m0041-agenttrace-native-hooks`); not merged. Real-world verification remains deferred and is not a blocker.

**Corrections**

- Straightforward direct AgentTrace CLI invocations are excluded from hook observation on PreToolUse, PostToolUse and Claude PostToolUseFailure shell edges, before fingerprinting. The contract in `NativeHookIngestion.cs` recognizes an optional leading PowerShell call operator `&`, then a bare or quoted `agenttrace` or `agenttrace.exe` (case-insensitive on Windows), or a fully qualified path ending in those names. Compound, redirected, piped, substituted or multi-line text stays observed. Arguments are never scanned, no shell parser was introduced, and no other executable names are excluded.
- Hook-observed unmatched command and declared-operation entries, and hook-observed command and lifecycle timeline entries, carry `hook-observed <source>` through the existing `HookTag` helper. Manual wording is unchanged.
- The planner's README, embedded skill and provider extension texts were preserved. The README states the direct-invocation boundary.

**Integration**

- `origin/main` merged into the PR branch. Shared conflicts in `docs/MILESTONES.md` and `docs/PROJECT-GUIDANCE.md` were resolved by keeping the M0040 and M0041 sections in order. No M0040 code or scope changed.

**Regression tests (A1, new)**

- `DirectAgentTraceInvocationsAreSkippedOnEveryShellEdgeForBothProviders`: quoted, path, `&`, single-quoted, padded and bare variants are skipped on pre, post and Claude failure edges for both providers.
- `ComparableOrCompoundShellTextStaysObservedOnBothProviders`: look-alike names, compound, redirected, piped and multi-line text, relative paths and malformed quoting stay observed; explicit capture exposes compound command text.
- `DirectInvocationSkipLeavesSurroundingCommandsPairedByInvocation`: a skipped direct invocation does not disturb invocation pairing of surrounding commands.
- `ReportAttributesHookObservedEntriesAndKeepsManualWordingUnchanged`: mixed-source unmatched, lifecycle and timeline entries, with manual wording unchanged.

**Validation (A1 results, recorded separately from the historical evidence above)**

- `eng/agenttrace/validate.ps1`, complete run once after corrections: 31 passed, 0 failed (EventRecorderTests 17, NativeHookTests 14).
- `eng/agentskills/validate.ps1`: 36 passed, 0 failed.
- `eng/validate-readme.ps1`: passed.
- No live agent session, hook installation into user configuration, deployment, full workbench suite or release qualification was run.

**Ledger:** AC-01, AC-02, AC-03, AC-06 and DOC-01 reconciled to complete, with original evidence retained. AC-04 and AC-05 are unchanged.

## Original implementation completion note (historical, before A1)

**Outcome:** COMPLETE for the deterministic scope. All seven ledger obligations (AC-01 to AC-06, DOC-01) are reconciled as complete in `.execution/M0041-agenttrace-native-hooks.md`. Delivered on PR #70 (`planning/m0041-agenttrace-native-hooks`); not merged.

**Delivered functionality**

- Event model: additive optional `source` (absent means manual; `claude`/`codex` for hook observations) and `invocationId` in the existing schema 1 record. Operation kinds accept any nonempty caller-selected name; `external` and `mcp` remain valid. Manual fingerprint, actor and label pairing is unchanged. Hook pairs correlate by exact native invocation within the logical session and event family and never match manual events. A missing native ID stays unpaired and visible. Compaction, which has no tool ID, pairs first in, first out by actor, kind and name inside the native-session scope.
- Ingestion: `agenttrace ingest claude|codex` reads one documented payload from stdin, prints nothing on success or skip, exits 0 on success or skip, exits 1 with a sanitized stderr message on malformed supported input or recorder failure, and never exits 2 or emits decisions. Claude registers SessionStart, SessionEnd, SubagentStart, SubagentStop, PreToolUse, PostToolUse, PostToolUseFailure, PreCompact and PostCompact. Codex registers the same set without PostToolUseFailure. Shell commands are Bash (both runtimes) and PowerShell (Claude) with a string `tool_input.command`; Read maps to file-read, Edit, Write and MultiEdit to file-edit, `apply_patch` to file-patch, `mcp__` names to mcp, and everything else to tool. Claude success is `complete`, Claude failure is `failed` or `interrupted` from `is_interrupt`, and Codex PostToolUse is `observed-result`. Exit codes are always null, and durations are never taken from payloads.
- Routing and policy: the nearest Git root (`.git` directory or worktree file) of the payload `cwd` is used for each callback. A repository is adopted by a valid root `.agenttrace.json` or a root `.gitignore` entry covering `.agenttrace/`. Session and actor come from inherited `AGENTTRACE_SESSION` and `AGENTTRACE_ACTOR`, otherwise `<runtime>:<native session>` (with the native agent ID appended for subagents). Commands are fingerprint-only with `Sensitive=true` unless `AGENTTRACE_CAPTURE_COMMANDS=1`, and then only command starts carry text. Tool responses, errors, prompts, file contents, patch text, transcript paths and raw payloads are never persisted.
- Registration: `agenttrace hooks install|status|uninstall claude|codex [--config <absolute file>]`. Defaults are `CLAUDE_CONFIG_DIR\settings.json` (or `~\.claude\settings.json`) and `CODEX_HOME\hooks.json` (or `~\.codex\hooks.json`). Only exact dedicated groups are owned: no matcher, one `command` handler, `agenttrace ingest <runtime>`, timeout 5. Install is idempotent and leaves a satisfied file byte-identical. Customized or duplicate handlers, invalid JSON and unexpected `hooks` shapes are reported as conflicts and never written. Writes use a same-directory temporary file and atomic replacement. Status reports `complete`, `partial`, `absent` or `conflict` and states that it does not verify trust or live execution.
- Reporting: hook-observed and agent-reported activity are labeled in matched commands, operations and the timeline. A source summary and hook-specific duration and trust notes appear only when hook events exist, so manual-only reports keep their historical wording.
- Documentation: embedded `SKILL.md` (hook-first with manual fallback), CLI help, README "Hook-first recording" operator procedure with field-test steps, ARCHITECTURE and ENGINEERING paragraphs, PROJECT-GUIDANCE status, and provider planning extension bumped to 0.2.0. The README registration example and `eng/validate-readme.ps1` were moved to 0.2.0 together. Milestone index updated.

**Validation (actual results, all on the workstation)**

- Preflight, before changes: `eng/agenttrace/validate.ps1 -Class EventRecorderTests -Method ModelProjectionUsesExactFingerprintAndKeepsUnmatchedEnd`: 1 passed.
- `eng/agenttrace/validate.ps1 -Class NativeHookTests`: 10 passed (documented-payload mappings, exact pairing, capture and secret absence, routing and adoption, malformed and unsupported input, mixed manual/hook pairing, registration idempotence and ownership, conflicts and invalid shapes, default location environment).
- `eng/agenttrace/validate.ps1 -Class EventRecorderTests`: 17 passed (manual regression across JSONL and SQLite).
- `eng/agenttrace/validate.ps1` (complete AgentTrace suite, run once near completion): 27 passed, 0 failed.
- `eng/agentskills/validate.ps1`: 36 passed (embedded skill text changed).
- `eng/validate-readme.ps1`: passed.

**Known coverage and outcome limitations**

- Codex contracts come from the vendor page at `developers.openai.com/codex/hooks`, which redirects to a non-preapproved mirror; parts of that mirror are model-summarized and were not verified verbatim. Codex hook events, the `hooks.json` shape, `tool_use_id`, and `tool_input.command` for Bash are taken from the mirror and the milestone. The shape of a Codex `tool_response` and any native exit code are not documented, so they are not used.
- Claude Code payloads were checked against the vendor hook reference. The Bash `tool_response` contract has no documented exit-code field, so no exit code is recorded. The PowerShell command field is assumed to be `tool_input.command`, as the milestone states.
- Hook observation is not complete process monitoring. Background returns, missing terminal hooks, cancellations before a hook fires, input rewrites and runtime repository switches are visible as unmatched or unattributed activity, not repaired.
- `duration_ms` in payloads is not used; durations are hook callback timestamp differences.
- Uninstall removes only exact owned groups and leaves emptied event arrays and the `hooks` object in place, since the tool cannot tell which containers pre-existed.
- Adoption, which adds `.agenttrace/` to a repository `.gitignore` or writes `.agenttrace.json`, is a manual operator step; no command performs it.

**Deferred (not milestone blockers)**

- Real runtime verification: installing and trusting hooks in an actual Claude Code or Codex session, runtime dispatch and trust behavior, and the operator field test documented in the README. Runtime behavior was not simulated or claimed here.
- Release qualification: `eng/release/qualify-agenttrace.ps1` and installed-package verification were not updated or run for the hook commands, as the milestone excludes release preparation.

**Final planner documentation review:** Clarified operator-only installation and removal, Codex inline configuration caveat, inherited PowerShell launch context and cleanup, report key discovery, fingerprint-only field-test expectations and mode selection in README, skill, planning extension and project guidance. Removed duplicated A1 heading. Documentation-only; prior implementation validation remains historical, no additional Windows suite run by planner.
