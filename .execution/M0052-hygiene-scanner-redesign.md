# Execution Obligation Ledger — M0052-hygiene-scanner-redesign

**Milestone:** docs/milestones/M0052-hygiene-scanner-redesign.md
**Updated:** 2026-12-10 (final planner acceptance; owner authorized merge)

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Read-only full/exact-commit differential CLI, rule selection/config/help | done | `check [--base] [--rule] [--output]`, `rules`, `help --agent`, skill; validation before any Git/project work; exit codes 0/2/3/4/5. `CliUnitTests`, `ConfigurationUnitTests`, Gate. |
| AC-02 | Consolidated Git acquisition and real Git boundary | done | Exactly 4 Git processes for any changed-file count, none for full scans; `GitInteropTests` (divergent history, staged/unstaged cancellation, untracked, delete, rename, spaces/non-ASCII, leading dash, invalid ref, clean delta, growing counts with observed process counts). |
| AC-03 | 20 retained rules, rule-specific locality, unsampled results | done (C3 ownership correction applied) | C1 corrected: rule-owned relationship locality, individual abstraction relationships, occurrence matching. Original evidence: All 20 rules use `RuleContext` projection-based admission with `localityReason`; no sampling or candidate cap; per-candidate 8 excerpts / 24,000 bytes. `LocalityTests` (16), `RuleBehaviorTests`, `SdkInteropTests`. |
| AC-04 | Remove obsolete profile/workflow/audit/modernization machinery | done | Removed engine, profile, audit, formatter delegation, baseline/review/tickets/sampling, modernization and code-style rules, CodeStyle host and dependencies; old `.hygiene` consumer files untouched and ignored. |
| AC-05 | Simplified tests and retained meaningful coverage | done (C3 focused regressions added) | C1 added 15 locality tests and one real-Git deletion case. Original evidence: 147 Unit tests replaced by 43 Unit + 6 Interop + 1 Gate, preserving documentation semantics (EC17–EC21), observation, Git, SDK, CLI and gate guarantees; lifecycle/audit/modernization suites deleted with their code. |
| AC-06 | Comparable performance measurements and residual cost analysis | done (measurements accepted; C3 caller reuse implemented) | C1 relationship facts shared; comparative measurements in the milestone Completion note (C1 section). Original: See milestone Completion note. |
| DOC-01 | Reconcile direct product authority and agent help | done (C3 limitation clarification recorded) | C1 reconciled PROJECT-GUIDANCE, DOCUMENTATION, HYGIENE, agent help, skill and dormant reference. Original: HYGIENE spec rewritten; dormant reference, AGENT-HELP, SPECS, ENGINEERING, ARCHITECTURE updated; sampling/profile/review/rewrite/workflow specs marked historical; skill and `help --agent` rewritten. |

## C1 — Planner correction tracking

Reviewed head: d59c5bf92207aa3bdf2415a1bf498cbe9eb92ab0. Earlier implementation evidence above is preserved. AC-01/02 largely accepted and AC-04 accepted; preserve their guarantees. C1 is the effective correction contract.

| ID | Parent obligations | Required correction | Status / evidence |
|---|---|---|---|
| C1-01 | AC-03 | Rule-owned cross-file/deletion locality | done: scanner no longer skips deletion-only C# deltas; ChangeFacts.DeletedSources; indirection enumerates all documents and admits unchanged forwarders by changed callee contract (anchor = changed callee); direct-rule audit documented in HYGIENE spec. Tests: UnchangedForwarder…, DeletionOnlyDelta… (scripted scanner) and real-Git SdkInteropTests deletion case. |
| C1-02 | AC-03 | Individual abstraction relationships and changed-side anchors | done: AbstractionNecessity v4 compares individual base-list entries, resolves removed entries in context, handles deleted files (owning project, then references; ambiguity noted), rename survival, project-qualified identity, partial parts. 7 tests. |
| C1-03 | AC-03, AC-05 | Occurrence-aware signal matching and rule-specific removal relevance | done: AdmitSignal pairs occurrences (position, content, move) and admits a removal only through a rule predicate (broader catch after removed catch; release of the same resource); ordinals assigned to every confirmed signal so identities match between modes. 4 tests; RemovedSibling test replaced. |
| C1-04 | AC-06 | Shared relationship facts and focused comparative measurements | done: implementations, consumers, callers and test-reference families are enumerated once per command in a symbol-keyed index (assembly + doc-comment ID); counter asserted in two tests with per-candidate evidence. Measurements: milestone Completion note. |
| C1-05 | AC-05 | Discriminating compact locality regressions | done: extended Scenario/LocalityTests; positive and negative admission with expected subject, project, anchor and reason. |
| C1-06 | DOC-01 | Reconcile operative authority and completion evidence | done: PROJECT-GUIDANCE, DOCUMENTATION, HYGIENE, AGENT-HELP, ENGINEERING, skill, help and dormant reference. |

## C2 — Focused planner correction tracking

Reviewed head: 6387d58eec1dc995ac934cf15dd27fd27535fd23. C1-03 and performance architecture accepted; retain C1 validation and measurements as historical evidence. C1-01/02 and relationship identity require residual corrections. C2 defines outstanding work. Planner removed the two trailing-whitespace lines from C1; final whitespace check remains to be run.

| ID | Parent obligations | Required correction | Status / evidence |
|---|---|---|---|
| C2-01 | AC-03 | Boundary ownership reaches unchanged cross-project consumers | done: boundary admits unchanged cross-project consumers by changed provider header; provider project via declaring syntax; primary anchor = provider; tests UnchangedConsumer…, ProviderBodyOnly…, real MSBuild case in SdkInteropTests. |
| C2-02 | AC-03 | Qualified abstraction/deletion/move identity | done: old base entries and deleted files bound transiently in the owning project (qualification/usings/aliases kept); move needs project + declaration identity + resolved abstraction; ambiguity and unbound names disclosed. 4 tests. |
| C2-03 | AC-03, AC-06 | Isolate relationship evidence by actual project/symbol identity | done: KeyOf = owning source project (from declaring tree) + doc-comment ID, assembly identity for metadata; Callers compared by key; AssemblyName added to controlled projects; same-assembly-name and ProjectReference tests. |
| C2-04 | AC-03, AC-05, DOC-01 | Residual relationship scope, focused regressions and reconciliation | done: deleted tests select surviving production contracts (test-coverage v5); deleted provider/callee callers disclosed, not invented; HYGIENE spec and agent help updated; 2 tests. |

## C3 — Final planner correction tracking

Reviewed head: 834ed10c69042c68bc63560d10ba5fa97643c779. C2 outcomes accepted at reviewed scope, subject to conservative deleted-file ownership and caller enumeration reuse. C1/C2 performance and validation evidence retained. Earlier claims that Callers was indexed were inaccurate: source review confirms per-target traversal remained. Owner accepted the bounded analytical trade-offs in C3; no historical solution reconstruction required.

| ID | Parent obligations | Required correction | Status / evidence |
|---|---|---|---|
| C3-01 | AC-06, AC-05 | Reuse existing lazy caller index and verify distinct evidence | done: `Callers` uses `Build(context, "callers", ...)`; one lazy enumeration, KeyOf identity, same anchors. Tests: `CallersAreEnumeratedOnceAndEachIntermediaryGetsOnlyItsOwnCompilerResolvedCallers` (asserts one enumeration, per-target caller symbol/path/project), `DirectOnlyRuleNeverInitializesTheCallerIndex`. Corrects the inaccurate C1-04 callers claim (clarification in milestone C3 completion). |
| C3-02 | AC-03, AC-05, DOC-01 | Decline ambiguous deleted-file ownership, disclose and test | done: `RuleContext.OwningProject(path, unattributed)` returns the single plausible directory owner or null with a deterministic note (path, plausible project identities); both deleted-file consumers honor null. Tests in `LocalityTests.Ownership.cs`: same-directory projects (deleted implementation and deleted test), nested ancestor/descendant plus unique positive, outside-every-project. HYGIENE spec, agent help, dormant reference and CLI help updated. |

**C3 validation.** LocalityTests 45/45 during development; scoped Autoformat on 6 changed C# files (3 wrapped); final Unit 72/72 (Core 65, CLI 7); whitespace and README checks passed. Interop (C2 7/7) and Gate (C1 1/1) reused: no scanner entry, acquisition or MSBuild boundary changed. AgentTrace session report inspected (hook-observed commands only; file edits through editing tools are not attributed). Details: milestone C3 completion note.

## Final acceptance

Planner reviewed implementation `f2a3f5341ff78829e023c3bbaec6f5cd92ec567d`, PR #81, and accepted all AC-01 through AC-06, DOC-01 and final C3 obligations at the agreed scope. C3 regression source confirms caller enumeration reuse and no speculative ownership for both deleted-file consumers. Reported Unit 72/72, reused Interop 7/7 and Gate 1/1, README and whitespace evidence accepted; no independent Windows execution. C3 analytical limitations expressly accepted. Planner reconciled contradictory earlier operative HYGIENE.md statements and milestone status; historical implementation evidence above preserved. Owner authorized merge. No publication, deployment or reactivation.
