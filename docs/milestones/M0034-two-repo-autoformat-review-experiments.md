# Milestone — M0034: Two-Repository Autoformat Review Experiments

**ID:** M0034  
**State:** AWAITING HUMAN REVIEW (experiments executed; owner decision pending)  
**Type:** investigation  
**Planning base:** workbench `main` at `33f438a3c4507ea5ad86ac12bb587adacc682273`  
**Methodology:** pinned Agentic Project Guides **1.1.1** in `.guide/system/` and project `docs/PROJECT-GUIDANCE.md`  
**Target repositories:** `carlrabbit/yadg` (observed `main` `1d3342e136b5b7fb65bd9357ae25d26d416ed23f`); `carlrabbit/dotnet-ai-code-hygiene` (observed `main` `33f438a3c4507ea5ad86ac12bb587adacc682273`)

## Goal and target capability

Publish **two new, independent, reviewable Autoformat adoption experiments**: one against YADG and one against the workbench itself. In each repository initialize/verify the actual current policy, run **the real mutation-only formatter once** over its eligible C# source, perform **one diagnostic solution build** on the resulting output, and open a **Draft PR against that repository's `main`** containing the unmodified formatter diff. The PRs are intentionally **DO NOT MERGE** and remain available for the project owner to leave inline/general comments about formatting defects, undesirable but policy-compliant changes and possible follow-up issues.

This is an evidence-and-review milestone, **not an authorization to implement unspecified corrections**. The project owner's comments may lead to a subsequent agreed amendment to M0034, a focused correction milestone, or deliberate acceptance of a limitation. Do not silently convert comments into new implementation requirements. The required human review is the reason to keep this milestone open after both PRs are published.

## Architecture, decisions and invariants

### Current actual Autoformat contract

M0031 removed Autoformat `--check`, `--changed` and shadow preview. The current CLI supports `init` and mutation-only `normalize` or default normalization; it requires a **clean Git worktree/index and known commit-valued HEAD** at mutating command entry. Use the supported built CLI, not an earlier version, global installed tool, legacy Hygiene formatting or invented check mode. `format` is SDK-whitespace-only and does **not** substitute for the full opinionated `normalize` experiment.

Build the standalone Autoformat CLI **once in Release from the exact selected workbench source baseline**, separately from both experiment worktrees. Execute that pinned compiled DLL via `dotnet <absolute-path-to-built-Autoformat-CLI.dll>`, with working directory set to each disposable target repository root. In particular, do **not** use a formatter binary compiled from already modified self-hosting source; both targets must receive identical formatter implementation/policy. Record actual source/build revision, SDK and OS.

The workbench's root `.editorconfig` already contains an Autoformat-managed block, so `init` should validate it and may produce **no commit**. YADG's observed `main` has no root `.editorconfig`, so `init` ordinarily produces one. Treat initializations as observed behavior; preserve existing unrelated policy bytes and fail clearly on incompatible policy rather than silently overriding it.

### Experiment boundaries, Git history and review

Use **fresh disposable clones/worktrees** and **new branches/PRs** for *each* repository. Base each on its actual `main` HEAD at experiment start and record exact SHAs; the above observed SHAs establish the planning context. If `main` advanced, record the new base and inspect material changes before starting. Never use or mutate the existing historical YADG Draft PR #22, its commits, or earlier M0028–M0030 experiments.

For each target:

1. Verify a clean checkpoint and correct root solution; perform `init --output json` **once**. If it changes `.editorconfig`, commit that policy-only change as the formatter's next clean checkpoint; otherwise record the no-op and proceed.
2. Run `normalize --output json` **once**, without restricting paths, so the supported full eligible C# population is selected. Record exit code, selected/changed counts and paths, notices, elapsed wall time and any partial-edit failure. Do **not** rerun after failure merely to achieve a green output.
3. Preserve source output **exactly as generated**. Stage and commit only the formatter-produced C# changes in a separate source-output commit if any. Do not hand-repair code, change the formatter, add `retain` annotations, tidy diffs or silently reformat generated results.
4. Run **one** `dotnet build <repo-root-solution>.slnx -c Release` on that formatted checkpoint. Record success/failure, error codes, file/line and useful warnings. Compile even if formatter output appears poor; if the normalization failed partway, report the partial state and do not claim a complete adoption experiment. No tests, renders or package builds.
5. Push branch and create a **new Draft PR targeting `main`**, even when the build fails; make the state **Experiment / DO NOT MERGE** conspicuous. Keep policy, source output and any necessary review-only note distinct. PR description contains exact formatter/target SHAs, commands, timing, raw change summary, build outcome and limitations. Do not force-push/rewrite the experiment history. If the formatter produces no diff and `init` is also unchanged, add only a tiny, clearly labeled *review-only* experiment note commit to provide a valid PR diff—never fabricate a source change.

The two PRs are **review surfaces**, not production candidates. Leave them open and unmerged, even if a diagnostic build passes. Do not add a package, published tool, CI workflow, repository-specific source repair, broad test suite or new testing infrastructure.

### Self-hosting and YADG considerations

- **Workbench:** target `carlrabbit/dotnet-ai-code-hygiene`; solution `DotNetAiWorkbench.slnx`; formatting may modify Autoformat's **own** sources, legacy Hygiene, AgentTrace and tests. The formatter DLL must be built and kept outside the target working tree. Capture any self-hosting compilation regressions without using freshly rewritten Autoformat code to regenerate its own output. The *planning branch* and implementation branch are not the target experiment; start from `main` independently.
- **YADG:** target `carlrabbit/yadg`; solution `Yadg.slnx` (net10.0 projects, SDK 11 host). Its historical experimental PR #22 and past nullable/array errors are background only; use the **new** current `main` source. A build failure can be pre-existing or formatter-induced—classify cautiously. Only if attribution is materially ambiguous, compare the affected unchanged baseline source or execute **one** baseline diagnostic build in a separate untouched checkout. Do not "fix YADG to make the experiment pass."

Build failure is an **observed outcome**, not automatic experiment failure or permission to edit generated code. Reports must distinguish compilation diagnostics demonstrably introduced by formatting from pre-existing failures and from unknown cases. The current M0031 opinionated modernizations do not promise universal semantic equivalence or compilation; the human reviewer determines which findings matter.

## Scope and exclusions

**In scope:** one current Autoformat Release build; two disposable target checkouts/branches; per-repository `init`, one full `normalize`, one solution build; raw output commits and two new Draft PRs; concise reproducibility/evidence record; explicit opportunity for the project owner to comment and decide next steps.

**Out of scope:** repeat normalization or statistical timing studies, `--check`/`--changed`, formatter source improvements, automatic fixing of generated target code, SDK/tool installations, generated Word/LibreOffice artifacts, full solution test runs, Autoformat release qualification, external consumer installations, broad analysis matrices, touching either target `main` or merging either experimental PR. No rework of previous milestone outcomes.

## Acceptance and material obligations

- **TOOL-01 — Pinned formatter and execution provenance.** Build the current independent Autoformat CLI from a clean, recorded workbench source revision, outside both experimental worktrees; verify CLI/SDK usability. Both target runs use the same compiled artifact. Record actual target baselines, OS/SDK and executed commands; do not use removed flags.
- **YADG-01 — New YADG raw experiment PR.** From new disposable YADG `main` baseline, run `init`, checkpoint generated policy, run one complete `normalize` over all eligible files, preserve unmodified output and publish a new, open, Draft, DO NOT MERGE PR against YADG `main`; keep historical PR #22 unchanged.
- **SELF-01 — New workbench self-hosting PR.** From an independent disposable workbench `main` baseline, run `init` (record no-op when policy already correct), run one full `normalize` using the pinned **external** CLI DLL, preserve unmodified output and publish a new, open, Draft, DO NOT MERGE PR against workbench `main`. Do not format the M0034 planning/implementation branch.
- **BUILD-01 — Diagnostic compilation for each output.** After each normalizer attempt, run and record one Release `dotnet build` of the repository's root solution, or explain a concrete blocker if no complete source output exists; classify introduced, baseline and unknown failures without manually repairing generated source. No YADG tests or Workbench aggregate release validation.
- **REVIEW-01 — Reviewable evidence and human decision.** Each PR describes its raw output, source/policy commits, command results, one-run timings, compilation diagnostics and provenance. The two Draft PRs are left open for inline/general comments. **Explicit human review is required for milestone closure**: after both PRs are ready, report `AWAITING HUMAN REVIEW` with links. Do not self-approve, auto-merge, interpret silence as acceptance, or implement arbitrary comments. After the owner decides, record an economical disposition of received comments and agree separately on any corrections to include.
- **DOC-01 — Durable results and ledger.** Update a concise workbench-owned `docs/research/M0034-two-repo-autoformat-experiments.md` with actual outcomes and both PR URLs, and reconcile this milestone, `docs/MILESTONES.md` and seeded ledger. Do not copy generated patches into research; the Draft PRs are the review artifacts.

## Execution obligation ledger

Planner-seeded `.execution/M0034-two-repo-autoformat-review-experiments.md` contains the same six obligation IDs, initially pending. It is not a test-case matrix.

## Validation

**Milestone verification:** The two actual Autoformat invocations and the two diagnostic builds *are* the requested real-boundary checks. The independent oracles are Git diffs/commit history for unaltered output and actual compiler diagnostics for each result. Verify correct target base/branch, clean checkpoints before mutation, actual CLI reports and corresponding source diffs, untouched `main`, and both Draft PRs open and explicitly DO NOT MERGE. One invocation each per target; optionally record timings with a simple PowerShell stopwatch, not a benchmark. Do not run `normalize` a second time for idempotence; that is a different experiment.

**Executor and locus:** A Windows development implementer is intended. **Checked from repository:** both GitHub repositories, current solution paths, Autoformat CLI options, and target policy state. **Documented from previous YADG experimentation:** Windows, PowerShell, .NET 11 SDK, Git and ability to push a Draft PR to YADG; connected GitHub access also supports PR authoring in the workbench. **Initial low-risk preflight:** confirm current executable SDK, Git/clone permissions and write access to both repositories without persistent installation. If an external permission/tool is absent, do not invent a CI runner, install SDKs, or silently change execution locus; report the blocked action with already available results.

**Important risks:** benchmarking stale pre-M0031 CLI; self-hosting from the modified formatter itself; accidental normalization of planning/source branches or user's working tree; a dirty Git checkpoint after `init`; falsely claiming build success; masking a genuine compile-breaking rewrite as an old YADG error; merging an experiment before comment triage; requiring a green build or applying unsolicited repairs.

**Deferred to release:** installed/published tool, platform matrix, integration tests, complete suite, packaging and production adoption. Human evaluation of opinionated readability is not automatable as a fixed true/false compiler verdict.

## Human review and feedback incorporation

**Review required** from the project owner on *both* new Draft PRs. Inline comments identify particular formatting examples; general PR comments capture cross-file or architectural concerns. When both PRs and reports are published, the executor stops at **AWAITING HUMAN REVIEW**. The owner may accept the experiment as sufficiently informative with no fixes, reject a result, or select observations for follow-up. Selected new requirements require an explicit milestone amendment or separate authorized correction task **before implementation**; they are not automatically accepted obligations. Record only concise decisions/links—no separate review system or issue tracker is required.

## Completion note (after execution and human decision)

Document both exact experiment PRs/commits, command outcomes, diagnostic build results, project owner's review decision and any authorized follow-up, and the six ledger dispositions. Preserve the Draft PRs as unmerged evidence unless the owner explicitly decides otherwise.
