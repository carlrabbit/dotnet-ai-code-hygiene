# Milestone — AgentTrace analytical reporting and SQL querying

**ID:** M0051-agenttrace-analytical-reporting
**State:** implemented — A1 and C1 focused corrections verified; ready for independent PR review (2026-12-09)
**Type:** feature
**Planning baseline:** main `ada0460c7057c4d2da5f0d4dc669212a870f81e4`; pinned Guide 1.3.0, base + cli-tool; Windows 11 executor.

**Effective amendment:** [A1 — Common SQLite analytical execution and focused corrections](M0051-agenttrace-analytical-reporting-A1.md). A1 supersedes the optional SQL-report architecture wording and Autoformat completion operation; read it with this milestone.

## Implementation responsibility

You own delivery of the entire milestone as the detached implementer in the owner/planner/implementer workflow. This is the condensed planning context and your durable mandate; no live planner session or guide reading is needed. Investigate, experiment and adapt technical recommendations when evidence supports a better solution, explaining material choices. Preserve owner-approved product behavior and actual permissions; ask the owner only for genuine missing information, authorization or a product decision, and continue independent work. Keep the seeded ledger current. Do not merge, publish, deploy, alter persistent host settings or exercise destructive SQL on real user data.

## Goal and target capability

AgentTrace currently prints every event and repeats every matched command/operation in a single large report. Replace that default with concise analytical reports, composable selections and arbitrary local SQL over a provider-independent analytical model. The intended user is an operator or agent investigating development costs, failures and repeated activities, not a hosted analytics service. The owner accepted this direction on 2026-12-09, including exact command identity grouping rather than a heuristic shell parser.

## Architecture and invariants

### Existing implementation and recommended design

The active independent CLI lives in src/DotNetAiWorkbench.AgentTrace.Cli. Program.cs dispatches report/export/sessions via TraceService. TraceStore.cs resolves the configured JSONL or SQLite store and reads StoredEvent records; SQLite stores serialized events and initializes Microsoft.Data.Sqlite.Core 10.0.0 with SQLitePCLRaw.provider.winsqlite3 2.1.11 in the SqliteTraceStore static constructor. JSONL does not initialize that provider today. Use the existing library and native provider for both modes; centralize initialization as necessary so a fresh JSONL-only process can execute analytical SQL without opening a persistent SQLite database. Use one non-pooled in-memory connection for the invocation, parameterized inserts in a transaction, and dispose it. No new dependency or persistent analytics cache. The existing store may perform its normal initialization on open; analytical SQL must never be executed against the actual store connection or automatically attach it.

TraceModel.cs EventProjectionBuilder pairs by sequence within each session, not by timestamp: manual commands use fingerprint/actor/label, manual operations kind/name/actor/label; native pairs use source and invocation ID within the session; compaction uses scoped FIFO. Missing invocation IDs remain unmatched. Preserve ambiguity, invalid-clock/null duration, unmatched endpoints and origin; never infer native exit codes or missing events. TraceService currently contains pause subtraction, interval union, coverage and gaps algorithms; extract/reuse these rather than create independent SQL pairing or coverage rules. Materialize one snapshot, project each session once, then filter. Use SQL for aggregation/ranking/filtering where practical; C# interval logic is appropriate for coverage. Do not preserve redundant legacy rendering or compatibility facades. Export JSON/JSONL remains its existing raw+derived contract (including index references); standalone sessions discovery remains available. Capture, ingestion, hook registration, config, persistence schema, append/torn-tail handling and lifecycle annotations are unchanged. Shared configured stores are analyzed as configured, not implicitly restricted by repository or runtime. Preserve manual versus hook attribution and sensitivity: no reconstruction of hidden command text or inferred success. A full capture row is actual recorded data.

### Selection contract

Report syntax: `agenttrace report [summary|commands|operations|timeline|failures|sessions|gaps|raw] [options]`. Default summary, default most recently active session (latest event timestamp, stable session-key tie break). `--last [N]` selects N most recently active sessions, default 1; positive integer. `--all` selects all; `--session <key>` exact key. These three explicit session selectors are mutually exclusive. If a date/time filter is given without explicit session selection, select across all sessions. Actor/source filters do not silently change which session is latest. Explicit session and time filters may combine. `--today`, `--yesterday` are local calendar dates using local timezone rules, mutually exclusive with each other and with explicit `--since/--until`; `--since` and `--until` combine. Accept ISO dates/timestamps (date or offsetless time interpreted locally; explicit offset honored), and relative durations such as 7d, 12h, 30m for since; use half-open [since,until) windows, one captured now. Reject invalid/reversed ranges. Session selection precedes activity filtering.

Correlate complete session data before temporal or other activity predicates. A matched execution overlaps the selected window if start < upper and end > lower; zero-duration or invalid-clock pairs are selected by start timestamp, unmatched endpoints and raw events by their own timestamp. Include full observed execution duration in totals and label that overlapping executions may extend outside the window. Coverage/gaps and observed window are bounded to the selected time window intersected with observed session window; use interval union (not duration sums), excluding actor-specific pauses. Never create gaps between independent sessions or outside observed windows. For actor/source selection, use selected activity and its associated actor pauses, and derive observed window from relevant selected records/pairs, not the entire unrelated actor stream. Command/operation-specific predicates narrow activity listings and aggregates; session coverage/gaps remain contextual for selected session/time/actor/source, explicitly labeled, not inferred idle from filtered-out command kinds. No guessing thinking time. Sum per-session coverage only if labeled as such, never claim aggregate wall-clock time across concurrent sessions.

Composable options: `--actor <exact>`, `--source claude|codex|manual` (missing stored source maps to manual), `--command <pattern>` (simple case-insensitive substring on captured command text; no hidden text matching), `--kind <exact>` (operation kind), `--status <exact>` (recorded status, or reported success/failure from actual exit code when status absent), `--min-duration <duration>` (known matched duration only; e.g. 10s), `--top <N>` (positive, aggregate rankings only). Command and kind predicates select respective families, combine with applicable shared predicates; reject incompatible combinations/report-specific options rather than silently ignore them, and explain applicable options in help. For summary/session comparisons with activity filters, counts and rankings honor filters while contextual coverage is labeled. Raw report uses event predicates and timestamp, not fabricated pair durations; reject min-duration for raw. Empty selection is successful and clearly empty (structured output remains valid); unknown explicit session/actor also returns empty rather than requiring special failure machinery. Invalid syntax/options and SQL errors return nonzero with stderr diagnostics. These are deliberate replacements of current mandatory selector and actor-only-with-session rules.

### Analytical model and SQL examples

Expose tables events, commands, operations, sessions, actors, gaps. Recommended schema below (snake_case, SQLite TEXT/INTEGER/REAL/NULL; timestamp UTC ISO-8601 consistently sortable, or documented numeric UTC representation). Exact implementation may add useful columns or refine names, but retain these meaningful queryable entities and document actual schema. Suggested identifiers event_id (snapshot-local unique ID), session, actor, source (normalized manual), timestamp_utc, type, command_text, command_fingerprint, sensitive, label, kind, name, exit_code, status, note, invocation_id, schema_version for events; commands/operations have start_event_id/end_event_id (nullable for unmatched endpoints), session, actor, source, start_utc/end_utc, duration_ms, ambiguous, clock_invalid, pairing_status (matched/unmatched-start/unmatched-end), status, exit_code for commands, command_text/fingerprint/sensitive/label or kind/name/label. Preserve raw null source separately if normalizing source; raw event contents must remain queryable. Sessions/actors expose event counts, paired command/operation counts, failure/anomaly counts, first/last timestamps, observed window and command/operation/combined coverage and gap duration where meaningful. Gaps expose session, start/end and duration_ms. Full SQL dataset covers all configured events, independent of default report selection; user SQL performs its own filtering. Avoid a separate public persisted schema version or migration mechanism.

Example queries, to adapt to actual documented schema:

```sql
SELECT command_fingerprint, MAX(command_text) AS command_text,
       COUNT(*) AS executions, SUM(duration_ms) AS total_ms,
       AVG(duration_ms) AS avg_ms, MAX(duration_ms) AS max_ms
FROM commands WHERE pairing_status = 'matched'
GROUP BY command_fingerprint ORDER BY total_ms DESC;
```

```sql
SELECT source, kind, name, COUNT(*) AS calls, SUM(duration_ms) AS total_ms
FROM operations WHERE pairing_status = 'matched'
GROUP BY source, kind, name ORDER BY total_ms DESC;
```

Use fingerprint as exact command identity across actors/sessions in aggregate reports; preserve label and actor as dimensions in individual rows. Show captured text only if actually available, otherwise fingerprint; never infer executable/family from hash. Different full texts remain different groups. Report failures include recorded failed/interrupted/incomplete statuses and nonzero exit codes plus unmatched/ambiguous/clock-invalid pairing anomalies (distinguish from actual failures); observed-result alone is not success/failure. Counts/durations distinguish valid completed pairs from anomalies and missing duration; ambiguous durations are estimates and disclosed. Rankings use deterministic tie ordering. Default summary includes observed window/coverage, event and activity counts, sources, failures/anomalies and top 10 command duration/frequency; `--top` overrides rankings, not timeline length. Commands/operations tables show frequency, sum/average/max known duration and failures, grouped by exact fingerprint or kind/name; no default truncation for standalone reports unless --top. Sessions compares selected sessions; timeline lists matched execution once plus unmatched endpoints and lifecycle/mark annotations chronologically; raw shows each event; gaps ordered longest first; failures includes enough identity/time/status to investigate. `--detailed` on summary enables comprehensive timeline, pairs, repeated identities and anomalies equivalent in information to old report (not exact wording); raw still available independently. Report summary should not print every event by default.

### SQL and output

`agenttrace sql "<SQL>"`, `agenttrace sql --file <path>`, `agenttrace sql --schema` are noninteractive and mutually exclusive input modes. Use native SQLite SQL, including ordinary CTEs, joins and multiple statements; no parser, keyword allowlist, read-only policy, authorization framework, arbitrary resource/result limits or custom shell. UPDATE/DELETE/DROP of transient analytical tables are permitted and disappear at invocation end. Trusted user SQL may explicitly access external files through SQLite facilities; do not claim a sandbox or authorize running such SQL against real data. The tool itself must not attach persistent stores. SQL file paths and output paths resolve from working directory. Render result sets in order (including multiple sets; document representation), nulls and numeric values faithfully; no-result statements can succeed. Schema discovery lists actual tables/columns and their meaning/types, ideally without needing existing events.

Common report/sql formats text(default), markdown, json, csv; tabular data should share renderers. For multi-section reports or multiple SQL result sets use a documented unambiguous representation (JSON named sections/result sets; CSV may use separate header-delimited sections with explicit section names where needed; single tabular result ordinary CSV). Escape commas, quotes, multiline cells and markdown pipes; use invariant numeric formatting. Machine stdout only contains selected output, errors/diagnostics stderr; preserve ordinary text platform-native line endings per M0050 and existing export/store machine-format exceptions. `--out` writes to explicit path using existing report semantics, no new file-policy framework. Keep existing metrics opt-in and protection for configured store, repo and explicit output destinations; register SQL output under ProtectedOptions (if report subcommands are used, ensure correct lookup). No raw SQL text or captured commands/notes in metrics. Update help with valid selections and examples. No change to existing recorder command semantics.

## Scope and exclusions

In scope: report redesign, session/time/activity selection, transient analytical relational model, ad hoc SQL, shared renderers and affected help/skill/docs/tests. Not in scope: persistent analytics, caching, command family heuristics, new event vocabulary, hook changes, persisted schema migration, dashboards, plugins, security/approval frameworks, product limits, release/deployment or dormant Hygiene/Autoformat changes. No backwards-compatible old report facade; migrate in-repository callers/tests where necessary. Preserve raw data and export contract.

## Acceptance and material obligations

- **AC-01:** Provider-independent transient analytical database with shared correlation and coverage semantics.
- **AC-02:** Session selection and composable temporal and activity filters.
- **AC-03:** Compact default summary and session comparison reports.
- **AC-04:** Command and operation aggregation reports.
- **AC-05:** Correlated timeline, failures, gaps and raw/detail reports.
- **AC-06:** Ad hoc SQL, SQL file execution and schema discovery.
- **AC-07:** Common output formats, CLI help, output and metrics integration.
- **DOC-01:** Reconcile README, embedded skill and directly affected architecture/engineering documentation.
- **AC-08 (A1):** Every predefined report executes its analytical relational query on the same invocation-local SQLite model as ad hoc SQL; no parallel custom LINQ report query engine remains.

The detailed observable semantics and boundaries above define these outcomes, not optional stretch features. Concrete architecture is a recommendation where not an actual product constraint; improvements consistent with the accepted behavior are welcome.

## Execution obligation ledger

**Ledger:** .execution/M0051-agenttrace-analytical-reporting.md. Reconcile all pending outcomes and record concise results/blockers as work progresses.

## Validation

Use existing authoritative `eng/agenttrace/validate.ps1 -Class <class>` or -Method for focused feedback, then `eng/agenttrace/validate.ps1` for affected complete suite once at completion. Run `eng/agentskills/validate.ps1` only if shared skill behavior changes; embedded skill content is directly affected, verify its source/help examples against current source CLI. No raw dotnet test commands. Reuse existing disposable RepoFixture/HookFixture where useful; use fixed timestamp StoredEvent fixtures and actual SQLite in-process for most analytical behavior, not repeated process invocation per option.

Discriminating checks:
- Identical deterministic event fixtures through JSONL and SQLite, compare machine analytical results (exclude provider-specific metadata). Fresh JSONL-only CLI process exercises actual native provider initialization. Include manual FIFO ambiguity, native identical invocations across sessions, unmatched endpoints, sensitive fingerprints, null duration from reverse clock and Codex observed-result; assert counts, individual row links, no cross-session/manual-hook mismatches, no leaked hidden text, and unchanged export semantics. Existing EventRecorderTests, NativeHookTests, CommandCaptureAndAttributionTests cover these contracts; adapt report text/selection expectations, not protected assertions.
- Fixed UTC clock/local timezone test: most recently active resumed session rather than earliest-created; overlapping midnight pair (23:59–00:02) selected for today with full 180000ms duration but 120000ms in-window coverage; unrelated session/actor, overlapping valid activities, actor pause, unmatched events, exact boundary and zero/invalid duration. Independent expected totals; contrast explicit session combined with date, default last and date-only all. Verify no synthetic cross-session gaps or false unmatched pairs. Test date conversion without changing host timezone.
- Compare predefined command/operation aggregation to known independent totals and SQL query on same fixture, including same fingerprint in different sessions, same executable different arguments, null text, failures and ambiguous/invalid pairs. Ensure default summary size scales with ranked groups rather than all events, and timeline/raw retain actual entries; no hard performance/size limits.
- A few real source CLI process cases covering JSON output, inline SQL and file SQL (incl CSV quoting), schema on empty store, malformed query/option stderr and nonzero, output redirection/metrics destination handling. Execute DELETE or DROP only in disposable analytical connection, then query persistent fixture again and compare events/export; do not test arbitrary user external-file SQL. Exercise both real persistence providers, avoid redundant broad test matrix.

**Execution and verification feasibility:** checked repository source dependency references, native SQLite initialization, pairing/coverage implementation, existing disposable CLI test classes and PowerShell validation entrypoint. Documented Windows 11/.NET 11/PowerShell 7/Git execution locus and prior M0050 verification; same established local executor, no external service or installation necessary. Live SDK/provider availability assumed from existing environment; routine initial preflight via existing focused validation and normal dependency restore if necessary; report specific missing prerequisite if not available, continue independent work. Planner has not executed Windows native SQLite or tests. No new platform promise.

**Important risks:** correlation after filtering, hidden fingerprint reconstruction, provider uninitialized on JSONL, double-counted parallel activity, treating unknown results as success, SQL sent to persistent store, output/metrics regression, stale help/test contracts. Checks above distinguish these from superficial green builds.

**Deferred to release:** existing packaged/installed consumer and distribution qualification; real agent session field use optional, not a gate. No formal human gate beyond ordinary PR review.

## Operational instructions

Use established installed native AgentTrace hooks when already configured/trusted; do not manually start/stop or duplicate hook recording. This is a reporting implementation, not a request for hook installation or tracing integration. If existing recording is unavailable, disclose rather than create wrappers or change runtime settings. Do not select the newest session as your own for final evidence when attribution is uncertain. Use installed Autoformat for scoped changed source as appropriate under existing clean checkpoint and platform-native line-ending policy, before final affected verification; no unrelated formatting. No persistent deployment.

## Documentation and other obligations

Reconcile README local AgentTrace examples and selection semantics, src/DotNetAiWorkbench.AgentTrace.Cli/Skill/SKILL.md, directly affected docs/ARCHITECTURE.md and docs/ENGINEERING.md (including existing attribution wording only where necessary). Document actual SQL schema and examples in CLI schema help and concise README or directly linked reference, exact timestamp semantics and output formats, local SQL trust boundary and observed timing limitations. Keep old milestones/evidence historical. Do not require separate guide or extension migration.

## Completion note (C1 focused corrections, 2026-12-09)

Status: implemented and verified on `planning/M0051-agenttrace-analytical-reporting` (PR #79) on reviewed baseline `496afc08740572286c02939061825d5a08ed0230`. Ready for independent PR review. Not merged, published or deployed. The ledger `.execution/M0051-agenttrace-analytical-reporting.md` holds per-obligation and per-finding evidence. The A1 evidence (`c4aa481`, 53 of 53 and 8 of 8) is historical and superseded by the figures below.

Validation (final state): `eng/agenttrace/validate.ps1 -Class AnalyticalWindowAndParityTests` passed 12 of 12 (exit 0). The complete affected suite `eng/agenttrace/validate.ps1` passed 57 of 57 (exit 0). The scratch CLI run confirmed `contains_text` (Unicode match 1; ASCII `lower()` 0) and the `--min-duration` note.

Corrections delivered:

- **Unicode command filtering.** `--command` uses a registered SQLite function `contains_text(text, pattern)`, a case-insensitive, Unicode-aware substring test equivalent to .NET `OrdinalIgnoreCase`. The event and span predicates both use it; no C# collection filtering was reintroduced.
- **Invalid-clock disclosure.** The note now states that invalid clocks have no duration and are anomalies that add nothing to duration totals, and that a recorded failed status or nonzero exit code still counts as a failure.
- **Source attribution.** Source disclosures count selected executions as well as selected records, so an execution that overlaps the window without an endpoint inside it is disclosed. `sources` keeps its record-count meaning; the new `execution_sources` column names the sources of selected executions.
- **Duration-filtered counts.** `--min-duration` applies to executions only. `events` and `context_events` are record counts and are not filtered by duration; `command_pairs`, `operation_pairs`, `failures` and `anomalies` are execution counts and honor it. A note states this whenever `--min-duration` is given.
- **Documentation.** README and the embedded skill describe the counts, the duration rule, `execution_sources` and `contains_text` as implemented. The ledger, this note and the milestone index now agree on the validation figures and on what was and was not compared.

Regression checks added: `CommandFilterMatchesUnicodeTextCaseInsensitivelyLikeOrdinalIgnoreCase`, `ExecutionOverlappingTheWindowDisclosesItsSourceWhenNeitherEndpointIsInside`, `ActorAndSourceFilteringBoundsObservedWindowByMatchingRecordsIncludingLifecycleAnnotations` and `MinDurationFiltersExecutionCountsWhileRecordCountsAreLabelledAsUnfiltered`. The first, second and fourth failed before the correction; the third passed before and after and guards existing behaviour.

Decisions: `sources` keeps its record-count contract because existing tests and users rely on it, and the execution disclosure is a separate column rather than a mixed-unit count. `contains_text` is registered only on the transient analytical connection; it does not change the persistent store or recorder.

Limitations: `execution_sources` gives no per-source execution count. Under `--min-duration`, failures and anomalies count only known-duration executions. Ad hoc SQL that calls `lower()` remains ASCII-only. `group_concat` ordering follows the subquery order, which is not a documented guarantee. `raw` shows `sensitive` as 0 or 1. The metrics and output-destination behaviour was checked manually at the A1 follow-up (new destination written; existing and repository-internal destinations refused with exit 2; report body unchanged; text stdout gains the metrics block by design) and is not covered by an automated test. Independent PR review and `eng/agentskills/validate.ps1` have not been run. Autoformat remains waived under A1.
