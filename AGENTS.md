# Agent Instructions

## Task routing

- Planning, research curation, guide maintenance or migration, release preparation, and documentation synchronization start at `.guide/system/README.md` and load only the applicable prompt and guidance.
- Ordinary implementation, resumed implementation and corrections first read [`docs/agentic/IMPLEMENTER.md`](docs/agentic/IMPLEMENTER.md) for role and collaboration context, then the ready milestone or task, ledger when present, referenced project authority and relevant source/tests. Do not require implementers to load the guide snapshot or planning-only metadata.

## Default implementation path

For implementation work, read in this order:

1. [`docs/agentic/IMPLEMENTER.md`](docs/agentic/IMPLEMENTER.md), including on resumed and correction sessions.
2. The ready milestone or task that governs the work, including any accepted amendments.
3. Its planning-seeded `.execution/<milestone-id>.md` ledger for operational progress and evidence.
4. The operative authority documents referenced by that milestone.
5. Relevant source and test files.

The milestone defines scope and acceptance; the ledger records execution and evidence. Repository-local authority is sufficient. Do not require an external guide repository or planning conversation to reconstruct the project contract.

The repository is a workbench monorepo with independent `dotnet autoformat` and transitional `dotnet hygiene` executables. Use `DotNetAiWorkbench.slnx` as the root solution. Choose focused checks for development feedback when appropriate. Do not invent commands, claim aggregate success from partial logs, or treat investigative runs as acceptance evidence unless the milestone says they are a gate.

## Coordination metadata

During ordinary implementation, ignore unless explicitly in scope:

- `.guide-profile.json`;
- `.guide-sync/`;
- `.review/`.

Read `.review/` when the active milestone requires human-review evidence or review validation.

## Repository-local authority

Treat `docs/research/` as non-authoritative planning knowledge unless the active milestone explicitly references it as evidence or investigation input.

Treat `.execution/<milestone-id>.md` as operational progress/evidence state, never as authority over the milestone.

## Test execution

Run repository tests through the authoritative scripts: `eng/validate.ps1` for the complete development aggregate, and `eng/<tool>/validate.ps1` with `-Project`, `-Class` and `-Method` for focused runs (`-Help` lists the options). Do not construct raw `dotnet test` commands. A focused run is evidence only for the tests it executed; do not claim aggregate success from partial logs. Hygiene tests also carry native `Unit`, `Interop`, `Gate` and explicit `Stress` categories; select them with `eng/hygiene/validate.ps1 -Category Unit|Interop|Gate` (optionally with `-Project`), as described in `docs/ENGINEERING.md`.

## Environment and permissions

Executing existing repository tools and restoring project dependencies within the established development environment is allowed when relevant to the task. This does not authorize persistent host provisioning, administrative installation, CI/workflow changes, or remote infrastructure changes; those require explicit project authority.

## Do not

- broaden scope;
- perform broad documentation synchronization unless requested;
- put milestone-specific instructions into this file;
- treat external guide documents as repository authority;
- put complex project semantics into shell launchers.
