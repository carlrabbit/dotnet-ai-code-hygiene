# M0052 C3 — Caller-index reuse and conservative deleted-file ownership

**State:** ready — final focused correction, 2026-12-10.

**Reviewed implementation:** 834ed10c69042c68bc63560d10ba5fa97643c779, PR #81.

**Authority:** [M0052](M0052-hygiene-scanner-redesign.md), [C1](M0052-hygiene-scanner-redesign-C1.md), [C2](M0052-hygiene-scanner-redesign-C2.md), and this correction. The owner accepted the bounded analytical limitations below, subject to conservative deleted-file ownership, on 2026-12-10.

## Implementation responsibility

You remain the detached implementer, responsible for completing the milestone on the existing PR. Preserve accepted behavior and evidence. This correction is deliberately narrow; follow the existing architecture, adapt technical details where justified, and report actual blockers. No live planner session required.

## Accepted foundation and limitations

C2's read-only full/exact-commit differential scanner, retained rule portfolio, corrected locality/identity, occurrence matching, consolidated Git acquisition, in-memory tests and invocation-local relationship architecture are accepted at reviewed scope. C2 reported Unit 66/66, Interop 7/7, reused C1 Gate 1/1, README and whitespace passed. C1 performance evidence stands; do not repeat it.

The following are accepted product trade-offs, not temporary concessions based on development maturity:

- Do not reconstruct a historical solution or infer historical caller relationships for a deleted provider with no reliably resolvable current symbol. Disclose the affected scope/rule rather than invent a relationship.
- Old source may be rebound transiently against the current compilation. Disclose material unavailable or ambiguous binding.
- Deleted-test attribution is limited to direct compiler-resolved source references of recognized tests.
- Directory-based deleted-file project ownership is a heuristic, not authoritative historical membership. It is acceptable only when a plausible owner can be selected without ambiguity; otherwise decline attribution and disclose the ambiguity.

No generalized historical reconstruction, transitive rechecks, new rule families, persistent cache/index, new Git subprocesses, or broad architecture/test redesign.

## C3-01 — Reuse caller relationship enumeration (AC-06)

Source finding: ReviewRelationshipFacts.cs lines 262–305 at reviewed head: Callers() still enumerates every project's compilation and invocation nodes per target. The C1 statement that callers were indexed was incorrect; existing tests only establish enumeration reuse for implementations, consumers and test references.

Replace this traversal with the existing lazy Build(context, family, visit) mechanism, using family "callers", preserving current project-qualified KeyOf(context, symbol), original-definition normalization, resolved call predicate, owner selection, evidence relation and deduplication. No new cache abstraction. Suggested adaptation:

    internal static ReviewAnchor[] Callers(RuleContext context, IMethodSymbol target) =>
        Build(context, "callers", (_, tree, model, add) =>
        {
            foreach (InvocationExpressionSyntax invocation in tree.GetRoot()
                         .DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol called)
                    continue;
                // Reuse existing owner/owner-symbol resolution and Anchor construction.
                // add(called, anchor);
            }
        }).Get(target).ToArray();

This is an illustrative partial seed, not a compiled implementation. Preserve existing source/project identity isolation and correct caller evidence; the index must remain lazy and invocation-local. A direct-only rule that does not request callers must not initialize it. The existing enumeration observation counter is sufficient; do not introduce telemetry infrastructure.

Focused regression using existing Scenario/LocalityTests: multiple distinct intermediary/contract targets with distinct compiler-resolved callers (include a ProjectReference if convenient) request caller evidence within a single scan; assert exactly one "callers" enumeration and that each target has only its actual caller anchors. Assert source/project/symbol identity, not merely counts. Preserve same-assembly-name isolation already covered by C2.

## C3-02 — Disclose ambiguous deleted-file ownership (AC-03, DOC-01)

Source finding: RuleContext.OwningProject() at reviewed head sorts directory-containing projects by path length and takes FirstOrDefault. Two projects in the same directory are silently resolved by enumeration order. The selected project's semantic context can therefore manufacture a plausible but false relationship.

Retain the directory heuristic with conservative ambiguity handling. No historical project evaluation or new project discovery mechanism. Inspect all loaded candidate projects whose directories contain the deleted path, using existing path semantics. At minimum, equal nearest directory candidates must not be resolved arbitrarily. Where nested/ancestor projects also plausibly own the path (and existing facts cannot rule them out), disclose ambiguity and decline attribution rather than treating proximity as proof. Do not equate project reference with source ownership. If existing reliable facts unambiguously disambiguate, use them; no speculative source membership inference. No containing project means unknown owner. A unique plausible directory candidate may be used as an inferred owner, not a claim of verified historical membership. Keep generated/excluded files outside source scope. Do not introduce fallback to any project with a matching symbol.

Recommended small implementation: materialize plausible directory candidates once per requested path, return the unique eligible candidate or null with a deterministic explanatory note containing the deleted relative path and plausible project identities when ambiguous. Reuse existing RuleContext.AddNote and OwningProject consumers; avoid contradictory "outside every loaded project" messages for an ambiguous path. Existing AbstractionNecessityReview.DeletedRelations and TestChangeContractCoverageReview.AddProductionContractsOfDeletedTests must both honor unknown/ambiguous ownership, with no attributed candidate from a guessed project. A note is a limitation of attribution, not proof of no relationship; retain existing output completeness semantics for supported scan scope. Document the heuristic and ambiguity behavior in operative Hygiene spec/agent guidance as necessary.

Focused regressions, existing in-memory fixtures:
- Two projects in the same directory with distinct semantic contexts, deleted source containing an implementation of a surviving abstraction; no guessed candidate, deterministic note identifies path and both plausible project identities.
- Deleted recognized test with plausible ambiguous project ownership must not create guessed production-contract evidence. Reuse fixture or parameterize where simple.
- Nested directory case with multiple plausible owners: decline unless reliable existing facts establish unique ownership. A single plausible project retains existing positive deleted-implementation/deleted-test cases; no containing project is disclosed accurately.

No extra Git/SDK fixture needed for this pure project-selection behavior. Use real project identities and independently expected notes/subjects.

## Completion, validation and operations

Preserve C1/C2 historical measurements and test outcomes. Correct inaccurate caller-enumeration claims by adding an explicit C3 completion clarification rather than rewriting the historical evidence. Update existing ledger rows and directly affected documentation; no broad sync. Run focused Core locality tests during development, one final Unit category run after scoped Autoformat on changed C# (clean committed checkpoint and inspect diff), and whitespace check. README check if affected. Reuse C2 Interop and C1 Gate evidence if no external boundary or scanner entry/CLI changes; explain this decision. If implementation actually changes such a boundary, run the affected existing selection. No performance rerun, Stress, aggregate, package, release or deployment. Record actual commands and outcomes.

Use existing hook-first AgentTrace recording; do not manually start/stop or duplicate events. Inspect session report if available; disclose any attribution gap. No host configuration changes. Commit/push to PR #81; do not merge. No reactivation of dormant Hygiene.

Only C3-01 and C3-02 remain outstanding, with associated focused tests and documentation reconciliation. Report genuine defects affecting the agreed contract rather than expanding into speculative improvements.
