# Milestones

## M0001 — CLI Foundation
**State:** done

## M0002 — Hygiene Vertical Slice
**State:** done

Established project-aware C# targets, deterministic findings/rules, text/JSON output, run/finding identities, explain, configuration, persistent ignores, and stable occurrence matching.

## M0003 — Semantic Review Sampling & Escalation
**State:** done

Established bounded semantic review batches and explicit frontier expansion/handoff without embedding model invocation.

## M0004 — Deterministic Rewrites & Installed Agent Tool
**State:** done

Established deterministic `format`/`normalize`, agent-facing CLI help, transactional rewrite behavior, and installed-tool consumer validation.

## M0005 — Supported .NET Profile & Documentation Hygiene
**State:** done

Established the supported .NET hygiene profile, bootstrap/update lifecycle, mandatory profile rules, documentation subject/carrier semantics, and documentation hygiene rules.

## M0006 — Rule Policy Rationale & Semantic Review Separation
**State:** done
**Mode:** AI-executed, human-reviewed

Clarified fixed rule semantics versus enable/disable-only participation, separated language-neutral summary quality from the fixed German-language review policy, and promoted rule-by-rule rationale into current authority.

Primary milestone:

```text
docs/milestones/M0006-rule-policy-rationale.md
```

## M0007 — Modular Analysis Architecture
**State:** done
**Mode:** AI-executed, human-reviewed

Refactored monolithic rule/rewrite execution into independent in-process rule and rewrite modules over a shared lazy repository-analysis session while preserving public behavior.

`REV-M0007-COMPLETION` is durably recorded as approved in the completed M0007 milestone and execution ledger. M0008 does not reopen that completed milestone.

Primary milestone:

```text
docs/milestones/M0007-modular-analysis-architecture.md
```

## M0008 — Rule Locality & Agent Routing Hygiene
**State:** done
**Mode:** AI-executed, human-reviewed

Makes the M0007 logical module boundary physically obvious: stable repository-level `AGENTS.md`, family-based rule folders, one product rule per file, and rule-owned fixed interface text without introducing a metadata/message framework or changing product behavior.

`REV-M0008-COMPLETION` is durably recorded as approved in the completed M0008 milestone and execution ledger.

Primary milestone:

```text
docs/milestones/M0008-rule-locality-and-agent-routing.md
```

## M0009 — Statistical Sampling Core
**State:** done
**Mode:** AI-executed, human-reviewed

`REV-M0009-COMPLETION` is durably recorded as approved in the completed M0009 milestone and execution ledger.

Implements two shared statistically defensible sampling mechanics for future expensive rules: subject-state hazard sampling for individual reinspection guarantees and aggregate population/cohort hazard sampling for dense populations, with deterministic hash-derived randomness, transparent lightweight persistence, and explicit due-versus-observed semantics.

M0009 does not migrate existing rules. Current summary-review SHA-256 ranking and exact five-item maximum sample remain unchanged.

Primary milestone:

```text
docs/milestones/M0009-statistical-sampling-core.md
```

## M0010 — Rule-Owned Remediation & Policy Projection
**State:** done
**Mode:** AI-executed, human-reviewed

`REV-M0010-COMPLETION` is durably recorded as approved in the completed M0010 milestone and execution ledger.

Makes rule IDs the semantic owners of diagnosis, deterministic format/normalize remediation, and hygiene-generated EditorConfig policy. Splits the current opaque rewrite policies into explicit configurable rules and advances the supported profile to v2 so braces/accessibility become independent disableable policies while preserving default behavior.

Primary milestone:

```text
docs/milestones/M0010-rule-owned-remediation-and-policy-projection.md
```

## M0011 — Statistical Semantic Review Adoption
**State:** awaiting human review
**Mode:** AI-executed, human-reviewed

Migrates the two documentation-summary semantic reviews to M0009 subject-state hazard sampling, adds aggregate-sampled architectural BORINGness review with planner escalation, and adds explicit accepted-review observation so sampling history advances only from actual acceptable review evidence.

Primary milestone:

```text
docs/milestones/M0011-statistical-semantic-review-adoption.md
```

## M0012 — Activity-Based Sampling Age
**State:** implementation complete; awaiting human review
**Mode:** AI-executed, human-reviewed

Replace elapsed-day hazard with a minimal project-scoped source-churn age approximation while keeping the two statistical samplers and rule-owned hazard contracts. M0012 is implemented; the 365-unit scale remains uncalibrated and M0013 remains a separate future experiment.

Primary milestone: `docs/milestones/M0012-activity-based-sampling-age.md`.

## M0013 — Cross-Repository Sampling Age Experiment
**State:** awaiting human review; mechanical replay complete, effectiveness inconclusive
**Mode:** AI-executed, human-reviewed

Replay and compare sampling policies across diverse repositories, then publish reproducible findings in project documentation. Depends on completed M0012.

Primary milestone: `docs/milestones/M0013-cross-repository-age-validation.md`.

## M0014 — Sampling Selection Displacement Analysis
  **State:** awaiting human review; execution evidence prepared
**Mode:** AI-executed, human-reviewed; investigation

Compare candidate-level B-versus-C selection overlap, displacement, first-selection checkpoint timing and cap saturation using frozen M0013 evidence. Distinguish synthetic scheduling from semantic quality; preserve private evidence boundaries.

  Primary milestone: `docs/milestones/M0014-sampling-selection-displacement.md`; report: `docs/research/ACTIVITY-AGE-SELECTION-COMPARISON.md`; review request: `.review/REV-M0014-COMPLETION.md`.

## M0015 — Gate-Local Semantic Sampling: Design and Prototype
**State:** Stage C evidence reconciled — 16 submitted judgments validated and analyzed; broader semantic effectiveness inconclusive; milestone human review outstanding
**Mode:** AI-executed, human-reviewed

Primary milestone: `docs/milestones/M0015-gate-local-sampling-prototype.md`.

## M0016 — Production Gate-Local Semantic Review
**State:** implementation complete; awaiting human review
**Mode:** AI-executed, human-reviewed

Replaces production hazard/age scheduling for the three existing semantic-review rules with bounded gate-local selection. Adds explicit PR-base inspection and `--review-all`, preserves the review lifecycle and legacy sampling records, and records only explicit accepted observations.

Primary milestone: `docs/milestones/M0016-production-gate-local-semantic-review.md`.

## M0017 — Semantic Hygiene Rule Expansion
**State:** complete; project-owner approval recorded 2026-10-13; PR #18 remains open for independent review on `implementation/m0017-semantic-hygiene-expansion`
**Mode:** AI-executed, human-reviewed

One consolidated milestone: reframe the existing control-flow visual-block signal as a non-prescriptive review candidate, and add gate-local semantic-review rules for type responsibility, test quality, and ordinary comment intent. Verification concerns deterministic discovery, selection, context, state and installed-tool contracts; model judgment and quality/usefulness certification are expressly outside milestone validation. M0017 builds on M0016 as merged into `main` at `ec8ec547`.

Primary milestone: `docs/milestones/M0017-semantic-hygiene-rule-expansion.md`.
Planning-seeded ledger: `.execution/M0017-semantic-hygiene-rule-expansion.md`.

## M0018 — Autonomous Hygiene Lifecycle
**State:** complete; approved 2026-10-18 (PR #19 remains open)
**Mode:** AI-executed, human-reviewed

Makes `dotnet hygiene` the no-argument autonomous entrypoint for bootstrap, report/snapshot-bound baseline approval, authoritative deterministic formatting, fail-closed gate detection, selected-only grouped semantic-review work, and truthful lifecycle reporting. The exact installed 0.10.0 package, ancestor local-manifest update scope, approval boundary, and manual diagnostics are covered by the Windows/.NET 11 validator. The project owner/authorized delegate approval is recorded in `.review/REV-M0018-COMPLETION.md`; PR #19 remains open and unmerged. `--yolo-all` is deferred to M0019.

Primary milestone: `docs/milestones/M0018-autonomous-hygiene-lifecycle.md`.
Execution ledger: `.execution/M0018-autonomous-hygiene-lifecycle.md`.

## M0019 — Exhaustive Read-Only Hygiene Audit
**State:** awaiting human review (VAL-01–VAL-05 complete; VAL-06 pending)
**Mode:** AI-executed, human-reviewed

Adds an explicitly authorized full-repository hygiene audit (dotnet hygiene --yolo-all) that evaluates all enabled rule populations without bounded normal semantic sampling and produces a read-only problem/uncertainty report. Neither remediation nor dependency tracking is part of M0019. Planning is based on main after M0022, and M0020's validation infrastructure is retained.

Primary milestone: docs/milestones/M0019-exhaustive-read-only-hygiene-audit.md.
Planning-seeded ledger: .execution/M0019-exhaustive-read-only-hygiene-audit.md.

## M0025 — Semantic Rule Portfolio and Relationship-Based Review Work
**State:** implementation merged in PR #28 on 2026-11-21; review/closure evidence remains in the milestone and review record
**Mode:** AI-executed, human-reviewed

Replaces three omnibus semantic-review contracts with 17 focused rules and adds source-backed relationships, bounded evidence packages, a shared ten-obligation general-review budget, and lazy context enrichment. The nine modernization families retain their separate five-package budget.

Primary milestone: `docs/milestones/M0025-semantic-rule-portfolio.md`.
Planning-seeded ledger: `.execution/M0025-semantic-rule-portfolio.md`.


## M0026 — Workbench Monorepo Foundation and Standalone Autoformat Extraction
**State:** implementation in progress on `planning/m0026-workbench-autoformat-extraction`
**Mode:** AI-executed, human-reviewed

Introduces a one-repository workbench solution and independently packed `dotnet autoformat` CLI with the existing fixed .NET 11 SDK formatter policy. The legacy `dotnet hygiene` executable remains operational as a transitional review host, delegating mechanical formatting to the new Autoformat engine. SQLite indexing, a standalone Autoreview executable, IPC/HTTP, plugins and additional XML/Razor canonicalizers are separate future workstreams.

Primary milestone: `docs/milestones/M0026-workbench-monorepo-autoformat-extraction.md`.
Planning-seeded ledger: `.execution/M0026-workbench-monorepo-autoformat-extraction.md`.

## M0028 — Guide 1.0.0 Adoption and Autoformat Field Exploration
**State:** complete; target Draft PR #13 open and unmerged with confirmed compile-breaking source-loss warning
**Mode:** AI-executed; no formal human acceptance gate

Installed the pinned Agentic Project Guides 1.0.0 snapshot and reconciled agent routing and the two inherited unconditional evidence mandates. A disposable Autoformat exploration on `dotnet-nuget-content` converged after two passes, but its raw output removed required NuGet imports and failed a diagnostic build. The unmodified output and separate policy setup are exposed in the explicitly marked DO NOT MERGE [target Draft PR #13](https://github.com/carlrabbit/dotnet-nuget-content/pull/13). No target tests or release qualification were run.

Primary milestone: `docs/milestones/M0028-guide-100-autoformat-field-exploration.md`.
Execution ledger: `.execution/M0028-guide-100-autoformat-field-exploration.md`.
Exploration report: `docs/research/M0028-autoformat-dotnet-nuget-content-exploration.md`.

## M0029 — SDK Restore Integration and Autoformat Revalidation
**State:** complete; SDK restore, one-pass convergence and collection-expression eligibility corrected; target Draft PR #14 remains DO NOT MERGE for separate review
**Mode:** AI-executed; no mandatory human acceptance gate

Enabled SDK-native restore by default with explicit `--no-restore` opt-in, corrected one-pass convergence and collection-expression eligibility, and removed automatic breaks before member-access operators. The initial NuGet-content output contained 176 blank-before-dot anomalies across seven files; the fresh-baseline rerun has zero, preserves required imports and collection-expression eligibility, builds in the focused diagnostic, and converges in one pass. Its raw delta is appended to existing [target Draft PR #14](https://github.com/carlrabbit/dotnet-nuget-content/pull/14), which remains DO NOT MERGE for separate review; original Draft PR #13 remains unchanged. No target tests or release qualification were run.

Primary milestone: `docs/milestones/M0029-sdk-restore-and-autoformat-revalidation.md`.
Execution ledger: `.execution/M0029-sdk-restore-and-autoformat-revalidation.md`.
Revalidation report: `docs/research/M0029-autoformat-nuget-content-revalidation.md`.

## M0030 — Autoformat Source Safety, Check-Mode Performance, and Rewrite Coverage
**State:** implementation complete in [PR #41](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/41) on `implementation/m0030-autoformat-correctness-check-performance`, targeting `planning/m0030-autoformat-correctness-check-performance`
**Mode:** AI-executed; no formal human acceptance gate

Corrected invalid sized-array declaration rewrites and the observed YADG layout defects, restored solution-aware batching in check-only previews, and strengthened direct source-to-source coverage across the nine modernization families. The fresh-baseline YADG raw output is appended to the existing [Draft PR #22](https://github.com/carlrabbit/yadg/pull/22), which remains open and DO NOT MERGE. One execution time per workload is recorded; the full check and no-restore workloads improved materially while single-file check time did not. The diagnostic build exposed one baseline-existing nullable assignment error. No target tests or release qualification were run.

Primary milestone: `docs/milestones/M0030-autoformat-correctness-check-performance.md`.
Planner-seeded ledger: `.execution/M0030-autoformat-correctness-check-performance.md`.

## M0031 — Mutation-Only Autoformat Execution
**State:** complete on `planning/m0031-mutation-only-autoformat`
**Mode:** AI-executed; no formal human acceptance gate

Remove formatter `--check` and `--changed` across standalone Autoformat and the transitional Hygiene formatting adapter, and delete shadow/preview workspace execution. Preserve direct Git-checkpointed source edits, actual SDK-batched style/whitespace phases, all nine opinionated canonicalization families, explicit/full source selection, truthful output and source safety. The separate read-only `dotnet hygiene check --changed` semantic-review workflow remains intact. CI or agents can run the mutator in a disposable clean checkout and inspect Git differences; there is no Autoformat-specific verifier. No new formatter or release qualification.

Primary milestone: `docs/milestones/M0031-mutation-only-autoformat.md`.
Planner-seeded ledger: `.execution/M0031-mutation-only-autoformat.md`.

## M0032 — Local Agent Session Tracing CLI
**State:** implementation complete; awaiting review
**Mode:** AI-executed; no formal human acceptance gate

Amended planning contract: implement an independent **append-only, event-only** `agenttrace` CLI. Caller-chosen session and optional actor keys group concurrent agents (for example PR work); start/pause/resume/stop are non-gating event annotations. The agent executes commands itself and records exact command begin/end text and results; no process runner or generated session/run/event handles. Concurrent same-command spans correlate by deterministic fingerprint and optional caller label, with FIFO/ambiguity disclosure. Sensitive commands retain only a flagged unkeyed hash and optional caller label, never a command name or full text; the label is not required. A truncated JSONL tail must be safely handled before any subsequent append. Support default JSONL and configured SQLite WAL (including external absolute paths), human reports and complete agent-readable export. No hooks or model/MCP/OTel integration. Focused CLI/store tests are milestone evidence; installed-tool qualification remains a release concern.

Primary milestone: `docs/milestones/M0032-agent-cli-session-tracing.md`.
Planner-seeded ledger: `.execution/M0032-agent-cli-session-tracing.md`.

## M0033 — Self-Contained Agent Skills for Workbench CLIs
**State:** implementation complete; awaiting review
**Mode:** AI-executed; no formal human acceptance gate

Bundle a portable, canonical Agent Skills `SKILL.md` within each current independent CLI (Autoformat, transitional Hygiene and AgentTrace). Every application exposes a read-only `skill show` stdout mode and an explicit `skill sync --target <skills-root> [--force]` to create/update its named local skill folder. Synchronization is idempotent and uses an ownership fingerprint to prevent overwriting local edits or unrelated skills. The same canonical bytes serve both modes and remain available from the compiled standalone tool. No separate skill repositories, registries, agent-specific plugins or background synchronization.

The planning branch also directly upgrades the complete vendored Agentic Project Guides snapshot and matching `.guide-profile.json` pin from **1.0.0 to 1.1.1**; no guide-upgrade work is delegated to the feature implementer.

Primary milestone: `docs/milestones/M0033-self-contained-agent-skills.md`.
Planner-seeded ledger: `.execution/M0033-self-contained-agent-skills.md`.

## M0034 — Two-Repository Autoformat Review Experiments
**State:** A4 implemented and focused-verified in PR under review; regeneration deferred, REVIEW-01 pending; M0034 not closed
**Mode:** AI-executed investigation plus bounded Autoformat correction; two disposable target PRs left open and unmerged

Apply current mutation-only Autoformat once to fresh `main` clones of `carlrabbit/yadg` and this workbench repository. Initialize/verify policy, preserve raw C# output in new Draft DO NOT MERGE PRs, and run one diagnostic root-solution build per repository. The initial experiments are complete. A2 regenerated both Draft PRs and completed diagnostic builds. A3 corrected premature readability wrapping with one post-SDK layout pass. A4 implements final-layout statement/member boundaries and leading logical/pattern operators in the existing final operation. It also matches the first-run argument layout to SDK behavior when a logical argument wraps, preserving byte-identical complete normalization. Focused `CorrectionContractTests` passed 25/25 and `CanonicalizerTests` passed 30/30. PR #60 remains reviewed evidence; further regeneration is deferred pending separate owner authorization. No additional speculative rule families, broad tests or release qualification. M0034 remains open for corrected experiment regeneration, final human review and DOC-01 completion.

Primary milestone: `docs/milestones/M0034-two-repo-autoformat-review-experiments.md`.
Planner-seeded ledger: `.execution/M0034-two-repo-autoformat-review-experiments.md`.

## M0035 — Unified Workbench Versioning and NuGet Publication
**State:** integrated into main (PR #50)
**Mode:** AI-executed; no formal human acceptance gate

One global workbench version, prerelease-by-default SDK packaging and common release preparation, explicit stable and publication switches, complete coordinated candidate manifests, exact-artifact local qualification and resumable single-feed publication for Autoformat, Hygiene and AgentTrace. No actual public publication or remote tags/releases. M0034 (#48) is independent; preserve both index entries when integrating.

Primary milestone: `docs/milestones/M0035-unified-workbench-nuget-release.md`.
Planner-seeded ledger: `.execution/M0035-unified-workbench-nuget-release.md`.

## M0036 — Hygiene Test Architecture and Interoperability Redesign
**State:** integrated into main (PR #53; implementation PR #54 accepted)
**Mode:** AI-executed; no formal human acceptance gate

Establish project-local Unit/Interop/Gate/Release/Stress ownership; separate Hygiene external acquisition/execution from behavior, migrate Core/CLI suites to cheap deterministic checks, keep minimal actual interoperability and one representative source gate, and measure comparable execution costs. Broader workbench reconciliation follows; pinned guide unchanged. Preserve M0034 index on integration.

Primary milestone: `docs/milestones/M0036-hygiene-test-architecture.md`.
Planner-seeded ledger: `.execution/M0036-hygiene-test-architecture.md`.

## M0037 — Workbench Execution Metrics and Autoformat Execution Architecture
**State:** implementing; A1 bounded continuation after draft PR #66
**Mode:** AI-executed; no formal human acceptance gate

One shared opt-in execution record across Autoformat, Hygiene and AgentTrace, with monotonic hierarchical timing, workload, scoped CPU/memory/I/O and honest availability. Correct Autoformat discovery, assignment, solution batching, project acquisition, restore ownership and redundant file processing; bounded SDK consolidation decision. Comparable before/after runs on disposable Workbench and YADG A4 baselines; preserve M0034 review and existing release/test ownership. No hard timing gate, new published tool or telemetry service.

Primary milestone: `docs/milestones/M0037-execution-metrics-autoformat-architecture.md`.
Planner-seeded ledger: `.execution/M0037-execution-metrics-autoformat-architecture.md`.

## M0038 — Local-first Workbench Deployment and Removal of Self-updating
**State:** COMPLETE — A4 integration verified and accepted (2026-12-05)
**Mode:** AI-executed; ordinary PR review

Retire all executable-managed package discovery/update/restart behavior, preserve repository-profile lifecycle, and introduce explicitly configured machine-local immutable three-tool deployments, stable PATH commands, explicit activation/rollback and session-scoped hotfix candidates. NuGet remains the explicit fallback and intended public release path. A1 supplies planner-authored README/engineering/architecture and CLI help text; existing skills remain tool-specific. A2 adopts trusted-local 80/20 assurance, fixes protocol-based launcher reuse across worktrees and narrows correction verification. A3 adds concise discovery pointers to existing skills and corrects Hygiene agent help and README prerequisites. No machine-specific paths in public source, no real installation mutation in milestone validation. A4 integrates the merged M0037 metrics/Autoformat and guide 1.2.0 plus the M0034 documentation reconciliation; focused combined verification passed.

Primary milestone: `docs/milestones/M0038-local-workbench-deployment.md`.
Planner-seeded ledger: `.execution/M0038-local-workbench-deployment.md`.

## M0039 — Two-channel workbench deployment and direct agent workflow
**State:** COMPLETE — implemented and focused two-channel deployment check passed (2026-12-05)
**Mode:** AI-executed; ordinary PR review

Replace M0038 arbitrary revision pinning with default and shared dev channels, remove selection/activation scripts, explicitly migrate launcher protocol and simplify routine consumer instructions. Provide reusable declarative planner extension for direct AgentTrace usage and scoped Autoformat completion, with no executable integration or automatic adoption. Keep NuGet and product contracts unchanged; one focused disposable deployment check.

Primary milestone: `docs/milestones/M0039-two-channel-workbench-and-planning-extension.md`.
Planner-seeded ledger: `.execution/M0039-two-channel-workbench-and-planning-extension.md`.

## M0040 — Autoformat execution consolidation and processing architecture
**State:** COMPLETE — accepted under owner-approved A1 (2026-12-06); repeat-run instability is a documented limitation, not a gate. PR #69.
**Mode:** AI-executed; ordinary independent PR review

Retire IDE0004/IDE0005 and migrate managed policy; derive one combined SDK invocation per necessary workspace, preserve format-only behavior, narrow selected-file policy acquisition, share effective syntax context, parallelize local processing and measure representative disposable runs. Retain Roslyn and SDK rule ownership; no Biome/Razor implementation yet. Independent of M0039; reconcile index on integration.

Primary milestone: `docs/milestones/M0040-autoformat-execution-consolidation.md`.
Planner-seeded ledger: `.execution/M0040-autoformat-execution-consolidation.md`.

## M0041 — AgentTrace native Claude Code and Codex hooks
**State:** complete — A1 review corrections delivered (original implementation and A1 corrections on PR #70; field testing and release qualification deferred)
**Mode:** AI-executed; ordinary PR review

Hook-first recording with the existing manual vocabulary and stores, minimal source/invocation metadata, explicit user registration, documented payload fixtures and deferred real-world agent testing. Independent of M0040; preserve both index entries.

Primary milestone: `docs/milestones/M0041-agenttrace-native-hooks.md`.
Planner-seeded ledger: `.execution/M0041-agenttrace-native-hooks.md`.

## M0042 — Opt-in Biome integration
**State:** COMPLETE — A3 accepted on PR #71; planner integration reconciliation with M0041, localized follow-ups recorded; release qualification deferred.
**Mode:** AI-executed; ordinary PR review

Standalone Autoformat integrates project-local Biome for frontend/document languages, explicit root policy, curated JS/TS fixes, native formatting, shared selection/reporting and no C# acquisition for non-C# paths. No bundled dependency, Razor or convergence gate. Independent of M0041; preserve both index entries.

Primary milestone: `docs/milestones/M0042-biome-integration.md`.
Planner-seeded ledger: `.execution/M0042-biome-integration.md`.

## M0043 — Environment-independent Workbench setup and native trace attribution
**State:** COMPLETE — accepted under owner-approved A1 (2026-12-07); PR #72 documentation closure
**Mode:** AI-executed; ordinary independent PR review

Eliminate recurring Workbench/AgentTrace environment setup, persist operator-local installation and command-capture settings, explicitly upgrade existing protocol-2 launchers in place, use native hook identities to distinguish concurrent sessions/actors in one sink, and expose focused/combined reports. Preserve history, hook registration, manual tracing and ordinary tool contracts; no project-management semantics, real operator migration or release qualification.

Primary milestone: `docs/milestones/M0043-environment-independent-workbench.md`.
Planner-seeded ledger: `.execution/M0043-environment-independent-workbench.md`.

## M0044 — Razor formatting foundation
**State:** COMPLETE — A6 modern Roslyn tokenizer correction verified on PR #73 (2026-12-07; full aggregate 216 total, 0 failed, 3 native Biome skips). Merged via PR #73 at ef2dadc; prior aggregate: 209 passed, 0 failed, 3 native Biome skips.
**Mode:** AI-executed; ordinary independent PR review

Built-in Razor layout with installed consumer-selected SDK parser, isolated Roslyn dependency graph, strict whitespace-optimization policy, malformed-source skips, protected text and layout-only embedded C#, shared C# → Razor → Biome coordinator. No extraction, organizer, redistribution or release. M0045 accepted investigation evidence; M0043 merged into the accepted baseline.

Primary milestone: `docs/milestones/M0044-razor-formatting-foundation.md`.
Planner-seeded ledger: `.execution/M0044-razor-formatting-foundation.md`.

## M0045 — Razor parser feasibility experiment
**State:** COMPLETE — planner reviewed and owner accepted (2026-12-07; PR #74); production architecture remains M0044 planning-owned.
**Mode:** AI-executed; ordinary independent PR review

Probe the actual SDK-shipped Razor compiler in disposable scratch projects, component-mode parsing, full-fidelity traversal, independent source-boundary assertions and compatibility with the current Workbench Roslyn dependency graph. Retain reproducible evidence, including negative findings. M0044 remains a planning draft; no extraction, formatter implementation, production dependency change or release qualification. Independent branch from M0042 main; preserve M0043/M0044 index entries during planner reconciliation.

Primary milestone: `docs/milestones/M0045-razor-parser-feasibility.md`.
Planner-seeded ledger: `.execution/M0045-razor-parser-feasibility.md`.
Research note (non-authoritative): `docs/research/M0045-razor-parser-feasibility.md`; reproducible probe: `docs/research/experiments/M0045/`.

## M0046 — Biome project-owned file exclusions
**State:** COMPLETE — merged PR #75 at 1dc21cf2b8fa2d9c0eb294d8ed8f658f5bc98d1e. 16 focused passes in 58 s; pre-A1 aggregate 234/234 retained; deferred validation addressed by M0047.
**Mode:** AI-executed; ordinary independent PR review

Preserve consumer-owned native Biome root exclusions during explicit adoption and use them before selection preflight, ownership and native batches. Keep canonical mechanical policy, native source processing, existing size bound and shared lifecycle. No separate ignore configuration, generated-file heuristic, legacy Biome migration, consumer integration or release qualification.

Primary milestone: `docs/milestones/M0046-biome-project-exclusions.md`.
Planner-seeded ledger: `.execution/M0046-biome-project-exclusions.md`.

## M0047 — Validation performance assessment
**State:** COMPLETE — planner accepted PR #76; post-M0046 validation green, six concurrency configurations measured; optimization follows M0048 (2026-12-07).
**Mode:** AI-executed; ordinary independent PR review

Correct the source-confirmed quadratic and unordered byte assertions, retain real coverage, measure dominant native fixture and SDK/test-runner costs with one bounded post-M0046 Autoformat aggregate and Hygiene Unit selection. No test architecture redesign, product changes or release; planner decides optimization from evidence.

Primary milestone: `docs/milestones/M0047-validation-performance-assessment.md`.
Planner-seeded ledger: `.execution/M0047-validation-performance-assessment.md`.
Research: `docs/research/M0047-validation-performance-assessment.md`.

## M0049 — Project-owned native configuration and minimal Autoformat reporting
**State:** CORRECTIONS REQUIRED — C2 focused native configuration verification; A3 accepted (2026-12-08)
**Mode:** AI-executed; ordinary independent PR review

Delegate native Biome eligibility/size and SDK C# effective configuration to project-owned native settings; seed defaults only when absent. Remove C# structural conformity and Hygiene profile coupling; reject known incompatible native preferences in normalize through existing Roslyn context, retain authorized scope, project context and custom transformations, simplify reporting. M0048 reserved for independent validation performance planning. No consumer deployment or release.

Primary milestone: `docs/milestones/M0049-native-biome-selection.md`.
Planner-seeded ledger: `.execution/M0049-native-biome-selection.md`.
Correction: `docs/milestones/M0049-native-biome-selection-C1.md`.
Amendment A3: `docs/milestones/M0049-native-biome-selection-A3.md` (Hygiene dormant; direct installation of active tools).
Final correction C2: `docs/milestones/M0049-native-biome-selection-C2.md`.

## M0050 — Platform-native line endings
**State:** COMPLETE — accepted correction review 2026-12-09, PR #78, reviewed implementation `9b079b0cba1fae48dead349fa58a9a42b14d96fe`.
**Mode:** AI-executed; ordinary independent PR review

Platform-native ordinary text generation, Git LF storage, native Autoformat seeds and narrow Git preflight across existing CLI entrypoints. Existing project configuration preserved; no automatic migration or extra check command. Windows validation accepted; Unix integration and deployment not performed at milestone acceptance.

Primary milestone: `docs/milestones/M0050-platform-native-line-endings.md`.
Planner-seeded ledger: `.execution/M0050-platform-native-line-endings.md`.

## M0051 — AgentTrace analytical reporting and SQL querying
**State:** COMPLETE — owner accepted after final independent review 2026-12-09; PR #79, reviewed implementation `809e23dcc3d4f826a24fbc8ef6357d79b029ee0d`.
**Mode:** AI-executed; ordinary independent PR review

Compact predefined reports and composable filters, provider-independent transient SQLite analytical model shared by built-in reports and ad hoc SQL, existing recording and export preserved. No persistent analytics, security framework or deployment.

Primary milestone: `docs/milestones/M0051-agenttrace-analytical-reporting.md`.
Planner-seeded ledger: `.execution/M0051-agenttrace-analytical-reporting.md`.
Amendment A1: `docs/milestones/M0051-agenttrace-analytical-reporting-A1.md`.

## M0052 — Hygiene scanner redesign and performance simplification
**State:** COMPLETE — owner accepted after final independent C3 review (2026-12-10); PR #81, reviewed implementation `f2a3f5341ff78829e023c3bbaec6f5cd92ec567d`.
**Mode:** AI-executed; ordinary independent PR review

Read-only full/exact-commit differential scanning with rule-specific locality, no sampling or review persistence, retained 20 rules, consolidated Git acquisition, simpler tests and comparative performance evidence. Hygiene remains outside active distribution and routine validation.

Primary milestone: `docs/milestones/M0052-hygiene-scanner-redesign.md`.
Planner-seeded ledger: `.execution/M0052-hygiene-scanner-redesign.md`.
Technical implementation seeds: `docs/milestones/M0052-hygiene-scanner-redesign-technical-seeds.md`.
Correction: `docs/milestones/M0052-hygiene-scanner-redesign-C1.md`.
Correction: `docs/milestones/M0052-hygiene-scanner-redesign-C2.md`.
Correction: `docs/milestones/M0052-hygiene-scanner-redesign-C3.md`.

## M0053 — AgentTrace provider-native token accounting
**State:** COMPLETE — owner accepted after final independent C7 review (2026-12-17); PR #82, reviewed implementation `1ee5343cbd97c346753c2767fc3b1c73da18fc19`.
**Mode:** AI-executed; ordinary independent PR review

Hook-triggered incremental Claude Code and Codex token capture with independent native accounting, provider/capture version provenance, complete/partial/failed diagnostics, replay-safe JSONL/SQLite persistence and provider-specific reports on the existing SQL engine. No cross-provider normalization, historical import, background service, cost estimates or deployment. Bounded actual-runtime verification inside the milestone.

Primary milestone: `docs/milestones/M0053-agenttrace-token-accounting.md`.
Planner-seeded ledger: `.execution/M0053-agenttrace-token-accounting.md`.
Correction: `docs/milestones/M0053-agenttrace-token-accounting-C1.md`.
Amendment A1: `docs/milestones/M0053-agenttrace-token-accounting-A1.md` (authoritative Codex response records; no legacy cumulative accounting).
Correction: `docs/milestones/M0053-agenttrace-token-accounting-C2.md`.
Correction: `docs/milestones/M0053-agenttrace-token-accounting-C4.md` (C3 was prompt-only).
Correction: `docs/milestones/M0053-agenttrace-token-accounting-C5.md`.
Correction: `docs/milestones/M0053-agenttrace-token-accounting-C6.md`.
C7 was a focused correction prompt, recorded as the C6 follow-up in the milestone and ledger.

## M0054 — AgentTrace configuration, stable native routing and low-latency Native AOT deployment
**State:** COMPLETE — owner accepted after independent C1 review (2026-12-17); PR #83, reviewed implementation `43a1b9c5a4f9ae632f61ad1d93ba6d5a25a27ed8`.
**Mode:** AI-executed; ordinary independent PR review

Repository-owned capture policy and logical SQLite destination selection, one operator-local mapping, common resolver, stable provider-session binding, quiet unattributable callbacks and observational CWD mismatch evidence. Preserve native token accounting, existing stores and transient analytics. Add reproducible process-level benchmarks, early ingest dispatch, efficient storage opening and full win-x64 Native AOT AgentTrace in the existing local deployment. No daemon, orphan logging, real workstation deployment, public package change or history migration.

Primary milestone: `docs/milestones/M0054-agenttrace-configuration-routing.md`.
Planner-seeded ledger: `.execution/M0054-agenttrace-configuration-routing.md`.
