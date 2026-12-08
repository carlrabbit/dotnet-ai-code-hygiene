# Hygiene — dormant development reference

Hygiene is not an active Workbench tool as of M0049. It is not deployed, packaged or routinely validated. The previous usage guidance below is retained for explicitly authorized future development; command examples assume an explicitly built CLI, not an installed default command. Current configuration ownership is described in [PROFILE](specs/PROFILE.md) and [REWRITES](specs/REWRITES.md). Do not resume or integrate Hygiene without owner approval. The custom Roslyn hosting risk is recorded in [research](research/HYGIENE-ROSLYN-HOSTING.md).

## First Bootstrap

In a Git repository with a known, clean `HEAD`, ask an implementation agent to run `dotnet hygiene` and follow the emitted steps. On first use, the tool initializes Autoformat's mechanical policy, installs the Hygiene `dotnet-11` v3 analysis profile, and applies Autoformat normalization over eligible repository C# projects. It writes a baseline report under `.hygiene/reports/` with changed paths and observed validation. The report remains **approval-required** until an authorized external approver reviews and accepts the baseline. The tool cannot determine who has that authority.

Review the baseline report and source diff before accepting it. Bootstrap/update preserve the entire existing `.editorconfig` and reconcile only Hygiene-owned profile artifacts/imports; they seed the Autoformat defaults only if `.editorconfig` is absent. Malformed or incompatible Hygiene profile state requires a safe manual decision. The pre-hygiene formatter assessment reports current drift; it does not infer whether a formatter was previously run.

```powershell
dotnet hygiene --output json
dotnet hygiene bootstrap --output json  # manual bootstrap/diagnostics
$baseline = dotnet hygiene --output json | ConvertFrom-Json
dotnet hygiene baseline accept --approver '<authorized identity>' --report-sha256 $baseline.reportSha256
```

Baseline acceptance names the SHA-256 of the exact report reviewed. The tool refuses acceptance if the report or its relevant source/configuration/policy snapshot changes before approval. After acceptance, ordinary source edits remain allowed; a material policy change needs a new approval. A profile marker by itself never authorizes normal gate execution.

## Run on Gates

After the baseline is approved, start autonomous mutation from a clean Git worktree and index with an identifiable `HEAD`, then run `dotnet hygiene` from the repository. It runs Autoformat canonicalization and SDK formatting, infers a trusted local gate where possible, and reports deterministic findings plus selected semantic-review work grouped by source file. Follow only the selected work order. Inspect each rule's questions independently; remediation or acceptance for one rule does not satisfy another. On failure, inspect and recover the partial worktree explicitly; the tool does not roll back or create commits.

```powershell
dotnet hygiene
dotnet hygiene check --base origin/main --output json
dotnet hygiene review accept <batch-handle> <item-id>...
dotnet hygiene review accept <batch-handle> --all
```

Accept only items whose fixed questions you inspected and answered positively. Leave negative or uncertain items unaccepted and use the rule's escalation guidance. Rerun `dotnet hygiene` after source changes. `complete` means the selected gate obligations were processed; it does not certify the full repository population as defect-free. A successful command execution is not itself a complete gate.

The 17 focused general semantic-review rules share a gate budget of at most ten distinct rule-subject obligations, including at most two context-affected obligations. Each obligation is independently judged, and a candidate signal is not proof of a defect. The nine Hygiene modernization review rules retain their separate five-package budget across all families; Autoformat's transformations are applied independently during normalization. Hygiene-only retained candidates may use `// hygiene:retain modernization.<rule-id> -- <reason>`. Autoformat uses `// autoformat:retain <rule-id> -- <reason>` for a construct-specific canonicalization exception. `--review-all` remains bounded.

## Manual Inspection and Debugging

The normal workflow needs no subcommand knowledge. Use these commands for nonmutating diagnostics and review handoffs:

```powershell
dotnet hygiene check src/Example.cs
dotnet hygiene check --changed --output json
dotnet hygiene check --base origin/main --output json
dotnet hygiene check --review-all --output json
dotnet hygiene rules --output json
dotnet hygiene explain <finding-handle>
dotnet hygiene review expand <batch-handle>
dotnet hygiene review handoff <batch-handle> --output json
dotnet hygiene format
dotnet hygiene normalize
```

Use `review handoff` for negative or uncertain items that need the rule's designated reviewer. Its report is `escalation-required`; handed-off items remain outstanding until a reviewer decision returns. Semantic `check` targets `paths`, `--changed`, `--base`, and `--review-all` are mutually exclusive. If gate context is ambiguous, provide a trusted base; the tool does not fetch or invent a remote. Hygiene `format` and `normalize` mutate through Autoformat and require a clean checkpoint. They reject formatter `--check` and `--changed`; `hygiene check --changed` remains read-only semantic review. Normal autonomous cleanup runs SDK format across all eligible project sources. Failures leave edits inspectable and recovery is explicit from Git. The tool does not roll back, commit, reset, or clean.

## Exhaustive read-only audit

`dotnet hygiene --yolo-all` is a separate full audit. The first call asks whether the calling agent was explicitly tasked by the user. If yes, rerun with `--attest-explicit-task`; if no, stop or pass `--deny-explicit-task`. Without affirmative attestation, the scan does not start. The assertion is recorded but not authenticated.

An authorized audit requires a valid initialized profile and accepted baseline; it never creates or refreshes either. It evaluates every enabled deterministic rule without applying changes and enumerates every eligible semantic rule/subject pair, including previously accepted or normally ignored items. It does not bootstrap or update the profile/tool, format or normalize code, change normal review state, ask for fixes, or call an AI provider. The external agent supplies `acceptable`, `problem`, or `uncertain` judgments; the last two require rationale.

The tool creates a local audit directory under `.hygiene/audits/` by default. `dotnet hygiene audit next --run <audit-dir>` returns bounded work with source context. Record agent judgments using `dotnet hygiene audit record --run <audit-dir> --file <judgments.json>`, then create `report.json` and `report.md` with `dotnet hygiene audit finish --run <audit-dir>`. Work and valid judgments remain in that audit directory so collection can resume. Reports disclose that source changes during collection are not tracked and that the inventory is not an atomic repository snapshot. Source text is embedded in audit work; choose a local destination appropriate for that content.

```powershell
dotnet hygiene --yolo-all --attest-explicit-task
dotnet hygiene audit next --run <audit-dir>
dotnet hygiene audit record --run <audit-dir> --file <judgments.json>
dotnet hygiene audit finish --run <audit-dir>
```
