# Milestone — Razor formatting foundation (planning draft)

**ID:** M0044-razor-formatting-foundation
**State:** DRAFT — planning only, not authorized for implementation
**Baseline:** main `fcfc19d2a9184be40cea68289e3a7f1bbadc53ba` (M0042 and M0045 merged); Guide 1.2.0, base + cli-tool.
**Coordination:** M0043 / PR #72 is independently planning environment-independent setup and native trace attribution. Do not change its scope or assume it is merged.

## Planning question

What is the first coherent Razor Autoformat capability following M0042? Establish the parser/source-boundary approach, concrete opinionated layout policy, integration with the shared coordinator, and executable verification design. Owner decision (2026-12-07): component extraction is excluded from M0044. Layout and source-boundary infrastructure are the foundation; the remaining layout portfolio, parser, selection and verification details are still open. The mandatory long-term component separation direction is not an implemented capability. A future Autoorganizer before Autoformat is a prospective home for structural transformations, not an accepted executable design or part of this milestone.

Start with AGENTS.md, the pinned guide's planning entrypoint, project authority, and [multi-language research](../research/MULTI-LANGUAGE-AUTOFORMAT.md). Review actual source and representative fixtures. Research is planning knowledge, not execution authority.

No ready contract, ledger or implementation prompt exists yet. Complete the guide's planning and readiness review before marking ready; do not implement from this draft.

## Research handoff (2026-12-07)

The linked multi-language research has been reconciled with merged M0040/M0042 and the owner discussions. Read its accepted direction, preliminary Razor rule portfolio, historical source investigations and new current-state/open-question sections in full. Read the updated workbench/product-direction notes for context. Start the new planning conversation with a recap of settled versus open decisions, then discuss the material choices with the owner. Review the actual current coordinator and Razor/parser candidates rather than reconstructing the previous C# engine. Keep this milestone draft until the guide's executor-oriented design and verification readiness assessment succeeds; no ready acceptance obligations seeded prematurely.

## M0045 investigation accepted (2026-12-07)

Read [M0045 findings](../research/M0045-razor-parser-feasibility.md) and retained probe. The owner accepted and closed M0045 (PR #74). Parser feasibility is established on the tested SDK; dependency isolation, compact projection and installed-SDK resolution are proposed production direction, pending detailed planning. No further parser feasibility milestone is needed. Render-visible whitespace direction has been settled below; specify concrete structural layout rules, SDK resolution and selection/integration before readiness. No extraction. No implementation authorized.

## Owner decision: structural whitespace (2026-12-07)

Variant B accepted: normalize ordinary markup structural whitespace even if inter-element whitespace changes rendering; preserve mixed text content, whitespace-sensitive elements and explicit preserve-whitespace regions. This is a bounded permitted consequence, not blanket permission for semantic changes. The concrete protection boundaries and edit eligibility, layout portfolio, parser architecture, integration and validation remain in planning. No implementation authorized.

## Owner decision: embedded C# layout only (2026-12-07)

Apply layout only to safely isolated embedded C# regions with Roslyn where appropriate. Do not apply C# modernization or token-changing canonicalization to Razor snippets; preserve unsupported or ambiguous fragments. Existing standalone C# policy is unchanged. Fragment handling and validation require concrete design before readiness. No extraction, target-project acquisition for snippet modernization, or implementation authorization.

## Owner decision: SDK selection and recovery (2026-12-07)

Use the SDK selected by the consumer repository's dotnet CLI context (same root as current C# SDK processes), with no separate Razor pin or project loading for discovery. Favor simple discovery or caching, with one rediscovery on failure and explicit failure thereafter. Planner proposes lazy invocation-local cache, no persistent settings or host paths, and resolving/validating adapter compatibility during preflight before any source writes; use a fresh candidate after failure. The detailed SDK resolver and parser lifecycle are still to be specified. No implementation authorized.

## Owner agreement: coordinator integration (2026-12-07)

C# → Razor → Biome, shared existing lifecycle and identical Razor layout in format/normalize. Lazy invocation-local SDK discovery/host, one rediscovery on failure, before source mutation; no persistent settings initially. No new orchestration layer. Preserve existing standalone C#/Biome and Hygiene C#-only contracts. Exact selection/adoption, source eligibility, shared byte guard design and validation remain to be specified. No implementation authorized.

## Owner decision: malformed Razor source (2026-12-07)

Skip malformed Razor files unchanged with explicit file-specific notices; continue processing other eligible sources. Do not repair syntax or retry SDK discovery for input errors. Absence of parser diagnostics alone does not establish structural validity. Parser incompatibility or internal formatter failure is not malformed source. Selection/adoption details and exact eligibility/protection/reporting contracts remain to be finalized; no implementation authorized.

## Owner direction: whitespace-preservation policy violation (2026-12-07)

Treat disabled Blazor whitespace optimization as a policy violation, not just discouragement. Proposed enforcement: a valid @preservewhitespace true in selected Razor or applicable ancestor imports produces a file-specific blocking error during preflight, with no mutation or automatic removal. Default and explicit false allowed. Planner proposes rejecting true regardless of a local false override; no global unrelated-file audit. Supersedes prior proposal for a preserve-whitespace formatting mode, not the protection of literal/mixed text or raw/whitespace-sensitive markup. Concrete scope and error contract still to be finalized; no implementation authorized.
