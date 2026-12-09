# Execution Obligation Ledger — M0051-agenttrace-analytical-reporting

**Milestone:** docs/milestones/M0051-agenttrace-analytical-reporting.md
**Updated:** 2026-12-09 (A1 planner amendment; reviewed implementation `5e4f8d069a6da9daf902c973283aa1de6a9961b9`)

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Provider-independent transient analytical database with shared correlation and coverage semantics | reopened (A1) | Prior implementation evidence:  One `TraceSnapshot` per invocation feeds reports and the in-memory SQLite copy (`AnalyticalDatabase.cs`, schema defined once in `AnalyticalSchema`). JSONL and SQLite stores give identical analytical counts (`AnalyticalWindowAndParityTests.IdenticalRecordingsProduceIdenticalAnalyticalCountsInJsonlAndSqlite`). Deviation: report aggregation is computed in C# over the same views, not by SQL queries. |
| AC-02 | Session selection and composable temporal and activity filters | reopened (A1) | Prior implementation evidence:  `ReportPlanner` accepted-option matrix and half-open windows. Covered by `AnalyticalReportTests` (today/yesterday with injected UTC clock, mutual exclusion), `AnalyticalWindowAndParityTests` (23:59–00:02 midnight pair: 180000 ms duration, 120000 ms in-window coverage; most recently active session chosen over earliest; `--all --today` yields no cross-session gap), and `CommandCaptureAndAttributionTests` (selection errors, empty selections, actor filter). Not covered by automated test: exact end-boundary exclusion and zero/invalid-duration rows. |
| AC-03 | Compact default summary and session comparison reports | reopened (A1) | Prior implementation evidence:  Default summary and `sessions` reports verified on a scratch two-session store and in `ReportJsonAndCsvExposeNamedSections`; attribution tests migrated to JSON `sessions` rows. |
| AC-04 | Command and operation aggregation reports | reopened (A1) | Prior implementation evidence:  `commands`/`operations` reports tested through FIFO ambiguity (`EventRecorderTests`), sensitive labels, and the parity fixture. Not separately checked against independent totals or an equivalent SQL query on the same fixture. |
| AC-05 | Correlated timeline, failures, gaps and raw/detail reports | reopened (A1) | Prior implementation evidence:  `timeline` JSON rows assert hook-observed vs manual sources, unmatched endpoints and lifecycle annotations (`NativeHookTests`). `failures --format csv` and `gaps` verified on the scratch store. `--detailed` restricted to summary (verified: rejected for timeline, failures and gaps). |
| AC-06 | Ad hoc SQL, SQL file execution and schema discovery | done | `AnalyticalReportTests`: inline with multiple result sets, `--file`, `--schema` on empty store, malformed SQL nonzero with stderr, DELETE/DROP confined to the disposable copy (persistent events and export unchanged). README examples run as written. |
| AC-07 | Common output formats, CLI help, output and metrics integration | done with limit | JSON and CSV (sectioned) asserted; `--out` verified; `--metrics` verified manually (JSON stdout unchanged, metrics file created, existing destination refused, destination inside repo refused). Metrics and output-destination protection are not covered by an automated test. |
| DOC-01 | Reconcile README, embedded skill and directly affected architecture/engineering documentation | reopened (A1) | Prior implementation evidence:  README local AgentTrace section, `Skill/SKILL.md`, `docs/ARCHITECTURE.md` and `docs/ENGINEERING.md` updated. Every documented command was run against the built CLI. `eng/agentskills/validate.ps1` not run (not a shared-skill behavior change; embedded skill examples verified manually). |
| AC-08 | Every predefined report executes its analytical relational query on the same invocation-local SQLite model as ad hoc SQL; no parallel custom LINQ report query engine remains | pending (A1) | Owner confirmed common query engine requirement. |

## A1 correction context

See `docs/milestones/M0051-agenttrace-analytical-reporting-A1.md`. AC-01–05 and DOC-01 reopened; AC-08 added. AC-06/07 prior evidence retained subject to invalidation. Autoformat operation waived for M0051; historical Razor probe remains untouched. Earlier results below describe the reviewed implementation, not the corrected revision.

## Implementation evidence

- Authoritative validation: `eng/agenttrace/validate.ps1` completed with 49 of 49 tests passing (37 baseline tests, of which several were migrated, plus 12 new tests in `AnalyticalReportTests`, `AnalyticalWindowAndParityTests`), exit 0.
- Intermediate runs: 8 failing report-text assertions were migrated to structured JSON-table assertions (`ReportTables`) and to the new selection semantics. No protected recording or export assertion was weakened.
- Defects found and fixed during validation: `--detailed` was counted as given on every report because default-valued options were treated as present (now `OptionResult.Implicit` is excluded); pause/resume FIFO ambiguity disclosure was missing from the new reports (restored as a session-level note); a test assumed midnight gaps were absent, corrected to the real in-window gap.
- Autoformat (`dotnet-autoformat format`) could not run: its preflight reports an unrelated pre-existing Razor policy violation in `docs/research/experiments/M0045/probe/inputs/f2-protected-lf.razor`. The tool made no changes. Per the milestone's no-unrelated-formatting rule, that file was not touched. C# style is enforced by build analyzers, which pass.
- Platform: Windows 11, .NET 11, PowerShell 7 (validation locus). No other platform is claimed.

## Limitations and open items

- Automated coverage gaps: exact half-open boundary behavior, zero and invalid-duration rows in the analytical layer, an independent-total comparison for command/operation aggregation, and metrics or output-destination protection. The first two are exercised only through the in-process planner and view paths already in place; the last two were checked manually.
- Historical Autoformat preflight blocker: waived for this milestone by A1; no owner intervention required for M0051.
- Live field use of native hooks was not part of this milestone's gate.
