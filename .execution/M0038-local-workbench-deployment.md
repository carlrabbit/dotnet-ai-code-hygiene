# Execution Obligation Ledger — M0038-local-workbench-deployment

> Planner-seeded operational inventory. The milestone is authoritative.

**Milestone:** docs/milestones/M0038-local-workbench-deployment.md
**Updated:** 2026-12-04 implementation; planning amendment A1

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| REM-01 | Remove all runtime package discovery, self-update, install-scope resolution and detached restart machinery, including bypass/state/reporting remnants. | done | Updater, ToolInstallationScope, ReleaseVersion, DetachedProcessStarter and DOTNET_HYGIENE_SKIP_UPDATE removed from source and tests; CLI unit selection 39/39 passes. |
| REM-02 | Preserve Hygiene profile reconciliation, baseline approval, gate semantics and ordinary SDK dependency restore; demonstrate no package-management calls on autonomous stable or preview execution. | done | CliAutonomousNoPackageManagementUnitTests records DotNet invocations and asserts no "tool" verb and no releaseUpdate output; passes in the 39/39 CLI unit selection. |
| DEP-01 | Provide explicit locally configured, complete immutable three-tool binary deployments from clean committed source, without packing or releasing. | done | eng/deploy.ps1 builds complete deployments from the committed tree; smoke deploys A and B from the same commit and verifies all three apphosts (runs 6 and 7). |
| DEP-02 | Provide stable native PATH entrypoints that resolve one selected deployment and transparently preserve arguments, working directory, streams, cancellation and exit code. | done | Smoke forwarding check: skill bytes identical to direct apphost, spaced relative arguments, cwd preserved, product exit code preserved. Ctrl+C propagation not exercised (see limitations). |
| DEP-03 | Provide explicit activation, rollback and status, safe failure and concurrent activation semantics; never overwrite active deployment binaries. | done | Activation, rollback, status and staged-failure checks pass; concurrent activation passes with no torn pointer in runs 6 and 7. Runs 4 and 5 showed unexplained writer failures (see limitations). |
| DEP-04 | Provide session-scoped revision selection for pinned milestone execution and isolated hotfix candidates; invalid selections fail closed. | done | Pinned process held A during activation of B; independent process followed B; invalid and missing overrides exit 70 with no product output. |
| CFG-01 | Keep installation and source-checkout paths machine-local, with explicit setup, configuration validation and no tracked or published machine-specific paths. | done | Configuration refusals (unset, relative, unrelated root, source overlap) and dirty-source refusal pass; scan of tracked changes found no workstation paths in new material. |
| VER-01 | Provide consistent build provenance for all three deployed tools, with unchanged full SemVer --version and discoverable build-info output. | done | --build-info JSON on all three tools matches the direct apphost; scalar --version unchanged (0.13.0-preview.0 in smoke); CLI unit test asserts build-info JSON. |
| REL-01 | Keep optional explicit NuGet release commands coherent, removing obsolete self-update scenarios and bypasses without weakening unrelated package guarantees. | done | Preview-installation scenario and DOTNET_HYGIENE_SKIP_UPDATE removed from eng/release/qualify-hygiene.ps1; other scenarios untouched. Release qualification was not run (no packing or publication in this milestone). |
| DOC-01 | Document initial setup, routine use, activation, session pinning, rollback, migration and diagnosis in user-facing README and engineering/architecture/spec authority. | superseded | A1: replaced by DOC-01.1; planner authored target documentation. |
| DOC-02 | Expose the local deployment/hotfix workflow through CLI help and embedded skills; record the separate-PR and authority boundaries in project planning guidance. | superseded | A1: replaced by DOC-02.1; no duplicated workflow in tool skills. |
| VAL-01 | Deliver focused regression and real disposable Windows deployment/dispatch evidence, including stale-tool collision and isolation, without full release or real consumer mutation. | done | eng/deployment/smoke.ps1 runs 19/19 on runs 6 and 7 (Windows 11, PowerShell 7.7.0, .NET 11 SDK 11.0.100-rc.3) in disposable roots; covers stale-tool CONFLICT, manifest RISK and isolation. Full eng/validate.ps1 aggregate not run in this session. |
| DOC-01.1 | Integrate and factually reconcile planner-authored README, engineering/architecture/spec workflow; remove the planning-only notice at completion, update README validation expectations, and verify examples against delivered commands. | done | Planning notice removed; eng/validate-readme.ps1 now requires the setup heading and documented commands and passes; ENGINEERING.md states the smoke command, exit 70 and the uncovered Ctrl+C path. ARCHITECTURE.md checked for updater wording only. |
| DOC-02.1 | Integrate the planner-authored concise CLI help pointer and build-info/profile-update descriptions from AGENT-HELP; preserve tool-specific skills without duplicating deployment workflow, and reconcile any obsolete usage text if discovered. | done | Help pointer and build-info descriptions in the three CLIs; embedded SKILL.md files contain no update wording; AGENT-HELP M0038 section present. |

## Amendments

| Amendment | Change |
|---|---|
| A1 (2026-12-04) | Planner authored target documentation and exact help text. Superseded DOC-01 with DOC-01.1 and DOC-02 with DOC-02.1; no new or expanded tool skill. All other outcomes unchanged. |

## Completion accounting

Preserve every ID, including superseded rows; update status and brief result only. Effective rows exclude superseded rows, which name their replacements. Effective IDs must match the current milestone and all be done before COMPLETE. Report genuine blockers rather than waive outcomes. Correctness evidence is separate; no per-obligation proof matrix. Keep through review and record a short completion note in the milestone.
