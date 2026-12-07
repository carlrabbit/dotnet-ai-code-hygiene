# Milestone — Razor formatting foundation (planning draft)

**ID:** M0044-razor-formatting-foundation
**State:** DRAFT — planning only, not authorized for implementation
**Baseline:** main `461331de45b454dff2c0fd33fdd6ccb7234fd045` (M0042 merged); Guide 1.2.0, base + cli-tool.
**Coordination:** M0043 / PR #72 is independently planning environment-independent setup and native trace attribution. Do not change its scope or assume it is merged.

## Planning question

What is the first coherent Razor Autoformat capability following M0042? Establish the parser/source-boundary approach, concrete opinionated layout policy, integration with the shared coordinator, and executable verification design. Owner decision (2026-12-07): component extraction is excluded from M0044. Layout and source-boundary infrastructure are the foundation; the remaining layout portfolio, parser, selection and verification details are still open. The mandatory long-term component separation direction is not an implemented capability. A future Autoorganizer before Autoformat is a prospective home for structural transformations, not an accepted executable design or part of this milestone.

Start with AGENTS.md, the pinned guide's planning entrypoint, project authority, and [multi-language research](../research/MULTI-LANGUAGE-AUTOFORMAT.md). Review actual source and representative fixtures. Research is planning knowledge, not execution authority.

No ready contract, ledger or implementation prompt exists yet. Complete the guide's planning and readiness review before marking ready; do not implement from this draft.

## Research handoff (2026-12-07)

The linked multi-language research has been reconciled with merged M0040/M0042 and the owner discussions. Read its accepted direction, preliminary Razor rule portfolio, historical source investigations and new current-state/open-question sections in full. Read the updated workbench/product-direction notes for context. Start the new planning conversation with a recap of settled versus open decisions, then discuss the material choices with the owner. Review the actual current coordinator and Razor/parser candidates rather than reconstructing the previous C# engine. Keep this milestone draft until the guide's executor-oriented design and verification readiness assessment succeeds; no ready acceptance obligations seeded prematurely.
