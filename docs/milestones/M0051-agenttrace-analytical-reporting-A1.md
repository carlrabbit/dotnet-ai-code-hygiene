# M0051 A1 — Common SQLite analytical execution and focused corrections

**State:** ready for correction
**Date:** 2026-12-09
**Reviewed implementation:** `5e4f8d069a6da9daf902c973283aa1de6a9961b9` (PR #79)
**Original planning handoff:** `73e96157c69acbc766c3c84fb943bcb91e3cb9df`
**Authority:** Owner confirmed that predefined reports must use the same in-memory SQLite query engine as ad hoc SQL. This amendment governs the existing milestone; all unaffected requirements remain operative.

## Responsibility and rationale

Continue as the detached implementer, retaining useful source and evidence. The first implementation shares a C# event projection but builds SQLite only for the sql command; TraceReports and TraceViews implement separate LINQ aggregation and filtering for predefined reports. Planning made the common query engine sound optional, and the initial review incorrectly accepted that deviation. The owner clarified that the purpose is to consolidate analytical execution, not just offer SQL access to the data. A common engine makes reports reproducible as ordinary SQL, reduces custom analytical code and avoids diverging results. This is now a binding architectural outcome, not a recommendation. Within that boundary, choose the simplest technical design and adapt independently. Do not require a live planner, new infrastructure, or permission for routine implementation decisions.

## A1 effective architecture

- Both report and sql construct and query the invocation-local SQLite analytical database using the same schema and population path, independent of JSONL or SQLite persistence. One snapshot and one transient connection per invocation; do not attach the actual store. Existing AnalyticalDatabase, AnalyticalSchema, TraceSnapshot, EventProjectionBuilder, TraceIntervals and ReportRenderer provide useful foundations. Preserve export and recording behavior.
- Every predefined report, including summary/detail, commands, operations, sessions, timeline, failures, gaps and raw, obtains its report rows by executing SQL on that database. Use SQL for session selection, applicable event/span filtering, grouping, aggregate counts and durations, ordering and ranking. Do not implement the same relational decisions in parallel LINQ-to-Objects paths or compute complete report rows in C# and merely SELECT them from a staging table. C# may parse CLI options, convert local dates to UTC, correlate complete sessions, calculate complex interval union/pause subtraction/clipped coverage and gaps, shape results, and render contextual notes. SQL may consume derived interval facts prepared in C#; this is not a requirement to express interval arithmetic or pairing in SQL.
- Keep the implementation concrete: parameterized predicates and a small set of reusable SQL selections/queries, not a query DSL, ORM, plugin system, report registry, or SQL security framework. Remove superseded LINQ filtering/aggregation rather than retain both paths. Preserve the existing schema and documented semantics where practical; update docs for intentional changes. No change to persistent storage or public recorder behavior.

### Recommended implementation route (adapt if better)

1. Build the existing full snapshot and populate events, commands, operations and full-session facts once. Ad hoc SQL continues to see the entire configured store.
2. Resolve selected sessions using SQL (latest timestamp descending, session key tie-break; explicit session or all as requested). Use shared parameterized SQL selections for raw events and correlated spans. Keep contextual selection (session/time/actor/source) separate from listing predicates (command/kind/status/min-duration). A simple temporary view/table or CTE is sufficient; avoid copying all analytical data into another independent model.
3. For selected context where clipping or pauses require C# interval logic, read the SQL-selected facts, use the existing interval routines, and expose the resulting coverage/window/gap facts to the same connection. Compose final SQL queries with those facts. The unfiltered session/actor/gap tables remain available for arbitrary SQL.
4. Execute predefined report queries through a common result-reader path; retain named sections and common renderers. For example, commands can aggregate selected matched commands by fingerprint with COUNT(*), COUNT(duration_ms), SUM/AVG/MAX(duration_ms), SUM(is_failure) and deterministic ORDER BY, then apply --top. Use the actual schema column names. A useful test is to compare this report against an independently written SQL query and manually known totals, rather than invoke the same report method twice.
5. The existing SQL CLI, storage/provider initialization, and tests for transient DELETE/DROP are valuable; do not rewrite them without reason. Retain the single correlation authority and do not duplicate interval math.

## Focused defects within the original contract

- TraceViews.Observed currently omits lifecycle/mark records for source-only filtering and includes actor records from excluded sources when actor/source combine. Derive contextual observed bounds from the intersection of actor and source predicates on relevant recorded events and correlated spans, then intersect with the time window. Preserve applicable actor pauses. Include selected source annotations even in the absence of matched operations. Test with a shared actor key carrying both manual and hook events, with source-only lifecycle events extending past execution endpoints.
- Session selection and temporal filtering currently retain unrelated sessions, including sessions wholly outside the selected window (and nonexistent actors can leave session rows). Omit sessions with no contextual selected event or overlapping execution. Do not manufacture a zero-width window outside the observed interval. Preserve sessions with overlapping executions even when neither endpoint falls in the window. Session selection precedes activity predicates; do not substitute another latest session when filtering removes it. Contextual coverage may remain for a session with no listing matches; label contextual counts separately from filtered counts.
- TraceReports.Sessions and TraceViews.ActorStats currently count contextual events rather than listing-filtered counts. Make report counts honor applicable listing predicates as the original contract requires; where raw endpoint counts differ from execution counts, distinguish and label them rather than claim they are equivalent. Keep contextual coverage independent of listing predicates.
- Preserve actual failures independently of clock validity; invalid duration is an anomaly, not grounds to discard an observed nonzero exit code or failed status. Align explanatory notes with actual counts. Do not infer success from Codex observed-result.

## Acceptance and ledger

AC-01 remains the provider-independent transient model with correlation and coverage semantics. Reopen AC-01 through AC-05 for the common-query refactoring and selection corrections, and DOC-01 for accurate architecture and examples. Add **AC-08: Every predefined report executes its analytical relational query on the same invocation-local SQLite model as ad hoc SQL; no parallel custom LINQ report query engine remains.** Existing AC-06 and AC-07 evidence is retained where unaffected; recheck only invalidated interfaces. Do not treat earlier green tests as verification of changed code.

## Focused verification

Use fixed timestamp fixtures and actual SQLite in-process where sufficient, plus representative source CLI invocation on the established Windows executor. The native provider and existing test route have now been demonstrated by the implementer's 49 passing tests at the reviewed revision.

- Verify by source inspection and representative execution that both CLI paths use AnalyticalDatabase (or its coherent replacement), and all report result rows come from actual SQL queries, not precomputed LINQ report aggregates. Check all report types using inexpensive existing fixtures; no new architecture-testing framework.
- Fixed timestamps: a command ending exactly at lower is excluded, one starting exactly at upper is excluded, a positive span crossing the entire window is included with its full duration and clipped coverage; zero-duration and reversed-clock spans are selected by start timestamp, reversed-clock duration remains NULL. Use the original midnight/overlap and pause fixture as a base. Add the source/actor and empty-session contrasts above. Assert actual session rows, event/activity counts and independently known coverage/gaps, not just successful output.
- Compare command and operation reports with independently known counts, sum/average/max and an equivalent ad hoc SQL query on the same fixture, including distinct fingerprints, cross-session exact identities, known versus unknown durations and recorded failure versus anomaly. Test filtering and ranking with deterministic ties where useful. Reuse existing provider parity and mutation-isolation tests rather than add redundant process fixtures.
- Run the existing focused AgentTrace checks during correction and one affected complete `eng/agenttrace/validate.ps1` after the changed implementation. Retain existing manual metrics evidence if the path is unchanged; otherwise a small disposable output/metrics collision check suffices. No new requirement for automated metrics testing or full workbench validation, deployment, release qualification or live runtime sessions.

## Operational correction: unrelated Autoformat blocker

For M0051 only, waive the Autoformat completion operation: the installed formatter rejected the pre-existing intentionally protected historical Razor fixture `docs/research/experiments/M0045/probe/inputs/f2-protected-lf.razor` containing `@preservewhitespace true`. Do not modify the fixture, alter Autoformat policy, or spend time investigating/fixing Autoformat in this assignment. Keep platform-native line endings and normal build/style checks for changed source. Record the waiver and complete AgentTrace verification. This is a milestone-specific exception, not a new general formatting policy. Existing hook recording instructions remain unchanged; no manual lifecycle start/stop required.

## Completion

Update the existing milestone completion note and ledger with actual corrected evidence, material decisions and limitations. Preserve prior evidence as historical, not current validation. Commit and push on PR #79; do not merge, publish or deploy.
