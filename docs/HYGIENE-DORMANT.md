# Hygiene — dormant development reference

Hygiene is not an active Workbench tool (M0049) and M0052 did not reactivate it: it is not deployed, packaged, in the root solution or routinely validated. M0052 redesigned it as a read-only scanner; the contract is [HYGIENE](specs/HYGIENE.md). Do not resume or integrate it without owner approval. Command examples assume an explicitly built CLI. The custom Roslyn hosting risk is recorded in [research](research/HYGIENE-ROSLYN-HOSTING.md).

## Use

Run from a Git repository containing .NET projects. There is no bootstrap, profile, baseline or approval step, and the tool never edits files.

```powershell
dotnet <built>/DotNetAiCodeHygiene.Cli.dll check --output json                  # full scan, no diff
dotnet <built>/DotNetAiCodeHygiene.Cli.dll check --base origin/main --output json # exact commit vs working tree
dotnet <built>/DotNetAiCodeHygiene.Cli.dll check --rule comments.intent.review
dotnet <built>/DotNetAiCodeHygiene.Cli.dll rules
dotnet <built>/DotNetAiCodeHygiene.Cli.dll help --agent
```

`--base` resolves the supplied commit exactly (no merge-base, no network) and compares it with the working tree including staged, unstaged and untracked C# files; fetch or choose the commit yourself. A clean delta reports nothing. A deleted C# file is not ignored: it can end a relationship of a surviving subject (a deleted implementation admits the abstractions it listed), and relationships no rule can attribute are disclosed in the notes (a deleted file whose project cannot be inferred without ambiguity from loaded project directories is not attributed to any guessed project). An unchanged forwarder is admitted when the contract of the method it forwards to changed. Relationship evidence is gathered once per command, not per candidate. Exit 5 means the analysis was incomplete and must not be read as clean.

Findings are deterministic. Review candidates carry the rule's question, legitimate-case boundary, the observed signal, why the delta admitted them (`localityReason`), anchors and bounded evidence; the calling agent judges them. Nothing is recorded, accepted, sampled or capped. Use Autoformat for formatting and normalization.

Optional `.hygiene/config.json` (`schemaVersion`, `disabledRules`, `enabledRules`) toggles whole rules; the German summary rule is off unless enabled or selected with `--rule`. Pre-M0052 `.hygiene/` state is ignored and preserved.

## Validation

```powershell
./eng/hygiene/validate.ps1 -Category Unit
./eng/hygiene/validate.ps1 -Category Interop
./eng/hygiene/validate.ps1 -Category Gate
```
