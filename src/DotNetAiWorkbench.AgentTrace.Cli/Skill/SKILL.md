---
name: dotnet-agenttrace
description: Record and analyze agent session events with the agenttrace CLI, a local append-only log that never runs the commands it records. Use for command and operation timing, failures, activity coverage, session comparisons, filtered reports or custom SQLite queries, as well as recording outcomes and lifecycle notes. Native Claude Code and Codex hooks record shell and tool activity automatically when installed; manual recording covers every other runtime.
---

# agenttrace

`agenttrace` (tool package `DotNetAiWorkbench.AgentTrace.Tool`) appends events to a local, append-only store. It never executes a recorded command, changes an agent decision, or connects to a model or MCP server. Native token accounting reads only the transcript path named by an eligible provider hook and retains allowlisted counters and bounded provenance; it does not retain transcript content or paths. Other records describe events the agent reports or events observed at documented native hook callbacks.

Use the existing CLI directly while carrying out your agent session. This is an operational instruction, not a product integration task. Do not create tracing scripts, wrappers, instrumentation or dependencies. Do not trace the recorder's own calls.

Use `agenttrace --build-info` to diagnose the executing workbench build. Ordinary work uses the installed default; no version selection is required. For setup or explicitly authorized workbench development, see [Workbench operating instructions](https://github.com/carlrabbit/dotnet-ai-code-hygiene#local-workbench-setup).

## Recording mode

- **Hook-first (preferred when available).** When the assignment uses hook-first mode in an adopted repository and the operator has installed and trusted the hooks for your runtime, shell commands and tool operations are recorded automatically at the documented native hook boundaries. Do not repeat `command start`, `command end`, or `operation` calls for those actions; that would duplicate them. Runtime lifecycle events are automatic; do not manually duplicate them with `start` or `stop`. Use optional marks for milestone outcomes and explicit annotations only for genuinely unobserved activity. Do not switch to per-command manual recording just because a gap is suspected; report the gap.
- **Manual (fallback).** For an unsupported or unconfigured runtime, record every command yourself as described below. Hook status (`agenttrace hooks status claude` or `agenttrace hooks status codex`) reports registration only; it does not prove runtime trust or live hook execution. Do not install or change runtime hooks or their configuration as part of ordinary work. For operator setup see [Hook-first recording](https://github.com/carlrabbit/dotnet-ai-code-hygiene#hook-first-recording).

## Keys

- `--session <key>` groups the events of one unit of work, for example `PR-45`. Choose it deliberately and reuse it. Hook recording uses the runtime's native session key, `<runtime>:<native session id>`, which `agenttrace sessions` lists.
- `--actor <key>` tells concurrent agents apart. Omit it only when a single actor works in the session. Hook recording uses the native actor: the session key, or `<session key>:<agent id>` for a subagent.
- Keys never gate recording. Lifecycle commands are annotations, not state changes.

## Recording a command manually (manual mode)

1. Before running, record the exact full command text:
   `agenttrace command start --session <key> --actor <key> --command "<exact text>"`
2. Run that same text yourself.
3. Afterwards, record the outcome with the same text byte for byte:
   `agenttrace command end --session <key> --actor <key> --command "<exact text>" --exit-code <n> --status <complete|failed|interrupted|incomplete>`

Supply `--exit-code`, `--status`, or both on `command end`. Pairing uses a deterministic fingerprint of the text plus the actor and an optional `--label`. Give identical overlapping commands distinct labels, because otherwise they pair first in, first out and the report flags the ambiguity. Manual events never pair with hook-observed events.

## Sensitive commands

For a command that may contain secrets, pass `--sensitive` on both start and end. AgentTrace then stores only an unkeyed SHA-256 fingerprint, the sensitivity flag, an optional label and the outcome, never the command text. A hash supports matching only. It does not protect a low-entropy secret from guessing, and the text can still appear in shell history. Never put a secret into a command or a label; this skill does not authorize reading or handling secrets.

Hook and manual command capture share the repository's `.agenttrace.json` policy. Fingerprint-only is the default; set `capture.commandCapture` to `full` to keep text on command starts. Manual `--sensitive` can only reduce capture. Responses, prompts, file contents, transcript paths and raw hook payloads are not stored.

## Other events

- `agenttrace start|pause|resume|stop --session <key> [--actor <key>] [--note <text>]` add lifecycle annotations. Repeated or late calls are valid.
- `agenttrace mark --session <key> --note <text>` adds a timestamped note.
- `agenttrace operation start|end --session <key> --kind <kind> --name <operation-name> [--label <label>]` declare an operation. `external` and `mcp` are the usual manual kinds; any nonempty caller-selected kind is accepted. `operation end` also requires `--status`. Names belong to declared operations, never to commands.

## Reading a trace

Before final reporting, inspect the available report for the actual session in either mode. In hook-first mode no session key was supplied: find the recorded native session with `agenttrace sessions` in the adopted repository and use it only if you can identify it as your own from the recorded activity. If concurrent sessions make your own session uncertain, use `agenttrace report --all` and disclose the uncertainty rather than choosing an arbitrary session. Do not assume the milestone ID is the recorded session. Disclose meaningful gaps; do not reconstruct missing events or manufacture a runtime stop. Continue authorized work if tracing fails.

- `agenttrace sessions [--format text|json]` lists the session keys in the store.
- `agenttrace report [summary|commands|operations|timeline|failures|sessions|gaps|raw|tokens] [--session <key>] [--format text|markdown|json|csv] [--out <file>]` renders an analytical report. Without a selection it uses the most recently active session; `--last`, `--all`, `--today`, `--since`, `--until`, `--actor`, `--detailed` and the other selection options are listed by `agenttrace report --help`. Reports state which sources (claude, codex, manual) the selected records and executions come from, and which activity is agent-reported. Every report is a SQL query over the same transient database that `sql` uses. In `sessions` and `actors`, `events` counts the records that pass the `--command`, `--kind` and `--status` listing predicates, while `context_events` counts the records in the session, time, actor and source scope. `--min-duration` applies only to executions, so `command_pairs`, `operation_pairs`, `failures` and `anomalies` honor it while the record counts do not. Coverage follows the contextual scope only.
- `agenttrace sql "<SQL>"`, `agenttrace sql --file <file.sql>` or `agenttrace sql --schema` runs SQLite SQL over a transient copy of the events. AgentTrace does not attach or write back to the persistent store. This is trusted local SQL, not a sandbox: explicit SQLite operations such as `ATTACH` may access external files. `--schema` lists queryable tables, columns, meanings and types even on an empty store.
- `agenttrace report tokens` keeps Claude and Codex native usage separate. Claude snapshots reconcile by request/message identity; Codex additive values come only from `token_usage_record.payload.usage`, deduplicated by native thread and response identity. Cumulative token fields and legacy `event_msg.payload.type=token_count` never add consumption. Model attribution is per response and unknown when absent; context capacity from token_count is a gauge only. The effective `claude_usage` and `codex_usage` SQL tables are safe to sum; raw events and exports retain recorded revisions. Codex `cache_write_input_tokens` is optional and appears only when observed. Unproven cross-thread ownership is excluded from trusted totals and disclosed as uncertain. `token_captures` retains raw sanitized observations and diagnostics; `capture_quality` groups stable logical identities and distinguishes matching recovered gaps from current unresolved quality. Cache and reasoning values are provider-native subsets, never additional cross-provider totals. Capture quality describes observed parse/accounting coverage, not guaranteed billing completeness. Transcript prompts, responses, tool output and paths are not retained.
- `agenttrace export --session <key> [--format json|jsonl] [--out <file>]` exports raw events (JSON includes derived pairs). Hook events carry `source`; absent source means manual.

Durations are differences between separate UTC timestamps. Manual durations include the gap between your start and end calls; hook-observed durations are differences between hook callback timestamps. Neither is an exact process runtime. Reports show observed windows and unattributed gaps. A gap does not prove that no work happened, and it can come from missing hooks, untrusted hooks, or unwrapped commands.

## Analytical workflow

Start with `agenttrace report --help` for report-specific valid options and `agenttrace sql --help` for SQL invocation. The default report is the most recently active session; an explicit time window without a session selector searches all sessions. For attribution-sensitive work, identify your actual session with `agenttrace sessions --format json` and use `--session` instead of assuming that the latest session is yours.

Examples (use the actual session key when necessary):

```powershell
agenttrace report
agenttrace report commands --today --top 10 --format json
agenttrace report failures --last 3 --format json
agenttrace report operations --since 7d
agenttrace report timeline --session PR-45
agenttrace sql --schema --format json
agenttrace sql "SELECT source, COUNT(*) AS executions, SUM(duration_ms) AS total_ms FROM commands WHERE pairing_status = 'matched' GROUP BY source" --format json
```

Prefer predefined reports for common questions: summary for overview, commands/operations for rankings, sessions for comparison, failures for failures and pairing anomalies, timeline for correlated executions, gaps for unattributed intervals and raw for recorded endpoints. Use JSON for structured analysis (named sections with columns and rows); CSV is useful for tabular export, with named sections when necessary. Use custom SQL for cross-session grouping, joins and questions not answered by predefined reports. SQL sees the entire configured store; add your own WHERE predicates. `contains_text(text, pattern)` provides Unicode-aware case-insensitive substring matching on captured text, not fingerprints. In session reports `sources` counts records and `execution_sources` names the contextual execution sources, including overlapping executions with no endpoint inside the time window. A duration threshold changes execution counts only; unknown durations remain unknown. Do not equate summed execution durations with coverage or infer model thinking time from gaps.

## Storage

Without configuration, events append to JSONL under `.agenttrace/sessions/` in the repository. Schema 2 selects JSONL or a named SQLite location, for example `{"schemaVersion":2,"storage":{"provider":"sqlite","identifier":"team"},"capture":{"commandCapture":"fingerprint"}}`. Set/list/remove operator-local SQLite locations with `agenttrace config storage set|list|remove`; `agenttrace config show --repo <path>` reports effective settings without opening the store. A native `SessionStart` binds the provider session to its adopted root and destination; subsequent callbacks remain there across cwd changes and process restarts. Unknown or unattributable sessions quietly skip. Known sessions continue recording when cwd is missing; a different observed Git root is marked `cwdOutsideSessionRoot` without storing the path. Route metadata carries a schema version and exact provider/session key; corrupt or unsupported records fail closed. Route-lock contention returns a sanitized retry message within three seconds instead of rebinding. Restore a changed mapping before resuming the session. Schema 1 requires a deliberate manual transition; existing records are left in place. To measure a command, pass `--metrics <new-file>` outside the trace store; the record contains timings and counts, never note or command text, and configured stores and routing/settings state are refused as destinations. Pass `--repo <path>` when the current directory is not inside a Git repository. Never edit trace files by hand; use the CLI.
