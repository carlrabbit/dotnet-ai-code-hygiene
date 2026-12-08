---
name: dotnet-autoformat
description: Format C#, Razor and adopted Biome sources with the dotnet autoformat tool inside a Git repository. Use when asked to apply or initialize workbench mechanical formatting. Mutating runs rewrite files in place and require a clean Git checkpoint, so only run them on files the user asked you to format.
---

# dotnet autoformat

`dotnet autoformat` is an independent mutation-only formatter for C#, Razor and optionally Biome sources. It uses project-owned native configuration, fixed custom C# syntax/readability transformations and a combined allowlisted SDK phase for normalize. Format is whitespace-only for C#. Razor uses the consumer SDK. Biome is the project's own local dependency; it determines native eligibility and settings. Autoformat does not read Hygiene profile or review state.

Use `dotnet autoformat --build-info` to diagnose the executing workbench build. Ordinary work uses the installed default; no version selection is required. For setup or explicitly authorized workbench development, see [Workbench operating instructions](https://github.com/carlrabbit/dotnet-ai-code-hygiene#local-workbench-setup).

Use it when the user asks you to format or normalize supported source files, or to establish the applicable formatting policy. Do not use it to review code quality or to inspect a diff; read the repository and its Git diff for that.

## Before you run it

- Run it from inside the target Git repository. Outside one, the command stops and changes nothing.
- Every mutating run requires a clean Git worktree and index and a valid `HEAD`. If the check refuses, stop and report it. Do not stash, reset, commit or discard the user's changes to get past it.
- Mutation is the default. There is no check-only or preview mode, and the `--check` and `--changed` options are rejected. To see what it would change without touching a working repository, run it in a disposable clean checkout and read that checkout's Git diff.
- Running the command grants no permission to change files outside the scope the user gave you.

## Commands

- `dotnet autoformat init` seeds a root `.editorconfig` only if absent; existing configuration is preserved byte-for-byte, and no project is evaluated. It does not normalize source.
- `dotnet autoformat init --biome` seeds root `biome.json` only if neither `biome.json` nor `biome.jsonc` exists. Exactly one existing root opts in and stays unchanged; both are ambiguous and refused. Native configuration controls nesting, file patterns, VCS ignores, per-language options and file size. No custom configuration subset or repair.
- Biome-supported sources need the exact project-local dependency: `bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10`. Autoformat never downloads or uses a PATH, shim or Bun-provided Biome.
- In a Git repository, `init` (both modes), `format` and `normalize` first check line endings and refuse, before any write, when the policy is violated: effective Windows `core.autocrlf` is not `true`, ordinary tracked text is not LF in the index or native in the working tree, or an `eol` attribute contradicts the platform. The refusal names representative paths. Restore those files from a clean checkout; Autoformat never checks out, renormalizes, configures or stages files. Binary (`-text`) and no-line-break entries are not violations.
- Explicit paths are relative to the repository root, whatever the invocation directory. Mixed selections run C# first, then Razor, then Biome, in one checkpoint. Standalone folder discovery skips `node_modules`.
- `.razor` components are laid out structurally by the consumer's installed .NET SDK Razor parser (discovered only when a `.razor` source is selected). Attribute values, comments, `pre`, `textarea`, `script`, `style`, mixed text and explicit expressions in mixed content are protected. `.cshtml` is not formatted. A file with a parser error is skipped with its position. A valid `@preservewhitespace true` in a selected `.razor` source or an applicable `_Imports.razor` stops the run before any write; set it to `false` or remove it first.
- `dotnet autoformat normalize [paths...]` canonicalizes C# syntax, applies SDK whitespace formatting together with the approved SDK style fixes in one combined SDK invocation, and then applies the readability layout. Running `dotnet autoformat [paths...]` with no subcommand does the same.
- `dotnet autoformat format [paths...]` applies SDK whitespace formatting for eligible C#, the same Razor layout as normalize, and formatting-only for adopted Biome sources.
- Add `--no-restore` to skip the explicit C# dependency restore (Razor and Biome need no restore), and `--output json` for a machine-readable report.
- `dotnet autoformat skill show` writes this skill to stdout. `dotnet autoformat skill sync --target <skills-root>` installs it. Neither formats code.

Paths are repository files or folders, and paths outside the repository are rejected. Explicit `.cs` files go to the C# pipeline. Explicit `.razor` files go to the built-in Razor layout, which does not need `init --biome`. Explicit files with a Biome extension (`.ts .tsx .js .jsx .mjs .cjs .mts .cts .json .jsonc .css .scss .html .md .yaml .yml`, case-insensitive) go to Biome only when the root is adopted. Any other explicit file is skipped with a notice. With no paths, eligible C# files and tracked eligible `.razor` files (including `_Imports.razor`) are selected, as are tracked eligible Biome sources in an adopted repository; an unadopted repository skips its Biome candidates with a notice.

C# normalize (including default mode) rejects explicitly effective incompatible preferences for fixed custom transformations before any restore or write. Examples: prefer var, block-bodied methods or incompatible indentation. Read the actionable conflict and correct the applicable project configuration; do not overwrite or reinitialize existing settings. Missing/unset and unrelated settings are accepted. C# format applies native SDK whitespace without the custom compatibility gate. The finite inventory is documented in [REWRITES](https://github.com/carlrabbit/dotnet-ai-code-hygiene/blob/main/docs/specs/REWRITES.md).

Biome requires a project-local supported 2.6.x install (patch 10 or later); fixture/adoption command: `bun add --dev --exact --linker hoisted @biomejs/biome@2.6.10`. Autoformat never installs or downloads it, invokes Bun for formatting or falls back to PATH. Native `format --write` or `check --write` decides selection and behavior; zero exit including ignored-only is success and nonzero fails. Fixed Workbench exclusions constrain authorized tracked candidates. The seed enables JS/TS modernizations and import organization; project settings govern what native check does. Inspect diffs, including potential build/type regressions. Use `biome-ignore` for local exceptions. The seed enables Markdown formatting; exclude sensitive Markdown (e.g. issue templates with YAML front matter) or disable its formatter in native configuration if necessary. Commit intended config/dependency changes before formatting.

## After a run

- Read actual `changedPaths` and `notices` in JSON (`status`, `mode`, `changedPaths`, `notices`); text reports changed count. Do not infer native processed counts. Inspect the Git diff before you commit or report success.
- If a phase fails, the command reports the failure and leaves edits in the working tree. Do not assume the tree is clean or rerun blindly. List the changed paths and recover them explicitly with the user's agreement.
- To measure a run, pass `--metrics <new-file>` with a path outside the repository. It writes one JSON execution record and a compact stderr summary; stdout and the exit code are unchanged. The file must not already exist.
- A construct that must keep its written form can carry `// autoformat:retain <rule-id> -- <reason>`. Add one only for a real, specific reason, and never to avoid a change you have not examined.
