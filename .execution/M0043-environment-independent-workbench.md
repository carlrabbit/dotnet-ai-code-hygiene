# Execution Obligation Ledger — M0043-environment-independent-workbench

**Milestone:** docs/milestones/M0043-environment-independent-workbench.md
**Updated:** 2026-12-07

## Planned obligations

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Ordinary local launcher execution uses its own installation location and explicit channel selection, ignoring obsolete Workbench environment variables. | done | Protocol-3 launchers derive root from their own location and read no Workbench variable; smoke: all three entrypoints report the default deployment with absent and contradictory stale variables (12/12 smoke checks, final run). |
| AC-02 | Provide persistent operator installation-root setup and environment-independent deploy/status commands with explicit disposable-root overrides. | done | eng/setup.ps1 saves the root once (refuses relative and source-overlapping roots without writing); explicit -InstallationRoot is not persisted; status is read-only; smoke steps 1, 2, 5, 12. |
| AC-03 | Upgrade an existing owned protocol-2 installation in place through an explicit recoverable launcher migration, preserving deployments and channel pointers on failure. | done | eng/deploy.ps1 -UpgradeLauncher from a real protocol-2 build of 81fba36: ordinary deploy refused; pre-switch fault leaves state unchanged; post-switch fault restores marker, pointer and bin with identical hashes and the old launcher still resolves; upgrade keeps backup and old deployments; dev.json untouched. |
| AC-04 | Native hooks attribute concurrent sessions and subagents automatically using provider-native identities without inherited AgentTrace identity variables. | done | NativeAttributionTests and NativeHookTests: session `<provider>:<native id>`, actor adds subagent id; two concurrent Claude sessions and a Codex thread with identical tool_use_id stay separate (37/37 AgentTrace tests). |
| AC-05 | Provide persistent operator-controlled command capture, fingerprint-only by default, without an environment-variable or repository-controlled full-capture opt-in. | done | Operator settings file (DotNetAiWorkbench/agenttrace-settings.json) with canonical exact-match lookup; malformed, duplicate or unknown settings fail closed to fingerprint; CommandCaptureTests (4). |
| AC-06 | Provide readable per-session, actor-filtered and combined store reports without merging independent session attribution or fabricating outcomes. | done | report --session, --actor, and --all (per-session groups, no cross-session pairing) covered by NativeAttributionTests; export unchanged. |
| AC-07 | Preserve native registration, manual tracing, historic trace data and existing product/package boundaries; deliver focused executable regression and disposable deployment verification. | done | eng/validate.ps1 ran every stage green (autoformat 139, hygiene core 122 and CLI 46, AgentTrace 37, AgentSkills 36, README policy, self-host); its final repository whitespace gate fails on pre-existing trailing whitespace in docs/milestones/M0042-biome-integration.md from predecessor commit 461331d, outside this milestone; smoke 12/12. |
| DOC-01 | Reconcile directly affected README, architecture, engineering, help, skills and provider planning extension with the new setup, migration and recording workflows. | done | README setup, development, conflict and hook sections, ENGINEERING, ARCHITECTURE, AgentTrace SKILL.md, and EXTENSION.md 0.3.0 updated; eng/validate-readme.ps1 passes. |

Keep all IDs and meanings; mark done only for delivered outcomes. Reconcile all effective IDs with the milestone before COMPLETE. This is operational completeness, not a test/evidence matrix.


## Amendments

| Amendment | Change |
|---|---|
| A1 (2026-12-07) | Existing obligations retained. Reopen AC-02 (F01/F02), AC-03 (F04), AC-07 (F05) and DOC-01 (F03/F04); previous done entries/results are historical until the executor reconciles these corrections. AC-01, AC-04, AC-05, AC-06 remain unaffected. No new or superseded IDs. Reuse unchanged verification evidence; run focused A1 checks as defined in the milestone. |

## A1 correction progress

The executor updates the four affected status cells to reopened at entry, preserves prior results, and appends actual correction results before returning them to done. Prior aggregate invocation was not fully successful; record the exact Git diff check baseline/outcome and avoid claiming a fresh aggregate pass.
