# Agent Help Contract

The active workbench ships independent `dotnet autoformat` and `agenttrace`. Hygiene is dormant (M0049); M0052 redesigned it as a read-only scanner and did not reactivate it. The text below applies to explicit future development of the explicitly built Hygiene CLI.

`dotnet hygiene help --agent` states: the two scan modes (`check` full, `check --base <commit>` exact-commit delta including the working tree), `--rule` selection and the optional config with the off-by-default German rule, the deterministic-finding versus review-candidate distinction (a candidate is a signal with a question, not a verdict), that there is no sampling or candidate cap, per-candidate evidence bounds with disclosed truncation, the exit codes (0 complete, 2 invalid invocation, 3 product error, 4 environment error, 5 incomplete and never clean), that the tool writes no state and never formats (use Autoformat), and that no AI provider is invoked. It also states the locality contract: relationship-aware rules admit an affected surviving subject (an unchanged forwarder whose callee contract changed; an abstraction whose implementation entry was added, removed or deleted with its file) with the actual change as the primary anchor, a deleted C# file is never itself a finding, and relationships no rule can attribute are disclosed in the notes (a deleted file's project is inferred from loaded project directories only when exactly one plausible owner exists; otherwise attribution is declined and the plausible projects are listed). An unchanged consumer in another project is selected by the changed contract of the provider method it calls, anchored at the provider; a deleted test file selects the surviving production contracts it referenced. It does not describe bootstrap, baselines, review acceptance, handoff, audit or gates; those are removed (see [HYGIENE](HYGIENE.md)).

Each executable also offers `skill show` (exact canonical `SKILL.md` to stdout, no side effects) and `skill sync --target <skills-root> [--force]` (explicit, ownership-checked installation of its own skill folder). `sync` writes only beneath the named skills root; conflicts with local edits or unowned content are refused unless the caller supplies `--force` for that skill only. Hygiene `--build-info` stays a read-only JSON option; `--version` stays scalar.

## Workbench discovery and provenance (M0039)

Active root help surfaces include the planner-authored pointer:

> Local workbench setup and development deployment: https://github.com/carlrabbit/dotnet-ai-code-hygiene#local-workbench-setup
> Use --build-info to identify the running build. Workbench updates are explicit operator actions; tools do not update themselves.

Hygiene help carries the same URL; the former profile-`update` wording no longer applies because the command was removed. The canonical operating procedure stays in the README; skills stay focused on tool usage.
