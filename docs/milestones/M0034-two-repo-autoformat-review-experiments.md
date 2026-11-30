# Milestone — M0034: Two-Repository Autoformat Review Experiments

**ID:** M0034  
**State:** A3 implemented on PR #51 — single authoritative custom readability pass; focused Autoformat verification 57/57; AWAITING HUMAN REVIEW of the A3 implementation. CORR-07 deferred pending owner review; REVIEW-01 pending; DOC-01 partial. M0034 is not closed and is not self-approved.  
**Type:** investigation with bounded product correction  
**Planning base:** workbench `main` at `33f438a3c4507ea5ad86ac12bb587adacc682273`  
**Methodology:** pinned Agentic Project Guides **1.1.1** in `.guide/system/` and project `docs/PROJECT-GUIDANCE.md`  
**Target repositories:** `carlrabbit/yadg` (observed `main` `1d3342e136b5b7fb65bd9357ae25d26d416ed23f`); `carlrabbit/dotnet-ai-code-hygiene` (observed `main` `33f438a3c4507ea5ad86ac12bb587adacc682273`)

## Goal and target capability

Publish **two new, independent, reviewable Autoformat adoption experiments**: one against YADG and one against the workbench itself. In each repository initialize/verify the actual current policy, run **the real mutation-only formatter once** over its eligible C# source, perform **one diagnostic solution build** on the resulting output, and open a **Draft PR against that repository's `main`** containing the unmodified formatter diff. The PRs are intentionally **DO NOT MERGE** and remain available for the project owner to leave inline/general comments about formatting defects, undesirable but policy-compliant changes and possible follow-up issues.

This began as an evidence-and-review milestone, **not an authorization to implement unspecified corrections**. The A2 correction contract below now authorizes only its explicitly enumerated workbench Autoformat fixes and regenerated review artifacts. The project owner's comments may lead to a subsequent agreed amendment to M0034, a focused correction milestone, or deliberate acceptance of a limitation. Do not silently convert comments into new implementation requirements. The required human review is the reason to keep this milestone open after both PRs are published.

## Historical initial experiment contract (completed; retained for provenance)

The following describes the initial experiment only, not current correction execution. A2 and its corrected experiment route are the operative instructions.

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

## A2 — Planning correction to the first owner-authorized amendment (2026-11-29)

**Historical A2 contract, retained except where A3 explicitly supersedes it.** A2 replaces the original correction decisions and ownership table; the original amendment remains in Git history at `ebaf7c196cb43839a2e6c5235385f46622fc5a8b`. Preserve the initial experiment results, all six historical obligation IDs and all eight correction IDs. The owner authorized this planning correction, not new feature families or target repairs. Product correction implementation is pending.

### Planning evidence and decisions

At the original formatter source `33f438a`, `RewriteEngine.Rewrite` runs canonicalization (including layout), SDK style, SDK whitespace, final `NormalizeLayout`, then retained-comment indentation restoration. The final pass exists specifically because SDK formatting can undo the full vertical parameter layout. `LayoutRewriter.IndentTrivia` counts type/namespace/block ancestors (including file-scoped namespaces), not actual nested expression continuation levels, and returns existing newline trivia unchanged. `CompactMemberBoundaries` limits excess newlines but does not insert missing ones. The final `VisitBlock` also contains inline-declaration modernization: that is not layout and must not run after SDK style. These observations explain why merely configuring the SDK cannot guarantee final shape. `AutoformatPolicy.EnsureInitialized` and CLI `Initialize/EnsurePolicy` repeat project-aware validation; the existing managed-marker path does not support additive policy upgrades.

In raw Workbench PR #49 at `6504bbe`, `Program.cs` lines 35–68 mixes hanging arguments and block-lambda indentation and leaves anonymous report members on one line; lines 20–32 preserve compact control blocks/multiple statements. `GateLocalReview.AcceptedBeforeThisGate` and `ModernizationSourceExceptions` demonstrate nested boolean/conditional continuation defects. Anonymous-object member newline is already normally true in Roslyn; the observed output does not demonstrate that explicitly setting it will fix it. The exact pinned Windows SDK is not available in the planning environment; no SDK capability result is claimed here.

### CORR-01 — Source-only var eligibility

Keep the existing recognized initializer families and direct-type inference, including sized/jagged array type syntax. For **potentially reference-valued** initializers (object creation including unknown named types, arrays, string literals, reference/unknown element collections), retain var if the local may subsequently be written or exposed by writable reference. This deliberately sacrifices some conversions of reassigned nonnullable references and named structs in exchange for preserving inferred nullable flow without semantic-model project loading. Numeric and bool literals may still convert to their exact inferred primitive type even when later assigned; their explicit type does not narrow nullable reference flow. Do not invent nullable annotations. No blanket removal of var modernization.

Determine candidate writes from the original enclosing syntax scope before rewriting; include simple/compound/coalescing assignments, deconstruction targets, increment/decrement and ref/out arguments or writable ref aliases/escapes, including captured writes inside local functions/lambdas and loop bodies. Member/element writes (e.g. `items[0] = x`, `item.Name = x`) and ordinary reads do not reassign the local. Distinguish clearly separate declarations/scopes and member names from references to the candidate; if binding cannot be determined cheaply from syntax, retain var rather than guess. Preserve existing retain annotations and untargeted collection protections. Other SDK diagnostics retain their existing contract.

Examples: `var directory = new DirectoryInfo(path); directory = directory.Parent;` remains var; `var x = new Widget(); Mutate(ref x);` remains var; `var items = new int[4]; items[0] = 1;` becomes `int[] items = new int[4];`; `var count = 0; count++;` becomes `int count = 0;`; a stable `var widget = new Widget(); Use(widget);` becomes explicit. A captured assignment must retain var. Avoid scanning the entire file per candidate.

### CORR-02–04 — Fixed architecture and bounded SDK capability experiment

**Final output is the contract, not the existence of an EditorConfig option.** Keep SDK style diagnostics and ordinary whitespace as existing batched phases, followed by custom final layout and retained-comment restoration. Custom layout owns the exact line breaks **and indentation of the syntax boundaries it introduces or canonicalizes**, including pre-existing malformed continuations in its supported shapes. Derive indentation from the enclosing construct's actual base indentation and expression nesting, not raw ancestor count; file-scoped namespace adds no level. Do not replace SDK general spacing/indentation or rerun SDK after final custom layout. Keep the final pass layout-only: relocate any inline-declaration modernization to the canonicalization phase, preserving its eligibility and trivia. SDK style still follows canonicalization. Preserve direct file mutation, batching, file selection, checkpoint/partial failure behavior, parse options, newline/encoding, retain and comment/directive boundaries; report actual phases accurately in text/JSON and notices against final output.

Set `csharp_preserve_single_line_statements=false` and `csharp_preserve_single_line_blocks=false` in the managed policy; keep/add `csharp_new_line_before_members_in_anonymous_types=true`. These settings deliberately apply to both commands and the transitional Hygiene delegate, including SDK expansion of eligible accessors and other supported single-line blocks, not just if/try/catch. Compact auto-properties without executable bodies may follow SDK behavior. Ordinary object initializer layout and arbitrary generic-type wrapping are not new rules. `format` remains SDK-whitespace-only (plus existing retained-comment handling), with no custom modernization, wrapping or layout fallback; any SDK limitation is documented. `normalize` must achieve the canonical supported shapes below.

**Bounded experiment, before choosing rule implementation:** on the intended Windows executor with the exact recorded SDK (or explicitly reconcile a changed SDK), use one disposable minimal SDK project with clean baseline and a compact fixture combining same-line statements, if/try/catch, a one-line accessor, an anonymous object inside Serialize, a vertical parameter list and nested lambda/condition. Compare (A) existing SDK whitespace with the old policy and (B) the same command with the three settings, recording exact effective options, source before/after, SDK version and exit. Inspect intermediate and final output, not just configuration. Reuse the same fixture for final verification. Compare only the relevant differences; do not run a repository benchmark or broad SDK test matrix.

For each compact-statement/block or anonymous-member behavior: if B meets the canonical shape and final custom layout preserves it, SDK is the sole owner; otherwise custom **normalize-only** layout owns the missing, specifically demonstrated syntax boundary (statement siblings/braced executable blocks or anonymous initializer members as applicable), including indentation, without duplicating working SDK behavior. No general formatter, no additional SDK diagnostic, no whole-document NormalizeWhitespace, no repeated SDK passes. This fallback is authorized by A2, not an open-ended implementer design decision. If neither candidate can satisfy the examples while preserving trivia, report exact counterexample and return only that unresolved material case to planning. Unsupported/protected cases remain unchanged with the existing soft-line reporting. Do not claim SDK verification until actually run.

**Managed upgrade:** recognize the exact valid previous managed block and add the three missing fixed keys inside it; preserve unrelated bytes/BOM/newline and reject malformed, duplicate or explicitly conflicting owned keys or applicable external overrides. Validate effective values for eligible C# files against the **prospective** policy, including nested/later applicable overrides and missing keys, before publishing a changed file; do not temporarily publish invalid policy. Preserve concurrent-change checks and atomic replacement. A valid already-current block is a no-op; reject unsupported ambiguous old blocks with a specific diagnostic. New installation uses the same prospective validation. `format`/ `normalize` require current complete policy, not implicit upgrade.

### Canonical layout examples (normalize)

The following are exact local conventions for eligible unprotected constructs. A single physical newline separates statements; a blank line means exactly two line endings with no whitespace-only content. Use four spaces per continuation level under the managed policy. Keep short simple invocations on one line when they fit; for long calls (project's 120-character soft target including indentation), or calls containing a multiline argument/block lambda, use full vertical argument layout: opening delimiter remains with callee, each argument starts one level deeper than the invocation's line anchor, closing delimiter returns to that anchor. Nested multiline invocations add another level. A block lambda's braces align with its argument start; body is one level deeper. Keep a short nested expression inline if it fits; do not automatically explode every nested invocation. Once a supported construct is multiline, canonicalize its boundaries consistently so a second normalization does not collapse/re-wrap it. The same conventions apply to existing complete vertical declaration lists (three or more parameters, or existing long-list threshold). Keep receiver/member access together and existing fluent chains. For long logical chains break after the logical operator; for long conditionals put ? and : at one continuation level relative to the owning expression, nested conditionals add one level. Do not split tokens or change grouping/associativity.

```csharp
root.SetAction(
    parse => Run(
        () => parse.GetValue(yoloAll)
            ? RunYolo(
                parse.GetValue(attestAudit),
                parse.GetValue(denyAudit),
                parse.GetValue(auditDirectory),
                parse.GetValue(output) ?? "text"
            )
            : RunAutonomous(parse.GetValue(output) ?? "text")
    )
);

auditNext.SetAction(
    parse => Run(
        () =>
        {
            AuditNextWork work = new ReadOnlyAuditEngine().Next(parse.GetValue(auditRun)!);
            Console.WriteLine(JsonSerializer.Serialize(work, Json));
            return 0;
        }
    )
);

Console.WriteLine(
    JsonSerializer.Serialize(
        new
        {
            status = "report-complete",
            reportJson = Path.Combine(directory, "report.json")
        },
        Json
    )
);
```

For boolean chains and conditional expressions inside an expression-bodied member, a wrapped continuation is deeper than the actual declaration/body anchor (and deeper still inside nested calls); e.g.:

```csharp
bool AcceptedBeforeThisGate(Candidate candidate) =>
    observations.Any(
        o => o.RuleId == rule.Id &&
            o.SubjectId == candidate.Subject.Identity &&
            o.GateId != ruleGateId
    );

string status = isValid
    ? isNative
        ? "native"
        : "custom"
    : "invalid";
```

Every adjacent member has a physical newline, including after an expression-bodied member. Exactly one blank line between adjacent methods, constructors, nested types/records, and boundaries between such members and fields/properties; contiguous fields/options may remain grouped. Attributes/doc comments attach to their member; put the separator before attached trivia, not inside it. Directive/retain or uncertain comment boundaries are protected. Within a block separate declaration/setup groups from subsequent action/control-flow groups: keep consecutive declarations together and consecutive related calls together, but insert one blank line at declaration-to-nondeclaration and nondeclaration-to-declaration transitions (in addition to existing visual-block rule). Do not separate related else/catch/finally or insert blank lines between each option declaration or each registration call. Example:

```csharp
Option<bool> attest = new("--attest");
Option<bool> deny = new("--deny");

root.Options.Add(attest);
root.Options.Add(deny);

Command audit = new("audit");
Option<string> run = new("--run");

audit.Options.Add(run);
audit.SetAction(HandleAudit);
```

Compact executable blocks and statement siblings expand into separate lines; ordinary SDK indentation/brace policy remains the baseline. Anonymous objects in normalize use one initializer member per line, braces at the new-expression anchor; do not reflow protected comment/directive/retain constructs. Canonical examples establish the decision between hanging and vertical wrapping; shorter unwrapped variants remain allowed only under the eligibility rule above. Keep 120 soft, not a hard limit; no semantic refactoring, generic type pretty-printer or new configuration surface.

### CORR-05 — Initialization economy

One project-aware target discovery/effective-policy evaluation per init, whether create, upgrade or validate. Evaluate candidate policy without mutating unrelated content; preserve concurrent-change detection, nested effective override and clean-checkpoint contracts. Remove repeated CLI EnsurePolicy scans; keep the mutation commands' independent entry validation. Record actual changedPaths (upgrade is a change; repeat init is not), one corrected workbench init wall time, no SLA. Do not optimize unrelated normalization performance in this milestone.

### CORR-06 — Focused, discriminating verification

Use existing test projects and source-string tests; no new infrastructure. Assert exact expected strings or relevant contiguous source fragments independent of transformation logic, with positive/negative/boundary contrast:
- var: both actual DirectoryInfo.Parent shapes and captured/ref/out write vs stable object, primitive reassignment and sized-array element write; distinguish member write from local reassignment, preserve scoped/retained cases. Verify no CS8600 at original sites in corrected target builds.
- layout: same-line expression-bodied method pair becomes two physical lines with exactly one blank line; already-canonical result unchanged; grouped option declarations and registrations with boundary; full vertical vs short call, nested block lambda, anonymous object, long boolean and nested ternary with exact continuation/closing indentation; verify syntax/token preservation for layout-only paths (including no inline-declaration modernization after SDK). Include protected comment/directive/retain and CRLF cases. A check merely counting line breaks cannot pass.
- policy: old valid block upgrade vs current no-op, external nested conflict and malformed marker; assert unrelated bytes and unchanged file on rejection, one project-aware scan per successful init, concurrent replacement protection. Use existing seams where possible; no elaborate test instrumentation.
- one real SDK fixture (reuse capability project) compares old/new settings, then real `format` and `normalize` on identical clean inputs. Assert SDK-only format contains no custom transformation, normalize's final exact canonical shapes including any authorized fallback, existing vertical parameters, actual phase reporting, no unsupported mutation or trivia loss. Run normalize once again on a committed first output and assert identical bytes/zero changed files; do not use repeat runs of full target repositories. Retain the smallest durable real-SDK regression that uniquely detects boundary drift; do not add SDK process per case.

### Amendment acceptance obligations

- **CORR-01:** nullable-sensitive var eligibility above; both original CS8600 patterns fixed; safe conversions retained.
- **CORR-02:** effective SDK settings and safe additive policy upgrade; evidence of SDK capability and only narrowly authorized normalize fallback; format remains SDK-only.
- **CORR-03:** exact member/statement and declaration-group boundaries; protected trivia survives.
- **CORR-04:** canonical nested call/lambda/conditional/boolean/anonymous layout and correct final indentation; no SDK/custom responsibility gap; final pass layout-only.
- **CORR-05:** one effective project-aware evaluation per init; no weakening of safety; one corrected timing.
- **CORR-06:** focused discriminating verification above; one reusable SDK fixture, byte fixed point.
- **CORR-07:** regenerate both raw outputs from original baselines with one pinned corrected CLI; append to existing draft PRs, diagnostic build each, truthful evidence; no merge.
- **CORR-08:** reconcile operative specs, phase reporting, milestone, ledger, research and PR description; record actual SDK decision/evidence, leave owner review pending.

### Corrected experiment and review route

After corrections, build one new Release CLI DLL **from the corrected workbench implementation branch**, outside both experiment checkouts, and use that **identical immutable DLL** for both targets. Rerun **one** `init`, **one** full `normalize`, and **one** diagnostic root-solution `dotnet build -c Release` per target on fresh disposable checkouts of the **original recorded experimental `main` base SHAs**; if a target branch state changed materially, reconcile rather than silently mixing baselines. This is a new post-correction comparison, not a repeat measurement of the initial experiment.

Append new policy/output commits to the **existing** [Workbench Draft PR #49](https://github.com/carlrabbit/dotnet-ai-code-hygiene/pull/49) and [YADG Draft PR #26](https://github.com/carlrabbit/yadg/pull/26) branches; **never rewrite or force-push their initial raw-output commits**. Because each PR's HEAD must represent formatter output from the baseline with its own policy, use a reproducible fresh-baseline generation and commit only the raw diff needed to transition the original experimental PR's resulting files to the corrected generation. Preserve the existing user's inline comments even if GitHub marks old diff locations outdated. Do **not** apply hand fixes to either generated consumer output to make a build pass. Record exact commit SHAs, selected/changed counts, timing, true compiler diagnostics, and improvement/regressions. A failure is evidence for review, not permission to repair targets.

This first amendment allows product and test changes **only in workbench Autoformat and directly affected documentation**, not general target-code changes, formatting Hygiene's own sources as production changes, guide upgrades, installed tool packaging, semantic redesign or release qualification. No further speculative rule families are authorized. The owner will review the **updated** Draft PRs again before declaring M0034 complete; leave `REVIEW-01` pending and report `AWAITING HUMAN REVIEW` after correction outputs are published.

## Effective scope, validation and completion

In scope: A2 Autoformat product/test/policy and directly affected documentation changes, one corrected external Release DLL, original-baseline regeneration and append-only updates to existing Draft PRs, one diagnostic build per target and focused checks defined above. Out of scope: target hand repairs, unrelated rule families, broad tests or performance studies, guide migration, packaging, release qualification, or merging experiment PRs. Historical original obligations TOOL-01, YADG-01, SELF-01 and BUILD-01 remain complete for initial experiments only; REVIEW-01 remains pending; DOC-01 remains partial. Their original acceptance criteria remain in Git history and ledger, and are not repeated execution work.

The intended executor is the same Windows development implementer that built and ran the original SDK 11 experiments and published both Draft PRs. Verify SDK, clean checkpoints and target write access; no invented execution locus or installation. A2 expressly allows the bounded SDK capability trial above; record its result rather than assuming success. Focused source tests and one reusable SDK fixture supply correctness evidence; the two real target runs supply comparative adoption evidence, not release gates. Build failures outside the corrected obligations are reported, not automatically repaired. Preserve prior evidence and all 14 ledger IDs.

After publishing updated Draft PRs, report AWAITING HUMAN REVIEW with exact commits, evidence and unresolved limitations. The project owner's explicit decision is required to close REVIEW-01, DOC-01 and M0034. No automatic approval or merge.

## A3 — Single authoritative custom readability pass (2026-11-30; ready)

**Effective correction contract.** The owner authorized removal of redundant preliminary custom layout after reviewing the A2 final-generation defect. A3 supersedes A2 only where the phase responsibilities, focused verification and execution sequencing below differ. All other A2 rules, protected invariants and all 14 obligation IDs remain binding. The pre-A3 accepted implementation and evidence are retained at `9aba26a256c49cd648fd8096f3fb66f2e2d2a4e1`. This is a bounded product correction within M0034, not a new feature family.

### Evidence and architectural decision (CORR-04)

At the reviewed head, `CSharpCanonicalizer.Normalize` runs the existing modernization rewriter twice and then calls `NormalizeLayout`; `RewriteEngine.Rewrite` runs SDK style and SDK whitespace and calls the same layout operation again. The initial readability pass measures intermediate source, e.g. explicit type plus explicit constructor type before IDE0090 shortens the constructor, or a return on a compact control-flow line before SDK whitespace expands the block. The subsequent layout pass treats introduced newlines as sticky. The final Workbench PR #49 at `2f82400a9ca72c9ef2a648ed1f139f1816d0d46f` contains unnecessary vertical calls in RepositorySession.cs, SharedModernizationBudget.cs and ToolInstallationScope.cs (see research report). Identical short return expressions appear in different layouts. The second pass has a demonstrated purpose; no prerequisite for an entire preliminary readability pass has been demonstrated.

**Binding production sequence:** custom syntax modernizations only → approved batched SDK style → batched SDK whitespace → exactly one custom canonical readability layout per eligible file → existing retained-comment indentation restoration → final-output reporting. The two existing modernization-rewriter visits are not two layout passes; keep their behavior. Separate callable modernization and layout operations, with names and call sites making their responsibilities explicit. Remove the initial full custom layout invocation from the production pipeline, rather than adding a post-hoc wrap-reversal algorithm, another SDK invocation, a new policy setting or a generalized pretty-printer. Direct unit tests may compose the operations for existing source-only cases, but cannot substitute that composition for the actual production ordering.

SDK input must remain lexically valid for eligible valid input: preserve necessary token separation, trivia, parse options and encoding when serializing rewritten syntax. If a concrete modernization needs minimal token/trivia preparation, correct that transformation locally; it is not permission to reintroduce a whole-source preliminary layout pass. If a material incompatibility cannot be resolved within this architecture, return the exact counterexample to planning. Preserve A2 SDK ownership, authorized fallbacks, supported visual boundaries, source selection, mutation/clean checkpoint behavior, style diagnostics, protected comments/directives/retains and final notice accuracy. `format` remains SDK-whitespace-only plus existing retained-comment restoration. Transitional Hygiene must continue delegating consistently.

Length decisions for new readability breaks use the post-SDK physical source and anchor columns. For otherwise eligible short calls that fit, do not introduce a vertical argument list because of intermediate explicit-type expansion or a previously compact block. Genuinely long calls, multiline arguments and block lambdas still use the existing vertical convention; declaration parameter thresholds and supported existing multiline layout retain A2 behavior. Do not prescribe wrapping an assignment at '=' or add a new unwrapping rule for user-authored/existing multiline calls. A3 fixes premature newly introduced breaks from a fresh input, not wholesale reflow of already formatted experimental trees. The 120-column goal remains soft; short logical chains need not be wrapped solely to resemble an illustrative example.

### Focused acceptance (CORR-04, CORR-06, CORR-08)

Use existing fast string-in/string-out checks for the independently callable modernization and layout operations. Verify the production ordering (including absence of custom readability wrapping in SDK input) using the existing phase-runner seam or an equally cheap direct assertion. Add contrasting source cases based on the observed failures: explicit type expansion followed by SDK implicit object creation, compact control flow followed by SDK block expansion, and a genuinely long or multiline argument list that still wraps. Assert the exact relevant output, not merely changed-line counts. Reuse the one existing real-SDK fixture: include valid C# short constructor/return cases that reproduce the intermediate-length issue; assert final short inline calls and the retained genuine vertical cases, existing parameter, anonymous-object, comment/directive/retain boundaries, clean identical mode inputs and committed byte-identical fixed point. Establish that modernized source is usable by the real SDK without preliminary readability layout. Run only the affected focused checks and existing fixture; no additional SDK suite, extra process per case, full repository validation, release qualification or benchmarking. Reconcile operative specs and phase descriptions with actual execution (the existing four public phase labels may remain if accurate); record results and any real residual limits.

### Execution sequencing and review

The A2 final generations at Workbench PR #49 `2f82400` and YADG PR #26 `a880cab` remain historical evidence for CLI `66eb444`, not A3 validation. **Do not run either full repository experiment or diagnostic target build in this correction round; do not modify their branches or generated source.** CORR-07 remains pending for the corrected A3 revision, with the completed A2 regeneration evidence preserved. After review of the focused implementation, the owner will decide whether/when to authorize further regeneration under the existing A2 route; this defers, not silently waives, the obligation. Stop at implementation review with CORR-07 deferred, REVIEW-01 pending and DOC-01 partial. Do not claim milestone COMPLETE or that only owner approval remains while implementation or required evidence is outstanding. Keep all 14 obligation IDs with one current status per ID.
