# Autoformat Canonicalization

## Commands and ownership

`dotnet autoformat` is an independent source canonicalizer. `init` establishes or validates Autoformat's fixed mechanical `.editorconfig` block. It does not read Hygiene profiles, review state, approvals or audit state. The fixed block now includes `csharp_preserve_single_line_statements = false`, `csharp_preserve_single_line_blocks = false` and `csharp_new_line_before_members_in_anonymous_types = true`. `init` upgrades only the exact previous managed block by adding those keys inside it, leaves the exact current block as a no-op, and rejects any other managed block shape with a specific diagnostic rather than guessing. Every creation, upgrade or validation validates the prospective content against applicable effective settings, including nested and later overrides, before it publishes a changed file, and performs one project-aware evaluation per `init`. A mandatory effective setting that is missing from the applicable configuration is as fatal as a conflicting one: an applicable `root = true` boundary that stops inheritance of the managed root policy is rejected, and no policy bytes are written. `format` and `normalize` require the complete current policy and never upgrade it implicitly. Reports list the actual phases: `format` runs `sdk-whitespace`; `normalize` runs `csharp-canonicalization`, `sdk-style`, `sdk-whitespace` and `final-csharp-layout`, in both text and JSON output. Transitional `dotnet hygiene` delegates formatting to the same engine and retains its semantic-review/lifecycle host.

`format` runs SDK whitespace formatting only. The default command and `normalize` apply source modernizations only (`csharp-canonicalization`, with no readability layout), run approved SDK style diagnostics in covering solution/project batches, run SDK whitespace formatting in the same batches, then run the single final readability layout (`final-csharp-layout`) once per eligible file, followed by retained-comment stabilization. SDK formatting uses the SDK's normal implicit dependency restore by default; explicit `--no-restore` skips that restore for the style and whitespace phases. Explicit paths select supported SDK-project C# source; no arguments retain full-repository selection. Every `format` and `normalize` invocation mutates selected files directly. Formatter `--check` and `--changed` are unsupported: Autoformat owns a clean-checkpoint mutator, while `dotnet hygiene check --changed` remains a separate read-only semantic review command. There is no check-only formatter because a simulated pipeline duplicates SDK/project/workspace execution and can drift from the actual write path. For nonmutating CI verification, run the mutator in a disposable clean checkout and inspect its Git diff; an agent can review the resulting diff before accepting changes.

Mutating runs require a clean Git worktree/index and known `HEAD`; the engine records and verifies `HEAD` and the index. It never builds or tests the target project, checks semantic equivalence, commits, pushes, resets or rolls back. A failure leaves partial edits inspectable for the implementing agent to repair.

## Canonicalization portfolio

`normalize` applies these fixed, non-configurable canonicalization IDs:

| ID | Default transformation |
|---|---|
| `modernization.var-style` | Prefer an explicit type when syntax gives a direct type; leave `var` for anonymous/unknown cases. A potentially reference-valued initializer (object creation, array, collection expression or string literal) keeps `var` when the local may later be reassigned, written through `ref`/`out`, or captured and assigned inside a lambda or local function in its scope. Element and member writes do not reassign the local and do not block conversion; a redeclared name in scope is uncertain and keeps `var`. Top-level statements (global statements) use the whole compilation unit as their scope, so a reassignment anywhere in the top-level code is detected. Numeric and boolean literals convert even when the local is later assigned. |
| `modernization.expression-body` | Convert single-expression methods and getter-only properties to expression bodies. |
| `modernization.collection-expression` | Convert array and `List<T>` initializers to C# 12 collection expressions only when a recognized explicit variable, property or return type supplies a supported array, list or collection-interface target. Preserve creation syntax in untargeted contexts such as `foreach` sources and invocation arguments. Eligible interface targets may change the concrete runtime collection implementation. |
| `modernization.primary-constructor` | Convert a single explicitly public constructor that only copies parameters into fields on eligible classes/structs. |
| `modernization.switch-expression` | Convert simple return-valued or same-target assignment switches with constant labels and a default arm. |
| `modernization.conditional` | Convert simple return and assignment `if/else` forms, including single-statement blocks. |
| `modernization.object-initializer` | Merge a local construction and its following simple member assignment when comments and invocation side effects are absent. |
| `modernization.readonly-field` | Mark fields readonly when every recognized assignment is constructor-owned. |
| `modernization.inline-declaration` | Inline an uninitialized local into the next eligible `out` argument, retaining subsequent variable uses in scope. |

The canonicalizer is syntax-directed and uses the SDK project's parse options. It does not load a semantic model or require successful compilation. When `var` is replaced for an explicit array creation, the declared type preserves each rank and jagged level while omitting dimension expressions; uncertain forms retain `var`. It skips source-comment/directive-bearing constructs when a rewrite would lose trivia. Collection-expression conversions require a recognized direct target from an explicit variable/property declaration or method/local-function return type. Supported targets are rank-one arrays, `List<T>`, and the standard generic collection interfaces; no target is inferred from `foreach`, invocation arguments, or general assignment expressions. This conservative syntax boundary prevents invalid untargeted collection expressions while retaining known typed conversions. Target-typed `new()` with an initializer converts only when its direct declared target is syntactically `List<T>`; arbitrary DTO/object initializers remain object initializers. Array conversions require rank-one array levels and flat array-initializer entries. List conversions require a flat collection initializer; object/member assignments and nested brace initializers are left unchanged. Unsupported patterns remain unchanged; reports include invalid retain annotations and remaining lines over the long-line target.

Primary-constructor conversion skips constructors whose accessibility is not explicitly public, or which have attributes, comments, directives, constructor initializers, or other syntax outside the direct field-assignment shape. This avoids changing restricted construction to public construction. Type-level `autoformat:retain modernization.primary-constructor` annotations suppress only that type's conversion.

## Source-local retain annotations

Put an annotation in leading trivia immediately above the single construct to retain:

```csharp
// autoformat:retain modernization.collection-expression -- Interop API requires a concrete List<T>.
IReadOnlyList<int> values = new List<int> { 1, 2 };
```

The annotation must have the form `// autoformat:retain <rule-id> -- <non-empty justification>`. It exempts the directly annotated statement/declaration from that rule; expression rewrites resolve the annotation through their owning statement/declaration. `readability.comments` applies to the annotated declaration's comment and whitespace normalization. Other canonicalizations still run. Unknown, malformed or unjustified annotations are reported. Annotations stay in the source. Autoformat does not treat old `hygiene:retain` annotations as exemptions.

## Layout and whitespace

`normalize` runs exactly one final, layout-only syntax pass after SDK style and whitespace. It is the only custom readability layout in the pipeline: no preliminary full layout runs before the SDK phases, so SDK input is the modernized source alone (M0034 A3). That pass owns the physical line breaks and indentation of the boundaries it introduces or canonicalizes, and nothing else: argument, parameter, element and initializer lists; anonymous object members; conditional and logical continuations; expression-bodied and block bodies of lambdas, `catch` and `finally` clauses; and the blank lines between members and statement groups. Owned indentation derives from the actual anchor line of the enclosing construct plus one four-space continuation level per nesting, with file-scoped namespaces adding no level. Lines inside a reflowed construct that the pass does not own shift with their construct so SDK-owned interiors keep their relative structure. The pass never rewrites token text, never reruns the SDK, and keeps protected comments, directives and retained constructs unchanged. The final pass does not perform modernizations: inline-declaration rewriting belongs to the canonicalization phase. `format` has no custom layout at all.

Length decisions are single-pass and top-down. A construct is decided when its anchor token is reached, using the physical column that the already-decided enclosing layout gives it, so an outer wrap is observed by its inner constructs and the result is deterministic. A construct whose input spans several lines, or that contains a block lambda, a non-empty anonymous object or a nested conditional, is always vertical. Argument lists measure their invocation head only, through the closing parenthesis: an object initializer or other trailing syntax belongs to its own boundary and does not wrap a short argument list. Anonymous objects are SDK-owned for member expansion and brace placement once the fixed setting is present; custom layout does not duplicate that expansion, and only shifts their interior lines when an enclosing construct it reflows moves the `new` anchor. Nested conditionals use the vertical form, one continuation level deeper per nesting. A soft 120-column target applies to the physical column of each construct; a construct that fits stays on one line.

Member and statement blank lines are exact: methods, constructors and nested types are separated from their neighbours by exactly one blank line, and so are the boundaries between such members and fields or properties; adjacent fields and properties may stay grouped. Within a block, a blank line separates declaration groups from action or control-flow groups, and declaration-to-declaration pairs stay adjacent. `else`, `catch` and `finally` are not separated from their clauses; `catch` and `finally` keywords start their own lines.

The SDK owns compact statement siblings, `if`/`try`/`for`/`while` blocks, method and local-function bodies, single-line accessors and anonymous-object members once the three fixed layout settings are present. The bounded SDK capability experiment (M0034 A2) established that the SDK leaves `catch` and `finally` clause blocks and block-lambda bodies compact even with those settings; `normalize`'s final pass expands exactly those, and nothing else the SDK already handles.

Ordinary SDK whitespace formatting handles general indentation, including comments, and the source newline style is carried through custom line breaks. The 120-character goal is a soft target; identifiers, literals, comments, directives and XML prose are not split.

## SDK style phase

`normalize` applies only this SDK diagnostic set before whitespace formatting:

```text
IDE0005, IDE0011, IDE0036, IDE0040, IDE0090, IDE0034, IDE0004, IDE0037
```

Autoformat owns the corresponding fixed mechanical settings. The SDK supplies the analyzer/fixer assemblies; Autoformat does not bundle duplicate Roslyn code-style assets. No generic analyzer-fix pass runs.

## Reports and recovery

Results identify actual phases, selected canonicalization IDs, selected and changed paths, and notices for invalid annotations. A soft-target notice for overlong lines is reported once per file, computed from that file's final bytes after every phase and retained-comment restoration; intermediate layout passes do not emit their own copies. Selected files are included in each SDK phase, with a covering solution used when it contains the selected projects and project-level batching otherwise. The command captures original source bytes, compares actual output for truthful changed paths, and verifies that `HEAD` and the index remain stable. On failure it reports incomplete state and leaves partial edits inspectable for agent-owned recovery.
