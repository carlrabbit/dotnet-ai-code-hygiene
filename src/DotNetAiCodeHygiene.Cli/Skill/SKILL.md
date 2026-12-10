---
name: dotnet-hygiene
description: Use the dormant dotnet hygiene command for a read-only check of .NET source. It reports deterministic findings and review candidates for a full scan or for the net change since an exact commit. It never edits, formats or stores anything.
---

# dotnet hygiene

**Dormant tool.** M0049 excludes Hygiene from default builds, validation, distribution and local deployment. Do not use this skill for ordinary milestones; the command examples apply only to explicitly authorized Hygiene development with a separately built CLI. M0052 redesigned the scanner but did not reactivate it.

`dotnet hygiene` (tool package `DotNetAiCodeHygiene.Tool`) is a read-only checker. It analyzes eligible C# source of the SDK projects in a Git repository and reports **findings** (deterministic rule violations to fix) and **review candidates** (questions you judge from the cited evidence; not verdicts). It does not format or normalize (that is `dotnet autoformat`), keeps no baseline, profile, acceptance or other state, and makes no model or provider calls. Use `dotnet hygiene --build-info` to diagnose the executing build.

## Commands

- `dotnet hygiene check [--base <commit>] [--rule <id> ...] [--output json|text]`
- `dotnet hygiene rules [--output json|text]` lists the 20 retained rules and whether the configuration enables each.
- `dotnet hygiene help --agent` prints the stable workflow guidance.

Run it from inside the target Git repository. Options and rule selection are validated before any Git or project work.

## Scopes

- A bare `check` is a **full scan** of all eligible source. No diff is acquired.
- `check --base <commit>` is a **differential scan**. It compares the exact resolved local commit with the working tree, including staged, unstaged and untracked eligible files. There is no merge-base, no network and no fallback to a full scan: an invalid ref is an error. Choose the base commit yourself (for example the PR base).
- A clean delta returns nothing. A rename is reported as a deleted path plus an added file, so the new path counts as added.
- A differential scan reports a subject only when its own rule-relevant syntax is new or changed relative to the old commit , or when a relationship its rule establishes was affected (an unchanged forwarder whose callee's contract changed; an abstraction gaining or losing an implementation entry, including through a deleted file), not every subject in a touched file. The primary anchor is the actual change; the affected subject is separate evidence. A deleted C# file is never itself a finding; relationships that no rule can attribute are disclosed in the result notes. Where the old text cannot be reconciled with the diff, the result is marked incomplete and falls back to line overlap.

## Reading a result

- Every candidate carries its fixed question, the observed signal, the legitimate-case boundary, why it is in scope, anchors, and bounded evidence (at most eight excerpts and 24,000 UTF-8 bytes). Missing or truncated context is stated explicitly.
- Nothing is sampled and no candidate count is capped. A long list reflects a broad change.
- Findings and candidates do not change the exit code. `complete: false` with `incompleteReasons` means the analysis could not cover its scope and must not be read as clean.
- Judge each candidate on its own evidence; satisfying one rule does not satisfy another. Do not "accept" or ignore candidates in the tool: there is nothing to record.

## Configuration and rules

`.hygiene/config.json` is optional and read-only: `{"schemaVersion":1,"disabledRules":[],"enabledRules":[]}`. The optional German summary rule is off by default; enable it with `enabledRules` or by selecting it with `--rule`. `--rule` on a rule that the configuration disables is an error, and an unknown ID is an invalid invocation. The old profile, baseline, review state and audit files under `.hygiene` are ignored and never migrated or deleted.

## Measuring and exit codes

To measure a command, pass `--metrics <new-file>` with a path outside the repository and the working directory. It writes one JSON execution record and a compact stderr summary; stdout and the exit code are unchanged.

Exit code 0: the analysis completed. 2: invalid invocation. 3: unusable product input, configuration or ref. 4: Git or a required dependency is missing. 5: the analysis was incomplete.
