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
agenttrace <command> --metrics C:\measure\trace.json
```

Optional correlation: `--metrics-correlation <id>` (printable ASCII, at most 128 characters). It is valid only together with `--metrics`; without it the command exits 2 with `--metrics-correlation requires --metrics.`

Destination rules (checked before the product action runs):

- The report path must not exist; it is reserved exclusively (`FileMode.CreateNew`) before the action starts.
- The parent directory must exist. Any reparse point in the destination's ancestry is rejected as ambiguous, and a protected path below a reparse point is rejected the same way.
- The report must not lie inside the command's working directory, the resolved Git worktree root (not the invocation directory when the command runs from a subdirectory), any explicit target directory, `.git`, the repository, the configured AgentTrace store, an explicit audit report directory or audit run, a skill target, or a handoff file. It must not equal an explicitly named output file.
- Protected paths are taken from the parsed option values of the invocation, so a destination is checked against what the command will actually use.
- If a destination is rejected, the command exits 2 without running the action.

A stderr summary is printed after the action completes. It contains only the metric names, values and the report path.

## Record schema (version 1)

The record is camelCase, indented JSON.

| Field | Type | Meaning |
|---|---|---|
| `schemaVersion` | integer | Always `1` for this version. |
| `invocationId` | string | Unique id of this invocation. |
| `correlationId` | string or null | Caller-supplied id, or null. |
| `tool` | string | `dotnet-autoformat`, `dotnet-hygiene` or `agenttrace`. |
| `operation` | string | Dotted operation name such as `normalize`, `check`, `skill.sync`. |
| `toolVersion` | string | Product version. |
| `sourceRevision` | optional string | Full Git source revision from the executing product's embedded build metadata, omitted when unavailable. |
| `deploymentId` | optional string | Local deployment identity from the same metadata as `--build-info`, omitted for ordinary builds. |
| `startedUtc` | string | UTC start time, ISO 8601 with milliseconds. |
| `elapsedMs` | number | Wall elapsed time of the invocation, milliseconds. |
| `outcome` | string | `complete`, `failed` or `incomplete`. |
| `exitCode` | integer | Exit code actually returned by the command. |
| `environment` | object | `operatingSystem`, `architecture`, `runtime`, `logicalProcessors`, `sdkVersion` (null when not determined). |
| `spans` | array | Hierarchical spans (see below). |
| `workload` | object | `counters` (invocation-level totals: `processStartAttempts`, `processStarts`, `processStartFailures`, `processCompletions`, and command workloads such as `selectedFiles`, `directoriesTraversed` and `filesEnumerated`) and `maxConcurrentChildLaunches`. |
| `resourceObservations` | array | Best-effort resource observations (see below). |

Span fields: `id`, `parentId` (null for the root), `name`, `startOffsetMs`, `elapsedMs`, `exclusiveElapsedMs`, `outcome`, `exitCode`, `processLaunch`, `lifetimeStartOffsetMs`, `lifetimeMs`, `counters` (non-negative integers), `metadata` (whitelisted labels only).

- `lifetimeStartOffsetMs` and `lifetimeMs` are set only on a process span whose child process started successfully. They are the process start offset from the root and the interval from start to exit; both are null otherwise, including for failed launches and non-process spans. `lifetimeMs` ends at exit, before output is drained, so it can be shorter than the span's `elapsedMs`.

- Units: time in milliseconds (fractional), bytes for memory and I/O, `count` for counts, `cores` for average occupied cores, `fraction` for busy fraction.
- `elapsedMs` is the span's own wall time. `exclusiveElapsedMs` is the parent time minus the union of its clipped child intervals, so overlapping children are not double counted.
- `maxConcurrentChildLaunches` is the maximum number of external child processes alive at once, computed from actual process lifetimes. A lifetime starts when a process has started successfully and ends when it exits. Failed starts are counted as attempts and failures, never as lifetimes. A detached launch that is not waited for has no lifetime and is not counted. Output-stream draining after exit is excluded from concurrency. Adjacent lifetimes that only touch (`[0,10]` and `[10,20]`) do not overlap, and the command span keeps its own inclusive timing.
- Process counts are recorded separately: `processStartAttempts`, `processStarts`, `processStartFailures` and `processCompletions`.

Resource observation fields: `spanId`, `scope` (`currentProcess`, `directChild`, `host` or `processTree`), `metric`, `unit`, `value`, `status` (`measured`, `partial` or `unavailable`) and `reason` (null when measured).

- A missing value is `unavailable` with a reason code. A measured zero is `measured` with value 0. The two are never conflated.
- Current-process CPU, allocation, GC collection counts, host available memory and host CPU busy fraction are sampled at span boundaries where measurable. Current-process working set is observed at entry and at exit.
- Current-process I/O read and write bytes and operation counts are recorded as deltas where the platform supports them (Windows). They are explicit process I/O, which can include non-disk I/O; they are not physical disk throughput.
- Host disk activity is `unavailable` with reason `hostDiskCountersNotImplemented`.
- Process-tree CPU and working set are `unavailable` with reason `directChildrenOnlyNotTreeAccounted`. Only direct children are observed, and descendants are not accounted for. No background sampler and no full process-tree accounting exist.
- Resource sampling is best effort and must not change command behaviour.

## Privacy whitelist

Source revision and deployment ID are build metadata, never a path or a runtime environment label. The record contains no raw command lines, arguments, repository paths, file contents, exception text, environment variables or trace text. Labels are fixed identifiers: letters, digits, `.` and `_`, at most 64 characters. Git and `dotnet` subcommand labels map `-` to `_` (for example `git.rev_parse`) and never include a path argument.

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
  "workload": { "counters": { "processStartAttempts": 9, "processStarts": 9, "processCompletions": 9 }, "maxConcurrentChildLaunches": 1 }
}
```

## Limitations

- Timing is single-run on the measuring host and is not a regression gate.
- Disk activity is unavailable on this platform; `sdkVersion` may be null.
- Hygiene's production Git, MSBuild and `dotnet` launches are each observed as a process span with its actual exit code. Controlled runners supplied to Hygiene by tests are used as given and never appear as launches.
- Process-tree totals are not accounted; only direct children are observed where their handles allow.
- The record describes what was observed, not the causes of slowness.
- Metrics cover Autoformat phases and its Git/`dotnet` child processes; Hygiene's production Git, MSBuild and `dotnet` child processes (spans `git.<subcommand>`, `dotnet.msbuild` and `dotnet.command`); and AgentTrace store open, lock, append and read. Process and adapter spans sit under the root command span, so the root's exclusive time is what no child covers.
- A destination is refused before the product acts when it already exists, lies inside the working directory, the resolved worktree root, the repository or `.git`, equals an explicit product output file, lies inside the configured AgentTrace store (the JSONL directory, or the SQLite database's `-wal`, `-shm` and `-journal` files and its lock directory), lies inside an explicit audit report directory, audit run, skill target or handoff file, has a missing parent, or sits below a symbolic link or junction.

## How agents request metrics

Pass `--metrics <new-path-outside-the-repository>` to the command. Read the JSON record and the stderr summary. Do not rely on the presence of metrics for product output; stdout and exit codes are the product contract.

### Autoformat workload semantics (M0049)

`selectedFiles` and `eligibleFiles` count known eligible C# and Razor sources only. `candidateFiles` counts submitted Biome candidates where native eligibility is unknown (also recorded per native phase). Neither is an assertion of Biome's processed count. `changedFiles` and ordinary changed paths come from actual byte comparisons. The standalone success report does not include selection counts, rules or phases.
