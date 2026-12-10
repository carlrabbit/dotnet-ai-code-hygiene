# Hygiene Behavior

Dormant since M0049; redesigned by M0052 as a read-only scanner. Hygiene is not an active Workbench tool, is not in the root solution, release registry or deployment, and is validated only through `eng/hygiene/validate.ps1` on explicit development assignment.

## Product

`dotnet hygiene` reports source-backed findings and review candidates for C# in one Git repository. It never mutates the repository, never formats, never keeps persisted review/baseline/profile state, and never calls an AI provider. Formatting and canonicalization belong to `dotnet autoformat`.

```text
dotnet hygiene check [--base <commit>] [--rule <id> ...] [--output json|text]
dotnet hygiene rules [--output json|text]
dotnet hygiene help --agent
dotnet hygiene skill show | skill sync --target <skills-root> [--force]
dotnet hygiene --version | --build-info | --metrics <path>
```

- **Bare `check`** is a full scan of every eligible C# document in every project of the repository; no diff is acquired.
- **`check --base <commit>`** compares the exact resolved commit with the working tree (staged, unstaged and untracked eligible files). There is no merge-base, no network and no fallback to a full scan for an invalid ref. A delta with no added or modified `.cs` file loads no project and reports nothing.
- Options and rule selection are validated before any Git or project work.
- Removed: `bootstrap`, `update`, `baseline`, `format`, `normalize`, `review`, `explain`, `ignore`, audit commands, `--changed`, `--review-all`, `--yolo-all`, source targets, profile gating, tickets, acceptance and sampling.

## Rules and configuration

Twenty rules are retained (three documentation rules, `docs.summary.quality.review`, `docs.summary.language.german.review`, seven architecture, four behavior, three test, and `comments.intent.review` review rules); see [RULE-CAPABILITIES](RULE-CAPABILITIES.md), [DOCUMENTATION](DOCUMENTATION.md), [READABILITY](READABILITY.md) and [SEMANTIC-REVIEWS](SEMANTIC-REVIEWS.md) for rule semantics. A rule ID has one fixed contract; configuration is whole-rule enable/disable only.

Optional read-only `.hygiene/config.json`: `{ "schemaVersion": 1, "disabledRules": [], "enabledRules": [] }`. Unknown properties are ignored; unknown rule IDs produce a result note; malformed JSON or a wrong schema is a product error (exit 3). The German rule is off by default and is enabled by `enabledRules` or by explicit `--rule` selection. `--rule` naming a rule disabled in config is a product error; an unknown ID is an invalid invocation. Old `.hygiene/profile.json`, `profile/`, `decisions.json` and `.state/` are neither read nor modified.

## Differential locality

A hunk overlap is only a coarse filter. Each rule decides admission by comparing syntax projections of a current subject with its old counterpart (the old text is reconstructed from the current text plus the exact-commit hunks; a mismatch marks the result incomplete and falls back to overlap). Documentation and comment edits, whitespace edits and unrelated same-file subjects do not admit candidates; a changed body is distinguished from a changed declaration/contract, and a changed relationship from an unrelated one. Every admitted candidate carries a `localityReason`. Full scans admit every eligible subject with reason `full scan: every eligible subject`.

Known limitations: renames are delete plus add; project-file or config-only changes do not select C#; deletion effects on other files are not attributed; only changed documents are scanned, so a forwarder in an unchanged file whose callee in another changed file changed is not reached; removed base names are not resolved; old-side signals are syntactic approximations; project loading is all-or-nothing.

## Rule-owned scope, cross-file relationships and deletions (M0052 C1)

A differential scan seeds on the changed current documents, but each relationship-aware rule chooses its own candidate source rather than a file-only filter; all eligible documents are available to it.

- **Indirection:** an unchanged forwarder is admitted when the compiler-resolved callee's contract (header) changed, wherever the forwarder lives; a callee body edit alone is not a changed forwarding contract. The item stays at the forwarder, while the primary anchor is the changed callee declaration and the forwarder is listed as the subject anchor.
- **Abstraction:** individual base-list entries are compared with the old counterpart. An added or removed entry admits only the abstraction that entry names, anchored at the changed implementation with the abstraction declaration as evidence. A deleted implementing file admits the surviving abstractions it listed (resolved by name in the inferred owning project, then its project references; unowned, ambiguous or external names are disclosed in the notes) anchored at the surviving abstraction with the deleted file in the reason, unless a same-named type still implements it. Implementation body edits alone admit nothing.
- **Direct rules** (documentation, cohesion, authority, lifecycle, validation, state, resource, mechanism, test assertion/isolation, comments, boundary) enumerate changed documents; their relationship evidence (callers, implementations, consumers, tests) is evidence, not an independent obligation. Boundary reports the changed side as the subject.
- **Signals** (failure paths, resource lifecycle, mechanisms) are matched by occurrence within the old and current owner: untouched occurrences pair by mapped position, edited-but-equal and moved occurrences pair by content, and an unpaired current occurrence is new. A removed old occurrence admits a surviving one only when the rule establishes the relationship (a removed narrower catch ahead of a surviving broader handler; a removed release of the same resource).
- **Deletions:** a deleted C# file is not skipped. It loads projects so rules can attribute its effects; a deleted subject is never itself a finding. Effects no rule attributes (for example a deleted test file's effect on production coverage) are not claimed. A delta with no added, modified or deleted C# file loads no project.

### Relationship identity and residual attribution (M0052 C2)

- **Boundary:** an unchanged consumer in another project is admitted when the compiler resolves its call to a provider method whose contract (header) changed; only calls named like a changed contract are resolved, and the provider's project comes from its declaring syntax (a project reference leads to the originating project, never an assembly-name lookup). The primary anchor is the changed provider declaration (`changed-provider-contract`) and the consumer is the `unchanged-consumer-subject`; a provider body-only change or an unrelated call admits nothing.
- **Abstraction identity:** a removed base-list entry (modified file) or deleted type is bound by binding its old syntax transiently in the owning project's current compilation, so qualification, usings, aliases, namespaces and nesting apply; ambiguous or unbound names are disclosed in the notes and no relationship is invented. A move is recognized only when project, declaration identity (namespace, containing types, name, arity) and the resolved abstraction are all the same; a same-named type elsewhere neither hides a removal nor an addition. No historical solution or per-file Git invocation is used.
- **Shared relationship identity:** the shared indexes key a symbol by its owning source project (resolved from its declaring syntax) plus its documentation-comment ID, or by full assembly identity for metadata, so independent projects with the same assembly name and symbol never merge evidence.
- **Deleted-file ownership:** a deleted file belongs to no loaded project, so its project is inferred from directories, not from historical membership. Every loaded project whose directory contains the deleted path is plausible. Exactly one plausible project is used as an inferred owner; none (outside every loaded project) or several (the same directory, or nested/ancestor directories) decline attribution, and the notes state the deleted path and, when ambiguous, the plausible project identities. Proximity is not proof and a project reference is not source ownership; no project is chosen because it has a matching symbol. A note limits attribution; it is not proof that no relationship exists.
- **Deleted tests and providers:** a deleted test file is bound transiently in its project; each surviving source production contract its tests referenced is admitted by the test-coverage rule at its current declaration (`surviving-production-contract-of-deleted-test`). Surviving callers of a deleted provider or callee are not attributed (no current symbol to resolve; a name match alone is not a relationship); the boundary and indirection rules say so in the result notes when a deleted file declared methods.

## Results and exits

Findings are deterministic. Review candidates are mechanical signals with the rule's question and legitimate-case boundary; a candidate is not a defect verdict. There is no candidate cap and no sampling. Evidence is bounded per candidate at eight excerpts and 24,000 UTF-8 bytes, with missing or truncated context disclosed. Relationship evidence is gathered lazily and shared: each family (implementations, consumers, callers, test references) is enumerated at most once per command, on first request only, and indexed by owning source project and symbol identity (metadata symbols by assembly identity), so the work does not multiply by candidate count. Ordering is rule order, path ordinal, span start. JSON carries `mode`, `baseCommit`, `complete`, `incompleteReasons`, `notes`, `executedRules`, `findings` and `candidates`.

| Exit | Meaning |
|---|---|
| 0 | analysis complete (findings and candidates do not change it) |
| 1 | unexpected failure |
| 2 | invalid invocation |
| 3 | product error (bad ref, malformed config, rule disabled in config) |
| 4 | environment error (Git or a dependency missing) |
| 5 | analysis incomplete; never to be read as clean |

## Git acquisition

A differential check launches exactly four Git processes regardless of changed-file count (ref resolution, raw name-status, zero-context unified patch, untracked listing); rename detection is off. A full scan launches none.
