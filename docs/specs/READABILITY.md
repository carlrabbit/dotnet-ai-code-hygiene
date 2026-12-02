# Autoformat Readability Canonicalization

These policies run during default normalization. They are deterministic layout rules, not semantic-review findings.

## Visual blocks

Within sibling statement lists, insert exactly one blank line when either statement is independent structured control flow, exactly one is a declaration, either occupies multiple physical code lines after final wrapping, or either is a local function. Ordinary consecutive single-line declarations or linear actions may remain adjacent. Preserve optional existing blank boundaries; dependent clauses and embedded bodies remain attached. See M0034 A4 for exact scope and exclusions.

## Member boundaries

Methods, constructors and nested types are separated from each other and from fields and properties by exactly one blank line. Properties and indexers always have a blank boundary with adjacent members; any multiline member does too. Only compact single-line field/constant/field-like event groups may remain adjacent. Determine multiline status from final physical declaration layout, not pre-wrap source. Attributes and documentation comments stay attached to their member; the separating blank line is placed before them. Leading comments stay attached to the statement they describe; `else`, `catch`, `finally`, directives, documentation trivia and related clauses are not separated. Nested blocks use the same rule.

## Parameter declarations

Methods and comparable declarations with three or more parameters use a complete vertical layout: the opening delimiter is followed by an indented parameter, each parameter occupies its own line, and the closing delimiter returns to the declaration's indentation. Two-parameter declarations also wrap when the parameter list exceeds the line target. The source newline style is preserved, and the result is stable on repeat runs.

## Long lines

120 characters is a soft target. The formatter adds line breaks at recognized syntax boundaries in long invocation argument lists, collection expressions, initializers and compound boolean expressions. Each wrapped construct places its continuation one four-space level deeper than the line on which it starts, and its closing delimiter returns to that line. A block lambda's braces align with its anchor and its body is one level deeper. Long conditionals put `?` and `:` one level below the owning expression, and nested conditionals add one level per nesting. An expression-bodied member whose body must wrap breaks after `=>`. Lengths are measured at the physical column the enclosing layout gives each construct, and wrapped constructs stay wrapped on repeat runs. It keeps a receiver and its member-access operator together; long arguments may wrap without forcing a break before `.`. Existing multiline fluent member chains are retained, and an expression/member-access boundary is never given a new empty line. The formatter does not split names, literals, comments, directives or XML prose. If no recognized syntax boundary can be used, the line remains intact and Autoformat reports the count of remaining overlong lines.

## Logical continuations

Wrap Boolean &&/|| and pattern and/or at leading operators. A same-level chain of three or more operands, a mixed logical expression with three or more leaves at the outermost logical level, an overlong chain or an already multiline chain wraps. Preserve operator precedence, parentheses and token order; keep a short nested two-operand group inline. Align same-level operators one four-space continuation deeper than their anchor line; recursively wrapped higher-precedence operands indent deeper, and multiline parenthesized groups align inner operators with the first inner operand and closing delimiter with the opening line. Move whitespace-only trailing-operator breaks to leading style. Expression-bodied wrapping breaks after =>, and wrapped catch filters use the vertical condition layout. M0034 A4 defines the examples and exact interaction rules. No other operators acquire this threshold.

## Comments and whitespace

The SDK whitespace phase formats indentation for code and ordinary leading comments while preserving comment text, strings and source newline style. Custom syntax transformations skip comment-bearing constructs when preserving trivia is uncertain. `readability.comments` retains the annotated declaration's comment and whitespace layout; elsewhere visual-block rules add the required boundary at statement transitions and whitespace-only runs of excess blank lines are reduced to one blank line. Comment and directive trivia is left intact.
