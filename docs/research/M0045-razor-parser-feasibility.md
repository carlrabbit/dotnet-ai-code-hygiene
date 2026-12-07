# M0045 Razor parser feasibility — research findings

**Status:** non-authoritative investigation evidence for M0044 planning. This note records observations and a feasibility recommendation; it does not select the production parser architecture, change production dependencies or authorize extraction, formatting rules or release work.
**Milestone:** `docs/milestones/M0045-razor-parser-feasibility.md` (branch `planning/M0045-razor-parser-feasibility`, PR #74).
**Artifacts:** `docs/research/experiments/M0045/` — probe source (`probe/src`), project (`probe/M0045.Probe.csproj`), fixtures (`probe/inputs`), runner (`run-m0045-probe.ps1`) and retained results (`results/`).

## Result summary

- The SDK-shipped Microsoft Razor compiler parses component-mode input through its own configured engine, and its full-fidelity syntax tree traverses with exact UTF-16 coverage on every well-formed fixture (SDK-only run: 42 of 42 assertions passed).
- In the Workbench's current Roslyn graph (`Microsoft.CodeAnalysis*` 5.0.0), the SDK compiler coexisted in the tested isolated load context. Loading it into the default context fails reproducibly (`FileNotFoundException` for `Microsoft.CodeAnalysis` 5.12.0.0). With isolation, the fixtures and the Roslyn checks pass in one process (45 of 45).
- Distribution is not established: the SDK's license is Microsoft Software License Terms and no MIT or redistribution evidence for these assemblies was obtained.

## Environment (observed)

- Windows 10.0.26300 (Windows 11 Pro), PowerShell 7.
- `dotnet --version` in the checkout: `11.0.100`. Installed SDKs include `11.0.100` and `11.0.100-rc.3.26522.148`. The checkout's `global.json` pins `11.0.100-rc.1.26425.128` with `latestFeature` roll-forward and `allowPrerelease`; that rc.1 build is not installed, and roll-forward selected `11.0.100`.
- Evaluated `MSBuildSDKsPath` = `<SDK_ROOT>\Sdks`, with `<SDK_ROOT>` the `sdk\11.0.100` folder under the dotnet install (paths are redacted in retained results).
- Runtime: `Microsoft.NETCore.App` 11.0.0.

## AC-01 — Compiler artifact identity and acquisition

Observed under `<SDK_ROOT>`:

| Assembly (path relative to `<SDK_ROOT>`) | Assembly identity | File version | SHA-256 |
|---|---|---|---|
| `Sdks\Microsoft.NET.Sdk.Razor\source-generators\Microsoft.CodeAnalysis.Razor.Compiler.dll` | `Microsoft.CodeAnalysis.Razor.Compiler` 11.1.0.0 | 11.100.26.53018 (product `11.1.0-preview.26529.118`) | `8D1A2718ED2403A5D3E9DB3095350B3323D6E0EA8D28E661248CD24E2555F5EE` |
| `Sdks\Microsoft.NET.Sdk.Razor\source-generators\Microsoft.AspNetCore.Razor.Utilities.Shared.dll` | `Microsoft.AspNetCore.Razor.Utilities.Shared` 11.1.0.0 | 11.100.26.53018 | `299D914ADBCC34AC1931374830F94A7B405FC7D675436A99628883EBC2D3DBBA` |
| `Sdks\Microsoft.NET.Sdk.Razor\tools\Microsoft.CodeAnalysis.Razor.Compiler.dll` | same as above | same | identical hash (tool copy) |
| `Roslyn\bincore\Microsoft.CodeAnalysis.dll`, `Microsoft.CodeAnalysis.CSharp.dll` | 5.12.0.0 (token `31bf3856ad364e35`) | — | not hashed |
| `Sdks\Microsoft.NET.Sdk.Razor\tools\rzc.dll` | `rzc` 11.0.100.0 | 11.1.26.53018 | `507996867CA9E85F22D5F4E5247C1A9DA98B69FCE7E721A998C1F3B7C599E9BF` |
| `Sdks\Microsoft.NET.Sdk.Razor\tools\Microsoft.Css.Parser.dll` | `Microsoft.Css.Parser` 1.0.0.0 | 1.0.0-20230414.1 | tools only; not loaded |

- The SDK targets resolve analyzers from `$(RazorSdkDirectoryRoot)\source-generators\` (`Microsoft.NET.Sdk.Razor.SourceGenerators.targets`), which is the compiler used here.
- The compiler's own `deps.json` lists no Roslyn package. Its closure is `System.Collections.Immutable` 10.0.10, `System.Reflection.Metadata` 10.0.10, `System.Memory` 4.6.3, `System.Buffers` 4.6.1, `System.Numerics.Vectors` 4.6.1, `System.Runtime.CompilerServices.Unsafe` 6.1.2, `System.Text.Encoding.CodePages` 8.0.0 and `System.Threading.Tasks.Extensions` 4.6.3. Roslyn is supplied at run time: `rzc` is compiled against `Microsoft.CodeAnalysis.CSharp` 5.12.0-1.26529.118.
- Acquisition route used: the already installed SDK (no download, no install, no persistent change). A separately packaged NuGet compiler was not attempted because the SDK route was not blocked (see AC-03 and the milestone's conditional).
- Namespace observation: the public API is under `Microsoft.AspNetCore.Razor.Language`, not the `Microsoft.CodeAnalysis.Razor` names used in the milestone's upstream reference links.

## AC-02 — Parser access, component mode and traversal

### Public and non-public API used

Public (observed signatures): `RazorSyntaxTree.Parse(RazorSourceDocument, RazorParserOptions, CancellationToken)`; `RazorSyntaxTree.Diagnostics` and `.Options`; `RazorSourceDocument.Create(string, string)`; `RazorParserOptions.Create(RazorLanguageVersion, RazorFileKind, Action<Builder>)`; `RazorProjectEngine.Create(RazorConfiguration, RazorProjectFileSystem)`; `RazorProjectFileSystem.Create(string)`; `RazorConfiguration.Default` (LanguageVersion 11.0, `UseRoslynTokenizer = False`); `RazorFileKind.Component`.

Non-public, reached through reflection in one adapter (`probe/src/Host.cs`):
- `RazorProjectEngine.ComputeParserOptions(RazorFileKind, Action<Builder>)` (private). This is the configured route: it yields the component options with the engine's directive set. Called with a null configure action.
- `RazorSyntaxTree.Root` (private property).
- `Syntax.SyntaxNode`, `Syntax.SyntaxToken` and `Syntax.SyntaxNodeOrToken` (internal types). Members used: `Kind`, `Position`, `Width`, `IsMissing`, `ContainsDiagnostics`, `ChildNodesAndTokens()`, `AsNode()`, `AsToken()`, `ToString()`.

No compiler or Roslyn object crosses the adapter boundary; the probe receives strings, ints, bools and the projection records only.

### Component mode

The configured engine's component options (file kind `Component`, language version 11.0) recognize these directives: `functions`, `implements`, `inherits`, `namespace`, `attribute`, `code`, `inject`, `layout`, `page`, `typeparam`, `preservewhitespace`, `rendermode`. Recognition is also observed in the tree: `@typeparam` and `@preservewhitespace` are `RazorDirective` nodes.

Control (observation, not an assertion): the same `@typeparam TItem` under `Legacy` file kind is a `CSharpImplicitExpression`, with zero diagnostics. Component file kind therefore changes the syntax, so the probe's directive-kind assertions are meaningful.

### Fixture assertions (independent oracle)

Anchors are literals from each fixture, matched once (`Checks.IndexOnce`); expected spans are not taken from parser output. Retained dumps: `results/sdk/*.tree.txt`.

| Fixture | Assertion | Result |
|---|---|---|
| F1 mixed | root span equals input (278 units); exact token coverage; children contiguous | pass |
| F1 | zero diagnostics | pass |
| F1 | `@using System.Collections.Generic` is `RazorUsingDirective` (no implicit markup in chain) | pass |
| F1 | `@typeparam TItem` is `RazorDirective[34,51)` | pass |
| F1 | `@if` block is `CSharpCodeBlock`; statement literal starts `if (CanDisplay<TItem>())` | pass |
| F1 | `<` and `>` in `CanDisplay<TItem>` are `LessThan`/`GreaterThan` with no markup in chain | pass |
| F1 | `DocumentEditor` start tag and element spans exact | pass |
| F1 | four attributes ordered: `@key`, `Item`, `OnChanged`, `@attributes`, text exact | pass |
| F1 | event lambda `() => Handle(item)` is `CSharpExpressionLiteral` inside `OnChanged` | pass |
| F1 | `<ChildContent>` nested inside the `DocumentEditor` element | pass |
| F1 | `@item.Name` is `CSharpImplicitExpression`; `Hello ` is `MarkupTextLiteral` | pass |
| F2 LF and CRLF | root text equals input; root span equals input (254 / 264 units) | pass both |
| F2 | `@preservewhitespace true` is a directive node | pass both |
| F2 | `<p>…</p>` element span exact, text including `  @@literal 😀` preserved | pass both |
| F2 | `@@` escape is `MarkupEphemeralTextLiteral` (no C# node in chain) | pass both |
| F2 | surrogate pair `😀` is one token of width 2 (UTF-16) | pass both |
| F2 | `<pre>` element exact, no inner element tags; newline in literal text | pass both |
| F2 | `<!-- <AlsoNotMarkup /> -->` is `MarkupCommentBlock`; no element in chain | pass both |
| F2 | `@* <NotMarkup /> *@` is `RazorComment`; no element in chain | pass both |
| F2 | `@code` is `CSharpCodeBlock` through the final brace; the `}` inside the raw string does not close it | pass both |
| F2 | `<FakeTag />` and `<FakeAgain />` in code are C# (`StringLiteral`), not markup | pass both |
| F3 valid control `<div>@(GetValue())</div>` | zero diagnostics, zero missing tokens, exact coverage | pass |
| F3 malformed `<div>@(GetValue(</div>` | one diagnostic at offset 6 ("missing a closing `)`") and 8 missing tokens; coverage exact | pass |
| F3 unclosed `<DocumentEditor><span>` | start tag kept; no end tags; coverage exact; **no diagnostic** | pass (observed) |
| F4 | two fresh parses of F1 give identical projections (189 nodes) and diagnostics | pass |

Observations for M0044 planning:
- An omitted HTML end tag is not diagnosed by this compiler. Downstream logic cannot assume a diagnostic for unclosed component structure.
- Zero-width `Marker` and `Transition` tokens exist. Coverage is computed over non-zero-width, non-missing tokens only.
- Child order from `ChildNodesAndTokens()` is source order and includes tokens. The hierarchy check (children contiguous and covering the parent) holds for every node in every fixture.
- Correction disclosed: the first probe build asserted the razor comment as `RazorCommentBlock`. That was a guessed kind name; the compiler's node is `RazorComment` with a `RazorCommentLiteral` child. The corrected assertion keeps the same semantic check (comment context, no element in chain) and is the one retained.

## AC-03 — Coexistence with the Workbench Roslyn graph and deployment

Workbench graph (probe built with the Core project's exact references: `Microsoft.CodeAnalysis.CSharp.Workspaces` 5.0.0, `Microsoft.CodeAnalysis.Workspaces.MSBuild` 5.0.0, `Microsoft.Build.Locator` 1.7.8). Observed default context before the Razor step: `Microsoft.CodeAnalysis` 5.0.0.0, `Microsoft.CodeAnalysis.CSharp` 5.0.0.0, `Microsoft.CodeAnalysis.CSharp.Workspaces`, `Microsoft.CodeAnalysis.Workspaces` 5.0.0.0.

| Route | Outcome |
|---|---|
| A. SDK compiler in an isolated `AssemblyLoadContext`; SDK Roslyn 5.12.0.0 loaded only there; default context keeps 5.0.0.0 | **Pass.** Fixtures pass (45 of 45 with Roslyn checks). `CSharpSyntaxTree.ParseText` (16 tokens) and `AdhocWorkspace` document root (`CompilationUnit`) pass before and after Razor parsing. Both versions loaded in one process: `defaultContext=5.0.0.0 isolatedSdkContext=5.12.0.0`. |
| B. SDK compiler loaded into the default context beside 5.0.0 | **Fails reproducibly.** `ReflectionTypeLoadException` with loader exceptions `FileNotFoundException: Could not load file or assembly 'Microsoft.CodeAnalysis, Version=5.12.0.0'` and the same for `Microsoft.CodeAnalysis.CSharp`. Retained in `results/naive/results.txt`. |
| C. Separately acquired compiler NuGet package | Not attempted: route A is not blocked, so the milestone's conditional does not apply. |

Important caveat: `Microsoft.Build.Locator` and `Microsoft.CodeAnalysis.Workspaces.MSBuild` were referenced at the exact Workbench versions but not exercised. Only `AdhocWorkspace` was exercised. No MSBuild workspace was loaded.

### Deployment and packaging implications (assessment, not verified in a shipped build)

- **Runtime resolution of the installed SDK.** The compiler and Roslyn 5.12 would be resolved from the installed SDK at run time, through an explicit path derived from `MSBuildSDKsPath`. This requires an SDK of the same family present wherever the Workbench runs, and it ties the Workbench to that SDK's compiler and Roslyn versions. Isolation was required for the tested 5.0.0/5.12.0 combination; other version combinations were not tested.
- **Bundling.** Copying the compiler and Roslyn 5.12 closure into a Workbench deployment would require isolation for the tested dependency combination, plus a second Roslyn version shipped beside 5.0.0. The redistribution basis is not established (see below).
- **Licensing.** The installed SDK ships under `LICENSE.txt` ("Microsoft Software License Terms"). `ThirdPartyNotices.txt` lists no Razor or Roslyn assembly, only an unrelated analyzer notice. No MIT or redistribution evidence for these assemblies was obtained, so this is an open item rather than a finding.
- No production dependency, package reference, solution file or deployment was changed.

## Candidate evaluation against the milestone criteria

| Criterion | A. SDK compiler, isolated context, reflection adapter | B. SDK compiler in default context | C. Separate NuGet compiler |
|---|---|---|---|
| Component mode | Met (component file kind, directive set, directive nodes) | Not evaluable (cannot load) | Not tested |
| Source fidelity | Met on all fixtures, LF and CRLF | Not evaluable | Not tested |
| Traversal usability | Usable; depends on reflection over internal/private members | Not evaluable | Not tested |
| Current dependency coexistence | Met (both Roslyn versions in one process) | Not met (reproducible failure) | Not tested |
| Plausible deployment | Open: installed-SDK dependence or bundling; license unverified | Not viable as-is | Not tested |

## Limitations

- One SDK (11.0.100), one OS (Windows), one parser option set (`UseRoslynTokenizer = False`). Not a grammar conformance suite: six fixture inputs with literal oracles.
- The adapter depends on non-public members (`Root`, `ComputeParserOptions`, internal `SyntaxNode`/`SyntaxToken`). Changes in the 11.1 preview compiler could break it without a public-API signal.
- The compiler's parser options include `CSharpParseOptions` from Roslyn 5.12. Even with isolation, Roslyn types cannot cross the adapter boundary, so the Workbench cannot consume compiler types directly.
- No performance measurement was taken (not required by the milestone).
- Fixture line endings are derived at run time from one LF source (Git `core.autocrlf=true` on this machine would otherwise rewrite committed CRLF). The CRLF variant is therefore generated, not committed.
- The Workbench-side `Microsoft.Build` packages were referenced but not exercised.

## Recommendation for M0044 planning (non-binding)

1. On this evidence the SDK-shipped compiler is a feasible candidate for component-mode syntax input with full-fidelity traversal. It is not yet a selected architecture.
2. The only tested route that coexists with the current Workbench Roslyn graph is an isolated load context with a single reflection adapter. Loading the compiler into the default context is not viable.
3. Before M0044 relies on this route, planning should decide: (a) whether runtime dependence on an installed SDK is acceptable, or whether bundling is required; (b) the redistribution license for the compiler and Roslyn 5.12 assets if bundling; (c) the acceptable maintenance risk of reflection over private and internal members, possibly pinned per SDK version; (d) whether `UseRoslynTokenizer` or a different parser option set changes results.
4. In the observed signatures, the public surface offers no component-mode syntax-tree traversal without private or internal access. That gap should be weighed against the candidates above in planning, not resolved here.

## Planner acceptance (2026-12-07)

Owner accepted completion after independent source and retained-evidence review of `21cccd0d19fddda673b3fdcd04460422f30757b6`. Reviewed the probe, fixtures, runner, tree dumps, positive assertion logs (42 and 45 passes), and same-context failure log; planner did not rerun .NET. The findings establish feasibility on the tested SDK and dependency combination, not universal necessity of isolation, a public API contract, or production performance. The prototype resolves members repeatedly, creates an engine per parse and stores subtree text at every node. It is not production-ready or a production seed to copy verbatim; cached accessors, reusable parser configuration and compact source spans should be considered in M0044. Runner writes retained evidence in the repository; the scratch build itself is outside it. Licensing, installed SDK version support, tokenizer variants and MSBuild integration remain open as applicable. No further experiment required for acceptance.

## Reproduction

```powershell
pwsh -NoProfile -File docs/research/experiments/M0045/run-m0045-probe.ps1
```

The runner copies `probe/` to a scratch directory outside the repository, builds the SDK-only and Workbench-graph variants, runs the fixture suite, the Workbench coexistence checks and the naive control, and rewrites `results/`. The last run reported SDK-only 42/0, Workbench 45/0, and the naive control as observation only (exit 0 in all three).
