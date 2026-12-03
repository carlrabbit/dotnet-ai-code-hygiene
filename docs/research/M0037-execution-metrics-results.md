# M0037 execution metrics and Autoformat architecture: measurement record

Status: in progress under Amendment A1 (see `.execution/M0037-execution-metrics-autoformat-architecture.md`).
This file is the sanitized evidence record. Raw run folders stay outside the repository; sanitized copies live under `docs/research/evidence/M0037/`.

## Measurement identities

| Label | Source | Product revision | Notes |
|---|---|---|---|
| Baseline architecture | `e3e5ee9` (instrumented checkpoint) plus two label lines (`-` to `_` in git/dotnet metric labels) | `e3e5ee9` + label fix | The label fix was required because `git rev-parse` was rejected by the metric-name validator. The baseline checkpoint commit made by the driver is `e34c9f41` for YADG. |
| Redesign architecture | `b20c920` (label fix plus production `dotnet restore`) | `b20c920` | Measured before A1 corrections. |

## YADG (`c3701b40c8c937f3136fb946dd92fa0fc46e31b7`, scope `src tests`, submodules initialized)

| Observation | Reuse under A1 | Result |
|---|---|---|
| `runs-attempt4/yadg-baseline` (artifact `baseline-autoformat-labelfix2`) | Reusable: artifact identity, scope, clean checkpoint, exit 0, byte comparison established | normalize exit 0, 122,649 ms, 39 changed files, policy.validate 21,336 ms, projectAcquisition 21,001 ms and 20,116 ms (two passes) |
| `runs-attempt5/yadg-redesign` (artifact `redesign-autoformat2`, `b20c920`) | Reusable for `b20c920`; re-measure only if a later change alters execution paths or counts in a materially misleading way | normalize exit 0, 89,657 ms, 39 changed files, policy.validate 19,502 ms, projectAcquisition 19,263 ms (one pass), workspace.create 427 ms |
| Byte comparison | Established | Source SHA-256 lists identical between baseline and redesign (0 differing lines); see `evidence/M0037/*-source-hashes.txt` |

Superseded or invalid observations (kept for audit, not used as evidence):

- `runs-attempt2/yadg-baseline`: normalize exit 2. Cause: metric label `git.rev-parse` rejected by the instrumentation validator. Not a product measurement.
- `runs-attempt3/yadg-redesign`: normalize exit 0 but output differed from the baseline (dropped `using` directives, kept verbose `new(...)`). Cause: production restore was a no-op, so `--no-restore` format phases ran against unrestored packages. Superseded by `runs-attempt5` after the restore fix.

Interpretation limits: each timing is a single run on one Windows 11 host with 8 logical processors and runtime `.NET 11.0.0-rc.3` as recorded in the normalize metrics environment. Treat differences as indicative, not as a hard gate.

## Acquisition and SDK decisions (AUTO-03, AUTO-02/04)

- **Acquisition trial (one candidate, bounded):** `dotnet msbuild -getItem:Compile -getProperty:LangVersion,DefineConstants,Nullable,ImplicitUsings,TargetFramework` on `src/DotNetAiWorkbench.Autoformat.Core`. Evidence: `docs/research/evidence/M0037/acquisition-trial-msbuild-getitem.json`.
  - Matched: 9 Compile items equal 9 `.cs` files on disk.
  - Counterexamples: `LangVersion` is reported as the string `default` (no resolved language version), and implicit generated sources from `ImplicitUsings`/SDK generators are not Compile items. Effective parse options and full workspace membership therefore require the Roslyn workspace.
  - **Decision:** retain the single `MSBuildWorkspace` as the acquisition route, with command-scoped reuse of the nearest project for explicit files and one shared index for directory and repository targets. Fallback reason recorded here.
- **SDK consolidation (bounded):** `dotnet format` accepts one subcommand (`whitespace`, `style` or `analyzers`) per invocation; no single supported invocation runs both. **Decision:** retain separate style and whitespace phases, both with `--no-restore` after the explicit restore.

## Correctness fixes applied after the A1 review (validated)

- Hygiene: the embedded skill group no longer receives metrics; the root wrapper owns the record and forbids an explicit `sync --target` (MET-04 single ownership).
- Recorder: resource probes run outside the gate; one exit sample serves spans closed together (MET-01 integrity).
- Autoformat: after `dotnet restore`, HEAD, the cached index and every selected source are compared with the pre-restore state; a mismatch stops before any formatter runs (AUTO-04/05). Test: `CorrectionContractTests.RestoreThatChangesSourceStopsBeforeAnyFormatterAndIsNotOverwritten`.
- Autoformat: the explicit single-file path reuses an already loaded project and does not open it twice (AUTO-01).

## Workbench (`d10f24acd2177212848a8c58259734ee8aa76dd3`, full scope)

| Observation | Result |
|---|---|
| Baseline (`e3e5ee9` + label fix; artifact `baseline-autoformat-labelfix2`), checkpoint `47da0a89` | init 14,785 ms exit 0; normalize 298,987 ms exit 0; 122 changed files |
| Redesign (`d10f24a` branch build at commit `ebd5c41` plus later docs; artifact `redesign-autoformat3`), checkpoint `5e4ce54e` | init 15,584 ms exit 0; normalize 134,253 ms exit 0; 122 changed files |
| Byte comparison | Source SHA-256 lists identical (0 differing lines) |

Timing is one run per architecture on the same host. Normalize was well within the 25-minute budget for both. Treat the ratio as indicative. Evidence: `docs/research/evidence/M0037/workbench-*`.

## Evidence files

- `docs/research/evidence/M0037/yadg-baseline-timing.json`
- `docs/research/evidence/M0037/yadg-redesign-timing.json`
- `docs/research/evidence/M0037/yadg-baseline-normalize-metrics.json`
- `docs/research/evidence/M0037/yadg-redesign-normalize-metrics.json`
- `docs/research/evidence/M0037/yadg-baseline-source-hashes.txt`
- `docs/research/evidence/M0037/yadg-redesign-source-hashes.txt`
- Superseded: `yadg-redesign-prerestorefix-timing.json`, `yadg-baseline-attempt-instrumentation-failed-timing.json`
