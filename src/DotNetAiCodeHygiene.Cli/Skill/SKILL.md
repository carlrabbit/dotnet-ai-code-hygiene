---
name: dotnet-hygiene
description: Use the transitional dotnet hygiene command for .NET repository review work. Use for its read-only semantic checks, its rules and explanations, reviewing selected work items and the explicit baseline and audit steps. The bare command runs a lifecycle that can change source, so follow its approval boundaries.
---

# dotnet hygiene

**Dormant tool.** M0049 excludes Hygiene from default builds, validation, distribution and local deployment. Do not use this skill for ordinary milestones; the command examples apply only to explicitly authorized future Hygiene development with a separately built CLI.

`dotnet hygiene` (tool package `DotNetAiCodeHygiene.Tool`) is the transitional Hygiene host. It keeps deterministic findings, selected semantic-review work and the bootstrap, baseline and gate lifecycle for a Git repository. It delegates mechanical formatting to `dotnet autoformat`, which is a separate tool with its own policy. Hygiene's semantic review is judgment work that you perform on the selected items. The tool itself makes no model or provider calls.

Use `dotnet hygiene --build-info` to diagnose the executing workbench build. There is no active default Hygiene installation in M0049. For setup or explicitly authorized workbench development, see [Workbench operating instructions](https://github.com/carlrabbit/dotnet-ai-code-hygiene#local-workbench-setup).

Run it from inside the target Git repository. Use the `check` subcommands for read-only inspection, and use the bare command only when the user asked for the Hygiene lifecycle.

## The bare command changes source

`dotnet hygiene` with no arguments starts the autonomous lifecycle. On first use it installs the Hygiene analysis profile, applies Autoformat normalization to eligible projects and writes a baseline report under `.hygiene/reports/`. That report needs external approval. After an approved baseline exists, a run formats and normalizes source, selects a gate and prints selected semantic work.

- Start it only when the user asked for the lifecycle and the worktree is clean with an identifiable Git `HEAD`.
- Inspect the baseline report and the source diff before anyone approves it.
- Only an authorized human approver may accept a baseline. `dotnet hygiene baseline accept --approver <identity> --report-sha256 <sha256>` records that person's assertion, so do not run it for them or treat a profile marker as approval.
- Failures leave partial edits in place. The tool does not roll back, commit, reset or clean, so recover explicitly.

## Read-only checks

- `dotnet hygiene check [paths...] --output json` reports findings and selected review work. Its selectors are mutually exclusive: explicit paths, `--changed`, `--base <ref>` and `--review-all`.
- `--base <ref>` compares against a trusted Git ref. The tool does not fetch or invent a remote, so supply the ref yourself when the gate context is ambiguous.
- `--review-all` requests a bounded full-repository review and is not an exhaustive audit.
- `dotnet hygiene rules`, `dotnet hygiene explain <finding>`, and `dotnet hygiene ignores` describe rules, findings and recorded ignores.
- `dotnet hygiene help --agent` prints the stable workflow guidance for this tool.

## Review work

A selected batch lists rule-specific questions. Answer each one independently, because satisfying one rule does not satisfy another.

- `dotnet hygiene review expand <batch-handle>` shows one bounded page of the batch.
- `dotnet hygiene review accept <batch-handle> <item-id>...`, or `--all` for the whole current sample, records acceptance. Accept only an item whose questions you inspected and answered positively.
- Leave negative or uncertain items unaccepted. Create a durable request for the designated reviewer with `dotnet hygiene review handoff <batch-handle> --output json`. Handed-off items stay outstanding until a decision returns.
- Rerun `dotnet hygiene` or `check` after source changes. A complete status means the selected obligations were processed. It does not certify the whole repository as defect-free.
- `dotnet hygiene ignore <finding> --reason <text>` persists a reviewed exception. Ask the user before recording one.

## Manual formatting

`dotnet hygiene format [paths...]` and `dotnet hygiene normalize [paths...]` are manual mutators that delegate to Autoformat. They need a clean worktree and index with a valid `HEAD`, and they reject the formatter `--check` and `--changed` options. Use them only when the user asked for formatting.

## Audits and exit codes

`dotnet hygiene --yolo-all` is a separate exhaustive read-only audit. The first call asks whether the user explicitly tasked you. Pass `--attest-explicit-task` only if they did, and `--deny-explicit-task` if they did not. Then continue with `dotnet hygiene audit next`, `audit record` and `audit finish`, recording only judgments you actually made.

To measure a command that supports it, pass `--metrics <new-file>` with a path outside the repository and the working directory. It writes one JSON execution record and a compact stderr summary; stdout and the exit code are unchanged.

Exit code 0 means the command ran; check its reported status. Exit code 2 means an invalid invocation. Exit code 3 means an authorization or unusable state or safety prerequisite was not met. Exit code 4 means a required dependency is missing. Exit code 5 means an audit report is incomplete.
