# Milestone — Razor parser feasibility experiment

**ID:** M0045-razor-parser-feasibility
**State:** complete — investigation executed on PR #74; positive component-mode and fidelity evidence, coexistence demonstrated through an isolated load context, distribution and licensing open. No production implementation.
**Type:** investigation
**Baseline:** main `461331de45b454dff2c0fd33fdd6ccb7234fd045` (M0042 merged), Guide 1.2.0. M0043 / PR #72 and M0044 / PR #73 are independent branches; do not merge, implement or modify either. The owner excluded extraction from M0044 and requested this experiment. M0044's parser choice remains planning-owned.

## Goal and target capability

Obtain reproducible evidence on whether the real SDK-shipped Microsoft Razor compiler provides a maintainable, lossless, project-independent component syntax source for the future Razor layout pipeline (and potentially later organization). A negative result is a legitimate completed investigation if the requested observations and concrete failure evidence exist. No production Razor capability is authorized.

## Architecture and invariants

**Primary candidate:** the Razor compiler distributed with the actual selected .NET 11 SDK, not a separately downloaded historical compiler package. SDK build targets resolve the source generator directory relative to the Razor SDK: see [source-generator targets](https://github.com/dotnet/sdk/blob/main/src/RazorSdk/Targets/Microsoft.NET.Sdk.Razor.SourceGenerators.targets) and [Microsoft's compiler distribution announcement](https://github.com/dotnet/razor/issues/8399). SDK artifacts are tooling assemblies, not automatically part of the target application's framework reference. Do not assume their identities or paths beyond the observed layout. Workbench uses net11.0, global.json version 11.0.100-rc.1.26425.128 with latestFeature roll-forward, Microsoft.CodeAnalysis.CSharp.Workspaces and Workspaces.MSBuild 5.0.0, Microsoft.Build.Locator 1.7.8. Inspect Directory.Build.props and src/DotNetAiWorkbench.Autoformat.Core/DotNetAiWorkbench.Autoformat.Core.csproj. Do not change them.

Run a disposable console harness outside the repository and consumer projects, using the same actual SDK chosen in the Workbench checkout. First record `dotnet --version`, `dotnet --info`, `dotnet --list-sdks` and the evaluated `MSBuildSDKsPath` (e.g. `dotnet msbuild <scratch-project> -getProperty:MSBuildSDKsPath`, with the checkout's global.json copied into scratch). Inspect `Microsoft.NET.Sdk.Razor/source-generators` beneath that root. Enumerate actual compiler and companion files, assembly identities, informational versions and referenced assembly identities. Record exact paths relative to SDK, not machine-specific paths in source. Use explicit absolute paths derived from that SDK for the experiment, never PATH guesses or broad recursive assembly discovery. If compiler lives elsewhere, resolve using the installed SDK targets and document why. The experiment may use build-time explicit Reference/HintPath (copy-local if required) or an explicitly configured load context; use the least complicated route that executes the actual parser. No SDK installation, persistent environment changes or modifications to the SDK installation. Normal scratch restore is permitted. Set DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false in the process if using an isolated CLI home; do not alter user/machine environment or PATH.

**Parser strategy:** use the Microsoft compiler's configured component parser. First inspect API signatures on the actual assembly. Rolling source references (not a compiled seed): [RazorSyntaxTree](https://source.dot.net/Microsoft.CodeAnalysis.Razor.Compiler/Language/RazorSyntaxTree.cs.html), [RazorParserOptions](https://source.dot.net/Microsoft.CodeAnalysis.Razor.Compiler/Language/RazorParserOptions.cs.html), [RazorProjectEngine](https://source.dot.net/Microsoft.CodeAnalysis.Razor.Compiler/Language/RazorProjectEngine.cs.html), [SyntaxNode](https://source.dot.net/Microsoft.CodeAnalysis.Razor.Compiler/Language/Syntax/SyntaxNode.cs.html). Use RazorSourceDocument and RazorSyntaxTree.Parse with component file kind, applicable language version, real component directives and supported C# tokenizer/options; do not use bare default legacy options. Obtain directive descriptors/options from the compiler's configured component engine/registration features if possible (in-memory, no target MSBuild project). If an in-memory engine is needed to configure the parser, distinguish setup from parsing and avoid lowering/code generation as the source representation. Compare parser options and diagnostics against the compiler's component setup; absence of diagnostics alone is not evidence that directives were recognized. No target project load, TagHelper discovery, C# compilation, or SDK formatter subprocess in the actual parsing route. Component type binding and inherited import semantics are not being solved here.

**Traversal seed (illustrative, source-reviewed but not executed):** in current upstream source Root is non-public. SyntaxNode exposes Position, Width/Span, Kind, IsMissing, ContainsDiagnostics and ChildNodes()/ChildTokens(), and DescendantNodesAndTokens has an IEnumerable overload with a predicate; tokens may be distinct structs in some versions. Reflect once to resolve exact members against the actual loaded assembly; cache accessors. Use ordered children including tokens, not only ChildNodes. If reflection over a struct enumerable is awkward, use the enumerable overload or inspect the actual ChildSyntaxList indexer, count and node/token union. Do not assume upstream names/signatures are identical to the installed SDK. An adaptable starting point:

```csharp
// tree is the result of the configured component parser.
const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
object root = tree.GetType().GetProperty("Root", Flags)?.GetValue(tree)
    ?? throw new InvalidOperationException("Razor syntax root unavailable");
// Inspect the actual runtime type and member signatures, then bind accessors once.
// Walk source-order children/tokens; project only kind, start, length,
// missing/error flags, parent/child relation and original token text.
// Do not derive a second parser by scanning angle brackets or counting braces.
```

Project a small scratch representation (kind, UTF-16 start/length, parent index, child order, token/missing/diagnostic flags, original token text). Keep all reflection in one adapter; no string heuristics to classify source as markup versus C#. Unknown node kinds must remain observable. Verify root span covers original input; token/leaf coverage must account for every original UTF-16 code unit without gaps or overlaps, excluding zero-width/missing tokens from coverage. Compare compiler token text / full root text to original text independently of span slicing; if token/trivia API differs, report precise limitation, do not claim round-trip by concatenating arbitrary source slices. Verify hierarchy, deterministic order and spans; report diagnostics with locations. No source mutation. If API access is impossible or not maintainable, capture the failing call and exception; do not replace the grammar with handwritten scanning.

**Dependency comparison:** first prove SDK assembly + compatible SDK dependencies in isolation. Then create a separate scratch harness with the exact existing Workbench package reference versions (including real Roslyn Workspaces; exercise CSharpSyntaxTree.ParseText and an AdhocWorkspace in the same process before/after Razor parsing, not just load the DLL). Record actual loaded assembly identities/locations, build/run failures, and dependency conflict warnings. If SDK-only succeeds but the current graph fails, one bounded alternative using a consistent SDK-owned Roslyn set or isolated load context is permitted for evidence; no production Roslyn migration. Test crossing the adapter boundary using only ordinary values, not leaked private/Roslyn types. Prefer no new NuGet dependency if SDK route meets criteria. Only if SDK route is blocked, investigate a specifically verified compiler NuGet artifact (historical preview 10.0.0-preview.25277.114 is not assumed suitable); one bounded attempt is enough, document exact version/compatibility and compare. No public-feed publication, runtime assembly copying into actual Workbench deployment, new tool or dependency policy. Assess separately build-time bundling/copy-local versus resolving the already installed SDK at runtime, version matching, dependency closure and MIT license/redistribution evidence; no need to pack/install the Workbench for this experiment. Distinguish observations from recommendations.

## Scope and exclusions

In scope: read-only actual SDK inspection, disposable scratch probe and fixture assertions, dependency compatibility comparison, source/API access and distribution assessment, durable investigation report. No production source, test suite, solution, package/project references, build scripts, policies, command surface, skill, version, deployment, guide or other milestone changes. No formatting, extraction, organizer implementation, target project evaluation, render-semantic decisions, general parser framework or exhaustive compatibility matrix. No performance gate; optional single cheap elapsed observation only if useful, with workload/environment.

## Acceptance and material obligations

- **AC-01:** Identify the actual SDK Razor compiler artifact, assembly/dependency identities and reproducible acquisition route.
- **AC-02:** Execute a project-independent component-mode parser and full-fidelity traversal probe against the specified contrasting fixtures; retain independent assertions and actual outputs or concrete failure evidence.
- **AC-03:** Establish coexistence or a reproducible incompatibility with the current Workbench Roslyn dependency graph, and assess deployment/package implications without changing production dependencies.
- **DOC-01:** Retain reproducible scratch probe sources, fixture assertions, commands, results, limitations and a reasoned feasibility recommendation for M0044; complete ledger and milestone index.

## Execution obligation ledger

`.execution/M0045-razor-parser-feasibility.md`, seeded with the same four IDs. The investigation is complete when findings (positive or negative) are reproducible and material uncertainties explicit, not when a production approach has been selected.

## Validation

Run a single small scratch executable with actual compiler assembly, returning nonzero for failed assertions. Retain the exact source/harness project and inputs under `docs/research/experiments/M0045/` (outside product solution/test inputs; no binaries, obj/bin or absolute host paths); write results in `docs/research/M0045-razor-parser-feasibility.md`. Use a scratch copy to build/run these artifacts so generated files never enter the worktree. This is not a repository test run; use direct dotnet build/run on this disposable project only. Repository tests, if a genuine need emerges, use eng/autoformat/validate.ps1; no full aggregate, release or production validation is required for unchanged code.

### Independent fixtures and assertions

Use literal fixture strings/files with these inputs (whitespace and line endings may be chosen deliberately). Expected anchors are determined from the input literals, not inferred from parser output. For each well-formed fixture assert expected structural ancestry/role, exact source slice at each anchor, root/full token coverage and no unexpected parse errors (report any legitimate version-specific diagnostic explicitly). Dump kinds/spans and concise token text, not just a success boolean.

1. Mixed structure:
```razor
@using System.Collections.Generic
@typeparam TItem
@if (CanDisplay<TItem>())
{
    <DocumentEditor @key="item.Id" Item="item" OnChanged="@(() => Handle(item))" @attributes="attributes">
        <ChildContent><span>Hello @item.Name!</span></ChildContent>
    </DocumentEditor>
}
```
Assert @using and @typeparam are directive nodes (not implicit-expression markup); @if is a C# control-flow block containing the actual DocumentEditor start/end and ChildContent/span nesting; the generic angle brackets in CanDisplay<TItem>() are C# and not markup; attributes are separate and ordered including @attributes, event lambda is contained in its attribute, and text/implicit expression remain distinguishable. Semantic binding of component attributes is not required.
2. Protected text, transitions, comment and code boundaries:
```razor
@preservewhitespace true
<p>Hello <strong>@Name</strong>!  @@literal 😀</p>
<pre>first
  second</pre>
@* <NotMarkup /> *@
<!-- <AlsoNotMarkup /> -->
@code {
    private string Example = """<FakeTag /> } """;
    private string Other = "<FakeAgain />";
}
```
Assert preservewhitespace directive recognized; exact text whitespace, escaped transition and surrogate-pair UTF-16 offsets; pre content and comment boundaries visible; FakeTag/FakeAgain not markup nodes. Include CRLF variation of this same fixture, verify exact round-trip. Compiler handling of HTML comments may contain markup-like tokens: require classification as comment context, not ordinary rendered child element.
3. Malformed input: `<div>@(GetValue(</div>` (incomplete explicit expression), contrasted with a valid `<div>@(GetValue())</div>`. Also use `<DocumentEditor><span>` to observe missing closing structure. Assert that the incomplete expression produces a diagnostic or missing/invalid syntax distinct from the valid control, and that recovery preserves source coverage or explicitly reports any gap. Record the unmatched component/span behavior separately; do not assume every omitted HTML end tag is a syntax error. No source changes.
4. Same literal well-formed fixture parsed twice in fresh parser calls produces identical projected structure, diagnostics and source coverage. This is a cheap parser determinism check, not Autoformat convergence.

Run the dependency coexistence harness on the same mixed fixture, assert real Roslyn parsing and workspace operation plus the Razor assertions; record resolved versions, process exit and any load conflicts. If the required SDK artifact/API itself is absent/incompatible, retain attempted invocation, assembly metadata, exception/diagnostic and any remaining independent evidence; mark truly unexecuted assertions as not run. Do not fabricate a pass or broaden the experiment. Report which candidate meets each of: component mode, source fidelity, traversal usability, current dependency coexistence, and plausible deployment. Negative technical result may complete the research; unavailable environment preventing the investigation is BLOCKED.

**Execution feasibility:** documented Windows 11 / PowerShell / .NET 11 / Git executor and existing package restore, from AGENTS.md, docs/ENGINEERING.md and accepted M0040/M0042 evidence. Actual SDK selection and installed assembly layout are intentionally measured by this investigation; no installed artifact or parser API has been runtime-checked by planning. Use existing installed SDK only; if the checkout cannot resolve its existing SDK or normal restore is unavailable, report preflight blocker and retain available independent evidence; no persistent provisioning. A small console reflection probe with specific fixtures/independent oracles is within the expected executor's capability; the executor is not asked to choose the production parser or design layout policy. No registered planning extensions; no product CLI or release contract changes. No real consumer/project mutation.

## Documentation and other obligations

Report SDK path/version, actual file/assembly references, actual API signatures/access route, commands and exit codes, exact fixture assertion outcomes, concrete dependency resolution/conflicts, feasibility of packaging/distribution, limitations and recommendation in the named research note. Keep reproducible probe source/project/fixtures alongside it. Make findings non-authoritative; M0044 planning will select architecture and promote conclusions later. Update this milestone completion note, ledger and its entry in docs/MILESTONES.md; do not edit shared Razor research or M0044 from this branch. Planner reconciles independent M0043/M0044 index entries before integration. No merge or release authorization.

## Completion note

**Status:** COMPLETE as an investigation (negative findings are valid outcomes; no production approach selected).

Executed on `planning/M0045-razor-parser-feasibility` from accepted planning revision `ed10d4bfdc5268fbfe568fb05cc449e2502629f3`; no production source, dependency, solution, policy or release change.

- **AC-01 — met.** The SDK-shipped compiler is `Microsoft.CodeAnalysis.Razor.Compiler` 11.1.0.0 under `Sdks\Microsoft.NET.Sdk.Razor\source-generators` of SDK 11.0.100, with exact hashes and a dependency closure recorded. Acquisition route: the installed SDK. Details: [research note](../research/M0045-razor-parser-feasibility.md).
- **AC-02 — met on the fixtures.** Component-mode parsing runs through the compiler's configured engine (public `RazorProjectEngine.Create` plus private `ComputeParserOptions`). Full-fidelity traversal gives exact UTF-16 coverage, hierarchy, comment and code boundaries, the surrogate pair, and LF/CRLF round-trip. Malformed-input and determinism checks pass. Retained probe: 42 of 42 assertions passed. Reflection over internal and private members is required.
- **AC-03 — met with a constraint.** The Workbench's `Microsoft.CodeAnalysis*` 5.0.0 graph coexisted with the SDK compiler's Roslyn 5.12.0.0 in the tested isolated `AssemblyLoadContext`. Loading the compiler into the default context fails reproducibly with `FileNotFoundException` for `Microsoft.CodeAnalysis` 5.12.0.0. Workbench coexistence run: 45 of 45. Packaging and redistribution licensing remain open; no production dependency was changed.
- **DOC-01 — met.** Probe source, project, fixtures and a redacted reproduction runner are in `docs/research/experiments/M0045/`; findings and an M0044 recommendation are in `docs/research/M0045-razor-parser-feasibility.md`; the ledger and milestone index are updated.

Limitations and open items are listed in the research note: one SDK version on Windows, reflection against non-public members, `UseRoslynTokenizer` disabled, no MSBuild workspace exercised, and no license basis for redistributing the compiler or Roslyn 5.12 assets. The planner should reconcile the M0043/M0044 index entries on integration, as the milestone states.

Planner review and owner acceptance (2026-12-07): accepted all four obligations; normalized ledger statuses and clarified the limits of the isolation finding. No independent execution by planner, no production implementation, no release qualification. No further experiment required for this investigation. M0044 selects the production architecture.
