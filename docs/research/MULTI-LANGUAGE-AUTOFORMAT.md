# Multi-language Autoformat and Blazor component normalization

Date: 2026-12-05. Provenance: project discussion following first use of Autoformat in a Blazor/TypeScript project using Bun and Biome. Research, not implementation authority.

## Accepted direction
- Integrate Biome into Autoformat; Bun is the project's JS toolchain. Develop our own Razor normalization capability rather than depend on the quality of dotnet-format Razor layout alone. Existing formatter implementations are candidates for reuse or architectural reference.
- Mandatory separation of component markup, C# implementation, CSS and browser-side code into separate files, where present. Canonical example: DocumentEditor.razor, DocumentEditor.razor.cs, DocumentEditor.razor.css, DocumentEditor.razor.ts (or .js). TS must be emitted as browser-loadable JS by the project build; do not assume Bun automatically handles static web asset publication.
- Retain Roslyn; alternative C# parsers are out of scope. Optimize analysis scope and orchestration instead.
- Remove unused-import detection/removal from Autoformat: observed unreliability, expense and low value, particularly with global usings. The proposed Biome defaults should likewise omit unused-import removal. User also approved dropping IDE0004 (unnecessary casts). This does not imply removal of sorting or a decision to automatically promote imports to global usings.
- Opinionated predictable output for agents; prefer native tooling over duplicating mature language processing. User reports earlier dotnet-format Razor support was mediocre; current pinned SDK capability and layout quality remain unverified.

## Biome candidate integration
One Autoformat command, language-specific pipelines; direct source modification, batched invocation per configuration root, native biome.json policy, shared execution metrics and diagnostic reporting. Evaluate project-local Biome through Bun: bun run biome format --write ., lint --write ., check --write ., and check --write --unsafe . (commands are candidates, not a finalized execution contract). Choose unsafe fixes by rule, not indiscriminately. Cover TS/TSX, JS/JSX, JSON/JSONC, CSS including razor.css; HTML support subject to version verification; no Razor parsing by Biome. Type checking remains separate. Candidate rules: useConst, noExplicitAny, noUnusedVariables, useImportType, useOptionalChain, useAsConstAssertion, noInferrableTypes, noUndeclaredDependencies, noPrivateImports. Verify rule names, fix availability and version. GritQL plugins may support custom structural restrictions on DOM access, global state, interop and module boundaries; not a first-slice requirement.

## Preliminary Razor rule portfolio
IDs illustrative only. Examples express desired patterns, not verified equivalent rewrites.

| ID | Candidate | Example / boundary | Initial treatment |
|---|---|---|---|
| RZ001 | Extract component code | @code { private int count; ... } -> matching namespace and partial class in .razor.cs; preserve directives, generics, inheritance and existing partial members | Automatic where equivalent |
| RZ002 | Extract injection | @inject NavigationManager Navigation -> [Inject] private NavigationManager Navigation { get; set; } = null!; preserve visibility and injection semantics | Conditional fix |
| RZ003 | Extract inline styles | style="display: flex; gap: 8px;" -> class="editor-toolbar" and isolated CSS | Conditional; specificity, cascade, component vs HTML attributes, dynamic styles |
| RZ004 | Extract complex inline handlers | @onclick="async () => { ... }" -> @onclick="HandleSaveAsync"; simple argument-binding lambdas may remain | Conditional; captures and event types |
| RZ005 | Native binding | value + oninput assignment handler -> @bind and @bind:event="oninput" | Conditional |
| RZ006 | Binding side effects | assign then await SearchAsync -> @bind:after="SearchAsync" | Conditional |
| RZ007 | Controlled binding | manual input truncation -> @bind:get and @bind:set | Conditional; behavior may deliberately change |
| RZ008 | Typed callbacks | Func<DocumentId, Task> or untyped EventCallback -> EventCallback<DocumentId> where payload justified | Contract-changing; agent repair |
| RZ009 | Component binding | SelectedDocument + SelectedDocumentChanged assignment -> @bind-SelectedDocument | Conditional |
| RZ010 | Stable keys | foreach component -> @key="document.Id" when stable unique identity proven | Diagnostic; never invent identity |
| RZ011 | Redundant rendering | remove terminal StateHasChanged in framework-dispatched event handler | Conditional; preserve external/intermediate renders |
| RZ012 | Parameter ownership | direct IsExpanded mutation -> IsExpandedChanged.InvokeAsync for parent-owned state | Diagnostic; ownership decision required |
| RZ013 | Parameter accessors | setter with Recalculate -> auto-property and OnParametersSet | Conditional; lifecycle frequency/change detection differ |
| RZ014 | Async void | Blazor async void event handler -> async Task | Conditional; distinguish ordinary .NET event contracts |
| RZ015 | JS modules | window.documentEditor.initialize -> exported module function; import in appropriate interactive lifecycle and dispose | Conditional; module path, asset build, prerender/disposal |
| Additional | Extract inline scripts | Separate .razor.ts/.js, explicit module imports | Conditional |
| Additional | Layout | indentation, attribute wrapping/ordering, directives, expression style, blank lines | Automatic with order-sensitive exclusions (e.g. splatting) |
| Additional | Required parameters | EditorRequired where appropriate | Diagnostic |
| Additional | Lifecycle, disposal, cancellation | incorrect lifecycle use, missing cleanup, outstanding async work | Diagnostic |
| Additional | DOM ownership | JS must not mutate Blazor-owned DOM without appropriate boundary | Diagnostic |
| Additional | Render purity and UI state | side effects in rendering, ambiguous state ownership | Diagnostic |

Markup should contain declarative rendering and binding, not substantial implementation. Example: multiline DocumentEditor with @key, Document, IsReadOnly, OnChanged attributes and nested ChildContent. Exact wrapping policy remains open. Static CSS extraction is not inherently equivalent due to isolation and specificity. Build failures can be repaired by agents under existing modernization philosophy, but silent runtime changes need explicit treatment; diagnostics requiring contextual decisions may belong in Autoreview.

## Open engineering questions
- Inspect RazorStyle (PinguApps.RazorStyle.Cli), BlazorLore.Format.Cli, Microsoft Razor formatter/language server and compiler implementation; compare layout algorithms, syntax tree accessibility, licenses, and dependencies. Prefer reuse of parsers, not handwritten Razor grammar unless evidence warrants it.
- Compare SDK Razor formatting on pinned SDK with real components; do not assume README capability proves quality.
- Investigate syntax-only vs semantic processing, Biome's lossless syntax tree and batched analysis, and opportunities to avoid MSBuild/workspace overhead in C# Autoformat. Roslyn is retained; no alternative-parser investigation.
- Candidate sequencing: audit and simplify C# pipeline first; Biome integration; Razor layout and extraction experiment; canonical layout prototype; framework modernization; correctness diagnostics. Independent work may overlap. No milestone or implementation authorization here.

## Starting references
- https://biomejs.dev/
- https://biomejs.dev/reference/cli/
- https://biomejs.dev/linter/plugins/
- https://github.com/dotnet/sdk/blob/main/src/Dotnet.Format/dotnet-format/README.md
- https://www.nuget.org/packages/PinguApps.RazorStyle.Cli/
- https://www.nuget.org/packages/BlazorLore.Format.Cli/
- https://learn.microsoft.com/aspnet/core/blazor/components/data-binding
- https://learn.microsoft.com/aspnet/core/blazor/components/overwriting-parameters

## Follow-up architecture research and decisions (2026-12-05)

Biome and Roslyn both use lossless red-green syntax representations. Biome separates syntax rules from local binding and project-domain analysis; its formatter uses a layout intermediate representation and printer. The lesson is to minimize information requirements per rule, not replace Roslyn. Demand-driven memoization and invalidation are useful concepts, but a persistent server or incremental computation framework is not proposed now. See https://biomejs.dev/internals/architecture/ and https://github.com/biomejs/biome.

RazorStyle's actual MIT-licensed core (https://github.com/PinguApps/RazorStyle/tree/main/src/PinguApps.RazorStyle.Core) uses a character scanner, lightweight tag/attribute spans and Roslyn ParseTokens for embedded expression boundaries; its FixText API applies ordered source replacements and reconstructs the document per rule. It avoids full project loading for markup rules but manually handles language boundaries, so full grammar coverage is unproven. Study its scanner, AttributeOrderRule, AttributeWrappingFixer, ChildContentLineRule and splatting-order safeguards; do not assume its policy or parser is sufficient. Microsoft SDK RazorFormatter uses project-backed snapshots and Razor/CSharp formatting passes; observed source entry point processes documents sequentially and supplies no external HTML formatting changes (https://source.dot.net/Microsoft.CodeAnalysis.Razor.DotNetFormat/RazorFormatter.cs.html). CSharpier (https://github.com/belav/csharpier) is a useful Roslyn-plus-printer reference. BlazorLore source was not verified. These are source/documentation observations, not measured comparisons.

### Proposed architecture, pending audit and milestone

- Classify each rule by minimum information: text, syntax, semantic compilation, or SDK delegation (SDK is an execution mechanism, not inherently a semantic requirement).
- Prefer standalone Roslyn syntax parsing and file-local transformations; share trees per snapshot, batch compatible edits, explicitly invalidate changed snapshots, order dependent passes, parallelize independent work. Escalate to semantic information only when necessary. Syntax fast paths may be appropriate, but must preserve policy and eligibility (e.g. var with object creation vs method invocation).
- Remove unused-import machinery. Source audit corrected the earlier build assumption: current Autoformat has no explicit runtime build; it performs explicit restore, design-time project acquisition and SDK formatting. Preserve import sorting/grouping where applicable; global-usings promotion remains a separate proposal.
- Consider a canonical layout IR/printer shared by C# and Razor only after a bounded prototype. Do not mandate a generic plugin framework, alternative C# parser, persistent analysis service or new incremental computation framework.
- Use existing execution metrics to isolate discovery, syntax parsing, rule evaluation, transformations, project loading, semantic queries, SDK calls and total time; count parses, tree reconstructions and project loads where useful. No performance claims without measurements.
- First audit actual current source and rule inventory; plan a concrete simplification milestone, then Biome and Razor foundations. No implementation authority conferred by this research.

## Source audit and settled next milestone (2026-12-05)

Audit baseline 38ed029: AutoformatPolicy has eight SDK diagnostics; IDE0004 and IDE0005 removed by decision, six retained (IDE0011, IDE0036, IDE0040, IDE0090, IDE0034, IDE0037). CSharpCanonicalizer has nine syntax modernization families and four readability families; two rewriter visits and separate parse for comment capture/layout/restoration. CSharpLayoutEngine already has Planner/Walker/BoundaryPass; evolve, do not replace. RewriteEngine runs full-repository effective policy validation before assignment, defeating nearest-project fast path; local loops sequential, initial modernization uses project parse options while layout/comment operations default. M0037 historical redesign measured 89.7 s YADG and 134.3 s Workbench (single observations, not current corrected revision); project acquisition 19.3 and 13.3 s respectively, Workbench four batches/eight formatter processes/four restores. No evidence that Roslyn parsing itself is bottleneck.

M0037's conclusion that style and whitespace cannot run together was incorrect: root dotnet format (without subcommand) enables whitespace, style and analyzer formatting, with diagnostic filter. See https://learn.microsoft.com/dotnet/core/tools/dotnet-format and SDK CodeFormatter source https://github.com/dotnet/sdk/tree/main/src/Dotnet.Format. Root order differs (whitespace before style); no requirement for old byte-equivalence. Use one combined invocation per necessary workspace, preserve explicit restore and existing solution coverage, validate diagnostic isolation and fixed point during implementation. No preliminary investigation milestone, no custom replacements or in-process formatter now. See M0040 ready contract for selected-target policy validation, document context and bounded parallelism. Historical M0037 evidence remains intact.

### 2026-12-06 — Idempotence reassessment

M0040 measurements exposed repeat-run changes in both baseline and candidate: YADG 29 files each; Workbench 36 baseline and 45 candidate of 126 selected. Custom rewrites may be reformatted on another pass; this is a plausible explanation, not an isolated root cause. The owner explicitly deprioritized whole-pipeline idempotence for the current agent workflow. Determinism for identical input and actual rule execution remain required. See M0040 A1 and PROJECT-GUIDANCE for binding policy; no convergence milestone or extra passes planned.

### 2026-12-06 — Biome first-slice policy settled

User approved project-local Bun-managed Biome, no Workbench distribution. Vendor documentation at 2.6.10 includes Markdown and YAML, embedded Markdown formatting and per-rule fix classification overrides. Choose explicit safe/unsafe modernization allowlist, native formatter only for non-JS/TS, no project/type domains. Actual native configuration schema and extension support must be verified by the bounded disposable fixture in M0042; earlier candidates and safe/unsafe labels are preliminary and superseded by the ready milestone. Defer interface/type conversion, type-aware nullish coalescing, unused imports/variables, redundant assertions and Razor. No automatic package installation or extra SDK pass. See M0042.
### 2026-12-06 — M0042 A1 readiness review

Published Biome 2.6.10 schema and vendor docs confirm per-rule fix overrides, presets none, Markdown embed preservation, YAML/SCSS formatting, experimental HTML opt-in and direct Windows platform-package executable. Rule groups corrected in planner seed. See M0042 A1; the actual native executable/schema has not been run/validated in planner environment. Native-only local executable, explicit mixed-selection decision table and concrete coordinator/pipeline boundary supersede initial exploratory alternatives. No distribution or runtime Bun fallback.
