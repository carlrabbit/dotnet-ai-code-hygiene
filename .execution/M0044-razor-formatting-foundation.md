# Execution Obligation Ledger — M0044-razor-formatting-foundation

**Milestone:** docs/milestones/M0044-razor-formatting-foundation.md
**Updated:** 2026-12-07 (planner seed)

| ID | Material outcome | Status | Brief result / blocker |
|---|---|---|---|
| AC-01 | Implement built-in tracked .razor selection (including _Imports.razor), explicit/folder/implicit routing, pruning, notices and project-free Razor-only execution; keep C#/Biome/Hygiene behavior. | pending | — |
| AC-02 | Resolve the consumer-selected installed SDK lazily, initialize a reusable isolated compiler adapter with cached accessors and a compact full-fidelity projection, and implement one bounded rediscovery with fail-closed preflight. | pending | — |
| AC-03 | Enforce the whitespace-optimization policy on selected files and applicable imports before any source mutation; report offending directive locations, skip malformed sources unchanged, preserve unsupported regions safely. | pending | — |
| AC-04 | Implement canonical Razor markup/directive/control-flow layout with the specified source-span edit/protection rules and exact expected formatting, including variant B structural whitespace. | pending | — |
| AC-05 | Implement layout-only formatting of eligible embedded C# regions with Roslyn, preserving tokens, literals/comments and unsupported fragments; verify proposed edits before publication. | pending | — |
| AC-06 | Integrate Razor into the single C# → Razor → Biome coordinator lifecycle with common snapshot/restore and pending/completed/context byte guards, single result and truthful phase/workload/metrics reporting. | pending | — |
| DOC-01 | Update directly affected product authority, CLI help, embedded skill and README/engineering guidance for the new capability, limits, diagnostic and unchanged modes; reconcile milestone/index/ledger and completion evidence. | pending | — |

## Executor checkpoint and blocker report

**Milestone status: BLOCKED (incomplete checkpoint at 7d810e1).** Pushed to planning/M0044-razor-formatting-foundation (PR #73); not merged.

**What the checkpoint contains:** SDK discovery and isolated compiler host (AC-02 core, not yet wired to a lazy per-invocation provider with bounded rediscovery); source eligibility, C# fragment layout, layout planner with positioned notices, and post-edit verifier (AC-04/AC-05 core). Oracles A–D match exactly through the real SDK parser; E2 keeps its multi-line member block unchanged with a notice; E3 skips as malformed.

**Why the milestone cannot be declared complete in this executor pass:**
- AC-01, AC-03 and AC-06 are not implemented: tracked `.razor` inventory and routing, encoding/newline/whitespace policy, and the coordinator snapshot-ledger refactor with the Razor phase. These are the largest remaining pieces and touch the shared coordinator that the existing C#/Biome/Hygiene tests depend on.
- No tests for the Razor work exist yet, and the authoritative validation scripts (`eng/autoformat/validate.ps1`, `eng/hygiene/validate.ps1 -Category Unit`) have not been run against the new code.
- DOC-01 is not started.

**Known pre-existing failure to carry forward:** `CorrectionContractTests.DeleteTree` fails with an IOException (file lock) on the unmodified baseline; not caused by this work.

**Limitation found:** raw string literals (`"""`) are reported as unterminated by the SDK parser with `UseRoslynTokenizer=false`, so files containing them are skipped as malformed. Must be documented under DOC-01.

**Decision requested from planner:** confirm whether the remaining AC-01/AC-03/AC-06 scope should continue in this milestone or be split into a follow-up executor pass.
