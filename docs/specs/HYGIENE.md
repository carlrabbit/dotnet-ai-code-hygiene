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

## Results and exits

Findings are deterministic. Review candidates are mechanical signals with the rule's question and legitimate-case boundary; a candidate is not a defect verdict. There is no candidate cap and no sampling. Evidence is bounded per candidate at eight excerpts and 24,000 UTF-8 bytes, with missing or truncated context disclosed. Ordering is rule order, path ordinal, span start. JSON carries `mode`, `baseCommit`, `complete`, `incompleteReasons`, `notes`, `executedRules`, `findings` and `candidates`.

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
