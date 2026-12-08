# Hygiene Roslyn analyzer hosting — suspension and resumption risk

Last updated: 2026-12-08
Source checkpoint: `97098ccfeb4b06792f591f98b79e740864b14fd3`, PR #77, M0049 C1 implementation and ledger. Owner decision: suspend Hygiene in M0049 A3.

## Observed failure and tactical correction

Hygiene check invokes RoslynCodeStyleAnalyzers.Analyze on modernization review. The Core project references Roslyn Workspaces/Features 5.0.0, copies the CodeStyle package's analyzer DLLs into RoslynAnalyzers (PrivateAssets=all, IncludeAssets=none, explicit content), and loads them dynamically. The implementer reproduced a missing Microsoft.Bcl.AsyncInterfaces 9.0.0.0 assembly during analyzer discovery, including an isolated baseline reproduction (earlier baseline-class success did not prove absence). The reported CodeStyle package has no dependency declarations and workspace dependencies do not supply this assembly under net11.0. C1 adds explicit 9.0.0 reference; reported affected CLI class 18/18, Hygiene Unit 147/147, interop 2/2. Packaged tool not qualified. The planner verified source and ledger, not the Windows execution or actual NuGet dependency graph independently. Preserve tactical fix, do not invest further during suspension.

## Architectural risk (planner source assessment)

RoslynCodeStyleAnalyzers uses AnalyzerFileReference with custom RuntimeAnalyzerAssemblyLoader; AddDependencyLocation is no-op, LoadFromPath uses AssemblyLoadContext.Default, a Resolving handler probes only the copied analyzer directory and is registered for each loader instance. Analyzer discovery eagerly reflects types and checks empty result, potentially allowing partial load failures to escape notice when some analyzers load. Code fixes instantiate internal concrete types by hardcoded full names, rely on shared Roslyn type identity, and select the first registered provider per diagnostic. This is a custom analyzer/code-fix host with implicit dependency closure and version/MEF/service assumptions, not simply use of supported compiler APIs. Missing assembly is a symptom; additional risks include partial analyzer availability, loader lifetime, version/type identity conflicts and drift of internal provider names. These are source-derived risks, not confirmed additional runtime failures.

Autoformat SDK formatting is a separate process, custom C# transforms use directly referenced Roslyn, Razor uses SDK-selected isolated load context. No evidence that this specific Hygiene failure affects those paths. Avoid generalizing to Roslyn itself. On explicit resumption, investigate supported SDK/compiler analyzer execution versus a deliberately isolated host with verified dependency closure and clear cross-context boundary; determine whether code-fix previews truly require internal providers, use real packaged fresh-process smoke and observable analyzer coverage, assess upgrade costs. No architecture selected yet. Related upstream reports supplied by implementer are leads, not a confirmed match; no official upstream fix established.

## Accepted decision

Hygiene dormant, source/tests preserved, explicit development possible, no default build/test/release/deployment or publication. No further hosting remediation now. Resume only by explicit owner decision. See M0049 A3.
