# Execution metrics specification

Status: implemented for the Autoformat, Hygiene and AgentTrace CLIs (M0037). Source: `src/DotNetAiWorkbench.ExecutionMetrics`.

## Purpose and boundary

Execution metrics are an opt-in local record of one command invocation: hierarchical timing, workload counts and best-effort resource observations. They are for diagnosing and comparing runs.

- Opt-in only: a command records metrics only when the caller passes `--metrics <path>`.
- Stdout and the exit code are unchanged by metrics. A metrics write failure never changes the product exit code.
- No telemetry, no collector, no network. The record is one local JSON file.
- Not a hard timing gate. Timing values are indicative and host-dependent.

## Requesting metrics

```powershell
dotnet-autoformat normalize --output json --metrics C:\measure\normalize.json
dotnet-hygiene check --metrics C:\measure\check.json
dotnet-agenttrace <command> --metrics C:\measure\trace.json
```

Optional correlation: `--correlation-id <id>` (printable ASCII, at most 128 characters). It is valid only together with `--metrics`; without it the command exits 2.

Destination rules (checked before the product action runs):

- The report path must not exist; it is reserved exclusively (`FileMode.CreateNew`) before the action starts.
- The parent directory must exist and must not be, or be under, a reparse point.
- The report must not be inside the working directory of the command, any explicit target directory, the repository, the worktree or `.git`, or any explicitly named output file or store path for that command.
- If a destination is rejected, the command exits 2 without running the action.

A stderr summary is printed after the action completes. It contains only the metric names, values and the report path.

## Record schema (version 1)

The record is camelCase, indented JSON.

| Field | Type | Meaning |
|---|---|---|
| `schemaVersion` | integer | Always `1` for this version. |
| `invocationId` | string | Unique id of this invocation. |
| `correlationId` | string or null | Caller-supplied id, or null. |
| `tool` | string | `dotnet-autoformat`, `dotnet-hygiene` or `dotnet-agenttrace`. |
| `operation` | string | Dotted operation name such as `normalize`, `check`, `skill.sync`. |
| `toolVersion` | string | Product version. |
| `startedUtc` | string | UTC start time, ISO 8601 with milliseconds. |
| `elapsedMs` | number | Wall elapsed time of the invocation, milliseconds. |
| `outcome` | string | `complete`, `failed` or `incomplete`. |
| `exitCode` | integer | Exit code actually returned by the command. |
| `environment` | object | `operatingSystem`, `architecture`, `runtime`, `logicalProcessors`, `sdkVersion` (null when not determined). |
| `spans` | array | Hierarchical spans (see below). |
| `workload` | object | `counters` (invocation-level totals, e.g. `externalProcessStarts`) and `maxConcurrentChildLaunches`. |
| `resourceObservations` | array | Best-effort resource observations (see below). |

Span fields: `id`, `parentId` (null for the root), `name`, `startOffsetMs`, `elapsedMs`, `exclusiveElapsedMs`, `outcome`, `exitCode`, `processLaunch`, `counters` (non-negative integers), `metadata` (whitelisted labels only).

- Units: time in milliseconds (fractional), bytes for memory and I/O, `count` for counts, `cores` for average occupied cores, `fraction` for busy fraction.
- `elapsedMs` is the span's own wall time. `exclusiveElapsedMs` is the parent time minus the union of its clipped child intervals, so overlapping children are not double counted.
- `maxConcurrentChildLaunches` is the maximum number of external child processes alive at once. A launch interval starts only after the process has started successfully and ends after its output streams are drained; failed launches are excluded.

Resource observation fields: `spanId`, `scope` (`directChild` or `currentProcess`/`host`), `metric`, `unit`, `value`, `status` (`measured`, `partial` or `unavailable`) and `reason` (null when measured).

- A missing value is `unavailable` with a reason code. A measured zero is `measured` with value 0. The two are never conflated.
- Current-process CPU, allocation, GC collection counts, working set, host available memory and host CPU busy fraction are sampled at span boundaries where measurable. Disk activity is reported `unavailable` on this platform.
- Resource sampling is best effort and must not change command behaviour.

## Privacy whitelist

The record contains no raw command lines, arguments, repository paths, file contents, exception text, environment variables or trace text. Labels are fixed identifiers: letters, digits, `.` and `_`, at most 64 characters. Git and `dotnet` subcommand labels map `-` to `_` (for example `git.rev_parse`) and never include a path argument.

## Example (abridged)

```json
{
  "schemaVersion": 1,
  "tool": "dotnet-autoformat",
  "operation": "normalize",
  "outcome": "complete",
  "exitCode": 0,
  "elapsedMs": 89656.9,
  "spans": [
    { "id": 1, "parentId": null, "name": "invocation", "elapsedMs": 89656.9, "exclusiveElapsedMs": 28.4, "outcome": "complete", "exitCode": 0, "processLaunch": false, "counters": {}, "metadata": {} },
    { "id": 2, "parentId": 1, "name": "policy.validate", "elapsedMs": 19501.4, "outcome": "complete", "processLaunch": false, "counters": {}, "metadata": {} }
  ],
  "workload": { "counters": { "externalProcessStarts": 9 }, "maxConcurrentChildLaunches": 1 }
}
```

## Limitations

- Timing is single-run on the measuring host and is not a regression gate.
- Disk activity is unavailable on this platform; `sdkVersion` may be null.
- The record describes what was observed, not the causes of slowness.
- Metrics cover Autoformat phases and Git/`dotnet` child processes; Hygiene's real adapters (repository facts, MSBuild evaluation, `dotnet` commands, detached start); and AgentTrace store open, lock, append and read. Each adapter span sits under the root command span, so the root's exclusive time is what no child covers.
- A destination is refused before the product acts when it already exists, lies inside the working directory or repository (including `.git`), equals an explicit product output file, lies inside the configured AgentTrace store (the JSONL directory, or the SQLite database's `-wal`, `-shm` and `-journal` files and its lock directory), has a missing parent, or sits below a symbolic link or junction.

## How agents request metrics

Pass `--metrics <new-path-outside-the-repository>` to the command. Read the JSON record and the stderr summary. Do not rely on the presence of metrics for product output; stdout and exit codes are the product contract.
