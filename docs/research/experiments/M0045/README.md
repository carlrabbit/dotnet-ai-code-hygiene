# M0045 Razor parser feasibility probe

Reproducible investigation for milestone M0045. Findings and the M0044 recommendation are in [`../../M0045-razor-parser-feasibility.md`](../../M0045-razor-parser-feasibility.md). This folder is evidence, not production code.

## Contents

- `run-m0045-probe.ps1` runs the whole experiment. It copies `probe/` to a scratch directory outside the repository, pins the checkout's `global.json`, derives the SDK root from the evaluated `MSBuildSDKsPath`, builds an SDK-only variant and a Workbench-graph variant (`-p:WorkbenchGraph=true`), and runs three modes: `sdk`, `workbench`, and `naive`.
- `probe/` contains the probe project (`M0045.Probe.csproj`), its sources (`src/`), and canonical fixtures (`inputs/`). The CRLF fixture is generated at run time so Git `autocrlf` cannot change it.
- `results/` holds the retained output: `environment.txt`, `commands.txt`, and per-mode `results.txt` and `*.tree.txt` files. Paths are redacted to `<SDK_ROOT>`, `<DOTNET_ROOT>`, `<REPO>`, `<SCRATCH>`, or `<PATH>`.

## Reproduce

```powershell
pwsh -NoProfile -File docs/research/experiments/M0045/run-m0045-probe.ps1
```

Expected outcome, from the retained run: SDK-only 42/42 checks pass (exit 0); Workbench graph 45/45 pass (exit 0); the naive same-context control reports an observed incompatibility (`FileNotFoundException` for Microsoft.CodeAnalysis 5.12.0.0). The naive result is an observation, not a pass/fail gate.

The runner writes its scratch copy to the system temp directory and rewrites retained files under `results/`, but does not build inside the repository or change production dependencies.

## Limitations

- Requires the .NET SDK that ships the Razor compiler (11.0.100 in the retained run). Other SDK versions were not tested.
- Reflection is used for a small set of non-public Razor syntax members; see the research note for maintenance risk.
- Performance was not measured. The licensing question for redistributing the SDK compiler assets is unresolved.
