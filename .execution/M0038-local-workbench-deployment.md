# Execution Obligation Ledger — M0038-local-workbench-deployment

> Planner-seeded operational inventory. The milestone is authoritative.

**Milestone:** docs/milestones/M0038-local-workbench-deployment.md
**Updated:** 2026-12-03 planning

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| REM-01 | Remove all runtime package discovery, self-update, install-scope resolution and detached restart machinery, including bypass/state/reporting remnants. | pending | |
| REM-02 | Preserve Hygiene profile reconciliation, baseline approval, gate semantics and ordinary SDK dependency restore; demonstrate no package-management calls on autonomous stable or preview execution. | pending | |
| DEP-01 | Provide explicit locally configured, complete immutable three-tool binary deployments from clean committed source, without packing or releasing. | pending | |
| DEP-02 | Provide stable native PATH entrypoints that resolve one selected deployment and transparently preserve arguments, working directory, streams, cancellation and exit code. | pending | |
| DEP-03 | Provide explicit activation, rollback and status, safe failure and concurrent activation semantics; never overwrite active deployment binaries. | pending | |
| DEP-04 | Provide session-scoped revision selection for pinned milestone execution and isolated hotfix candidates; invalid selections fail closed. | pending | |
| CFG-01 | Keep installation and source-checkout paths machine-local, with explicit setup, configuration validation and no tracked or published machine-specific paths. | pending | |
| VER-01 | Provide consistent build provenance for all three deployed tools, with unchanged full SemVer --version and discoverable build-info output. | pending | |
| REL-01 | Keep optional explicit NuGet release commands coherent, removing obsolete self-update scenarios and bypasses without weakening unrelated package guarantees. | pending | |
| DOC-01 | Document initial setup, routine use, activation, session pinning, rollback, migration and diagnosis in user-facing README and engineering/architecture/spec authority. | pending | |
| DOC-02 | Expose the local deployment/hotfix workflow through CLI help and embedded skills; record the separate-PR and authority boundaries in project planning guidance. | pending | |
| VAL-01 | Deliver focused regression and real disposable Windows deployment/dispatch evidence, including stale-tool collision and isolation, without full release or real consumer mutation. | pending | |

## Completion accounting

Preserve every ID; update status and brief result only. Effective IDs must match the current milestone and all be done before COMPLETE. Report genuine blockers rather than waive outcomes. Correctness evidence is separate; no per-obligation proof matrix. Keep through review and record a short completion note in the milestone.
