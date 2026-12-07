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
