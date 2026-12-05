# Planning Extension — .NET AI Workbench

ID: `dotnet-ai-workbench`
Version: `0.1.0`
Provenance: provider-authored canonical template, carlrabbit/dotnet-ai-code-hygiene, docs/planning-extension/EXTENSION.md. At adoption record the exact provider commit and any local modifications in the consuming copy. Do not fetch mutable upstream text during ordinary planning.

## Applicability

Adopt explicitly in a consuming project using Agentic Project Guides 1.2.0 or a compatible later guide. This extension prescribes agent operations, not software integrations. The project selects which tools it uses and their applicable scopes during adoption: AgentTrace for implementation/correction sessions, Autoformat for C# source-changing work, Hygiene only for explicitly selected lifecycle/review tasks. Do not impose .NET tools on unrelated projects or new obligations on accepted milestones retroactively.

## Project initialization and planning

- The workstation operator maintains the default workbench installation. Ordinary users and agents invoke the installed commands directly; no revision pin, deployment ID reporting, environment changes or installation task is needed in ordinary milestones. Confirm required commands/skills are available at the execution locus; use existing installation and skills. Only an explicit setup or workbench-development assignment authorizes installation, deployment or tool changes.
- Resolve the project-selected skills directory, tool scope and configuration. If adoption includes seeding skills, use the existing tool's `skill sync --target <skills-root>` with the actual directory, inspect conflicts and preserve local edits. No automatic sync. For AgentTrace, choose existing project storage or default JSONL in .agenttrace/sessions; ensure local trace output is ignored by Git during authorized adoption. A configuration file is needed only for a non-default store; no trace wrapper, hooks or code.
- Record project-specific applicability and the resolved operations in normal project authority or the ready milestone, not just a prompt. Carry applicable operations into every implementation/correction prompt. The implementer need not read this extension.

## AgentTrace: direct session operations, not a deliverable

For each applicable implementation/correction session, give the implementer a concrete session key (normally milestone ID or PR number) and actor key (unique among concurrent agents). Reuse the session key across related corrections; keep the same actor for a resumed session, give a separate concurrent/detached execution its own actor. Select the target repository for the trace; invoke from that repository or supply `--repo <actual repository path>` when elsewhere.

Use the existing `dotnet-agenttrace` skill. At session entry, before ordinary implementation activity after obtaining the handoff and any necessary preflight, call `agenttrace start --session <key> --actor <actor>`; on resuming a paused session call `agenttrace resume --session <key> --actor <actor>` instead. For each actual development shell command (including validation, Git and formatter calls), invoke the recorder directly before and after the command:

```powershell
agenttrace command start --session M0040-example --actor implementer-a --command "git status --short"
git status --short
agenttrace command end --session M0040-example --actor implementer-a --command "git status --short" --exit-code 0 --status complete
```

This example shows a successful command; the agent supplies the **actual** exit code and status, never assumes zero. Record the same actual command text before and after; use the sensitive-command policy in the skill, and avoid putting secrets into commands. If no exit code was observed, record the actual known interrupted/incomplete status; never fabricate outcomes. AgentTrace recording calls themselves are excluded from tracing. External/MCP operation annotations are optional unless the project explicitly selects them.

The agent issues these calls itself through its normal execution tools. Do not ask the implementer to "integrate AgentTrace"; ask it to **use AgentTrace while performing this session**. No repository script, command wrapper, shell function, hook, instrumentation, application dependency or integration code is a deliverable. A command and its recording calls may be issued in the same shell invocation if necessary to retain the observed exit code; no reusable scripting layer is required. Do not turn logging each command into a new acceptance ID or test.

Before final reporting, call `agenttrace stop --session <key> --actor <actor> --note "<actual outcome>"` for completed or blocked sessions; call `agenttrace pause --session <key> --actor <actor>` when pausing, if able. If abruptly interrupted, resume without fabricating missing end events. A missing recorder or logging failure is reported once, and ordinary authorized product work continues; the planner must explicitly resolve any different project-specific failure policy before readiness. Report meaningful trace availability/session key and gaps in the existing completion note; no new evidence registry, trace export, or committed trace file is required. Review the existing trace only when applicable and available; do not reconstruct unobserved activity. Carry the same entry/exit policy into correction prompts.

## Autoformat: ordered completion

For adopted C# formatting scope, the planner selects explicit target paths and the existing managed policy. At authorized project initialization, prescribe `dotnet autoformat init` from a clean Git checkpoint; review and commit the policy change within the authorized branch before normalization. If already initialized, do not gratuitously reinitialize. For ordinary C# changes, specify the authorized changed C# files or agreed wider scope, a clean committed checkpoint on the authorized work branch (explicitly allow the necessary commit), then `dotnet autoformat normalize <paths...>` before final affected-code validation. Inspect the formatter diff, repair actual regressions within scope, and commit final work. No check-only mode; the formatter mutates source. Do not use the whole-repository default for narrowly scoped work; no formatter run for documentation-only changes. When the required clean checkpoint or policy cannot be established within authorization, report the actual obstacle; never stash, reset or discard unrelated work. If the formatter fails, inspect partial changes, recover explicitly, and report remaining defects or blockers. The planner selects any different policy or recovery scope. Do not introduce a formatting wrapper or tool integration code.

## Hygiene, development exceptions and releases

Hygiene is not a mandatory finishing gate for every milestone. Use the existing tool and skill only for the explicitly authorized profile/lifecycle or semantic-review scope, including the existing external baseline-approval contract. Workbench fixes belong to a separate authorized workbench task; only explicitly authorized workbench-development sessions use the shared development channel. Do not require version selection, custom workbench integration or NuGet publication during normal product work. A separate release assignment follows the product's actual release authority.

## Handoff example

For an adopted project with AgentTrace and Autoformat, the durable milestone and generated prompt state: "Use AgentTrace directly during this session according to the existing dotnet-agenttrace skill. Session M0040-example, actor implementer-a. Start before implementation, record actual development commands and their outcomes; do not trace recorder calls. Stop on completion or blockage; pause if interrupted. Logging failure: report once and continue authorized work. This is an execution operation, not a product deliverable. For the authorized changed C# files, commit a clean checkpoint on this work branch, run dotnet autoformat normalize with those explicit paths, inspect changes, then run the declared final checks. Use the installed default workbench." Replace example identifiers and scopes with the actual resolved assignment. If no C# changes apply, omit the formatting instruction.
