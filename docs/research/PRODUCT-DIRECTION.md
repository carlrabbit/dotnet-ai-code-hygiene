# Product Direction

## Status

Historical and prospective planning context, not implementation authority. The workbench pivot below has been partially realized; see the 2026-12-07 note.

This document preserves the current product thesis and the reasoning that should inform future milestone planning. Concrete behavior remains governed by milestones, specifications, architecture, and engineering authority.

## Current product and research direction

**2026-11-21 prospective workbench pivot (research, not operative):** The owner now favors evolving this hygiene product into a local .NET AI Workbench monorepo containing independently executable Autoformat, Autoreview and workspace-query tools. A shared, rebuildable SQLite index could accelerate navigation and change-scope analysis across processes, with an optional IPC/HTTP index host only if later justified. Autoformat would aggressively canonicalize supported visual/source/project representations, while contextual semantic judgments and collected correction work remain with Autoreview and the external agent. The current CLI/specifications are unchanged; product migration, release identity, schema and supported conventions require subsequent authoritative planning. See [AI Workbench Direction](AI-WORKBENCH-DIRECTION.md) for rationale, evidence, uncertainty and promotion targets.

M0016 replaced production hazard/age-based semantic-review scheduling with deterministic, bounded, gate-local candidate selection for the three original semantic-review rules. A concrete changed-source/manual/explicit-surveillance gate, not the passage of time, authorizes semantic review work. Historical M0009–M0015 hazard and age research remains historical rather than operative authority. The research synthesis is in [SAMPLING-GATE-PIVOT.md](SAMPLING-GATE-PIVOT.md); the implemented behavior is governed by the current specifications.

M0017 expanded that mechanism to type-responsibility, test-quality, and ordinary-comment review. It also reclassified the visual-block blank-line signal as a review *candidate*, not proof of a mandatory formatting defect. See [Verifiable Review Work](VERIFIABLE-REVIEW-WORK.md) for the product/agent boundary.

**November 2026 planning decision:** Pre-1.0 rule development favors broad agent-implemented candidate portfolios, comparative evaluation on real code, and aggressive consolidation without experimental backwards-compatibility constraints. Deterministic rule mechanics are tested, but synthetic fixed-label LLM 'good/bad' cases are not reliable or repeatable tests of semantic judgment. The operative planning decision is in [Project Guidance](../PROJECT-GUIDANCE.md); its research rationale is [Semantic Rule Portfolio Strategy](SEMANTIC-RULE-PORTFOLIO-STRATEGY.md).

## Product thesis

dotnet-ai-code-hygiene exists to keep AI-produced .NET code mechanically predictable, structurally readable, and reviewable over repeated agent-driven change.

The product is not primarily a conventional style checker. Its useful niche is the boundary between:

- concerns that can be enforced deterministically and cheaply;
- concerns that require semantic/model judgment;
- code qualities that matter because AI can generate and modify more code than a human can continuously inspect.

The tool should remove avoidable variance before model intelligence is spent.

## Directional principles

### Deterministic before semantic

If a useful property can be established reliably through syntax, semantic analysis, compilation, repository state, or another deterministic mechanism, prefer that mechanism over model judgment.

Use semantic/model review for questions where deterministic enforcement would either be brittle or encode a poor proxy for the actual quality being judged.

### Opinionated before configurable

Early hygiene rules should have a strong project-owned opinion rather than exposing thresholds, severity matrices, ordering, or per-rule parameter surfaces.

The durable rule model is **fixed opinion, optional applicability**: each rule ID has one semantic contract with no repository-supplied parameters; optional configuration enables or disables that whole rule. Language, thresholds, scope, severity, questions, sampling, convention, and remediation are not parameter bags. When policies can apply independently, give them separate rule IDs.

Configuration has a maintenance and reasoning cost for both humans and agents. Add it only when a real use case proves that one fixed policy is insufficient.

### BORING is generally desirable

Prefer conventional, explicit, locally understandable structures over cleverness or novelty when the alternatives are semantically equivalent.

BORING does not mean maximizing verbosity, banning abstraction, or mechanically applying stylistic patterns. It means reducing surprise, hidden coupling, special cases, and unnecessary representational freedom.

The desired effect is lower reconstruction cost for both coding agents and humans returning to unfamiliar code.

### Human review remains a first-class constraint

AI-first development does not remove the human reader.

Predictable patterns can reduce cognitive load, but increased code volume can still make review and catch-up difficult. Hygiene should therefore consider navigability, locality, structural regularity, and the amount of context required to understand a change—not only whether each individual file is syntactically tidy.

See docs/research/HUMAN-CONSUMABILITY.md.

### Model intelligence stays outside deterministic machinery by default

The current product boundary deliberately keeps model/provider invocation outside the CLI. The CLI can select semantic review work and construct handoffs, while the calling agent performs judgment.

This boundary should remain the default unless a future milestone establishes a concrete benefit that cannot be achieved cleanly through external orchestration.

### Prefer a small high-value production surface

Do not attempt to replace Roslyn analyzers, dotnet format, IDE tooling, or every style ecosystem.

Add rules or rewrites where the tool can provide a distinct AI-development benefit, a stronger opinionated contract, useful agent-oriented output, or a workflow that existing tools do not provide well. **A focused final product does not require narrow sequential implementation.** Build and compare more experimental candidates than will ultimately ship when that reduces total agentic planning, implementation and validation cost.

### Verify review-work machinery, not the reviewing model

The hygiene product's verifiable contract is to discover rule-eligible subjects, identify and explain deterministic indicators, select bounded gate-relevant review work, supply truthful context, persist explicit accepted evidence, and invalidate stale work. A deterministic trigger is not proof of a semantic defect.

Judgment and context-sensitive remediation belong to the external invoking agent. Do not make software acceptance depend on benchmarks of the current model's subjective correctness, usefulness scores, a particular model/provider, or predictions about future agent capability. Synthetic controlled code examples may test deterministic detector predicates but must not assert fixed model-produced semantic verdicts. The tool must remain useful as models change.

Gate-local selection is selective inspection, not population certification. No defect-rate, completeness, or false-positive guarantee follows from a five-item sample. See [Verifiable Review Work](VERIFIABLE-REVIEW-WORK.md).

## Likely evolution themes

These are planning candidates, not roadmap commitments.

### Rule-application architecture

M0007 established independent explicit in-process rule modules over a shared lazy `RepositorySession`. New rules should follow that pattern rather than trigger a generalized pipeline, callback framework, plugin registry, or a separate executable per rule. Add lazy shared facts only for actual shared semantics or measured cost.

See docs/research/RULE-APPLICATION-ARCHITECTURE.md.

### Bounded semantic-review selection

M0016 supplies the current fixed-budget gate-local mechanism. A future portfolio redesign may change identities, grouping, selection budgets and persistence without pre-1.0 backwards-compatibility obligations when a ready milestone authorizes it. Do not revive historical hazard clocks or parameter-learning experiments by default.

The historical subject-state and aggregate/cohort studies remain in docs/research/SAMPLING-RULES.md for provenance, not as an implementation roadmap or substitute for the current sampling specification.

### Higher-value hygiene rules

Future rules should be selected by expected reduction in agent-generated maintenance debt rather than by completeness of a style catalogue.

Candidate areas include structural readability, needless abstraction, duplicated concepts, hidden control flow, misleading documentation, excessive indirection, and other patterns that raise reconstruction cost.

Each candidate should first answer:

1. Is the problem common enough in AI-produced code to justify product complexity?
2. Can it be detected deterministically with acceptable false positives?
3. Does detection establish a mechanical defect, or only a candidate requiring external judgment and contextual remediation?
4. Does an existing .NET tool already solve it adequately?

### Deterministic remediation

Safe deterministic rewrites are valuable where equivalence can be established and the result has one strongly preferred form.

Automatic remediation should not broaden into speculative refactoring merely because an agent could perform it. The CLI should keep deterministic transformation and contextual remediation conceptually separate.

### Agent integration surfaces

Portable Agent Skills, MCP, richer orchestration integration, or provider-specific workflows may eventually improve discoverability or reduce orchestration cost.

They are not goals by themselves. Add such surfaces only if they materially improve the workflow beyond the installed CLI plus stable agent help.

### Distribution and platform reach

Public-feed publication, Linux/macOS support, and wider packaging are useful only when the product behavior is stable enough that broader consumption is worth the support contract.

They should not displace higher-value hygiene work merely to make the tool look complete.

## Milestone selection criteria

Prefer a future milestone when it does at least one of the following:

- materially reduces recurring AI-generated code debt;
- makes an existing hygiene capability substantially safer or cheaper to apply;
- improves human or agent comprehension at repository scale;
- removes a proven architectural bottleneck before it constrains additional rules;
- closes an important consumer/workflow gap with evidence that the gap matters.

Avoid milestones whose main justification is framework completeness, fashionable integration, or speculative extensibility.

## What mature enough means

The project does not need to become a general static-analysis platform.

A mature version should provide a compact set of high-value hygiene operations that an agent can apply routinely, with:

- deterministic behavior where determinism is appropriate;
- bounded semantic review where judgment is required;
- bounded gate-local selective inspection with claims limited to what the selection actually establishes;
- safe rewrite semantics;
- predictable low-configuration policy;
- repository-scale performance appropriate to normal agent workflows;
- outputs that make remediation and human review straightforward;
- a stable boundary that does not require embedding an AI provider into the tool.

## Open planning questions

- Which AI-generated code pathologies provide the highest value for the next rules?
- How much repository-level context should a rule be allowed to request?
- When does the current engine need to become an explicit rule pipeline?
- Which future semantic rules need individual sampling guarantees versus population-level statistical guarantees?
- Which specific BORING failure modes deserve separate executable rules, which overlap with existing type-responsibility review, and how should their combined gate budget be bounded?
- Which forms of deterministic remediation are sufficiently safe to belong in the CLI?
- What evidence would justify moving model invocation or orchestration into the product boundary?
- What evidence would justify cross-platform support or broader distribution?

## 2026-12-07 — Reconciliation with delivered workbench

The 2026-11-21 prospective pivot is no longer wholly prospective: main `461331de45b454dff2c0fd33fdd6ccb7234fd045` includes independent Autoformat, Hygiene and AgentTrace, with M0040 C# execution consolidation and M0042 Biome integration. [Multi-language research](MULTI-LANGUAGE-AUTOFORMAT.md) records the current Autoformat baseline and remaining Razor design questions. [AI Workbench Direction](AI-WORKBENCH-DIRECTION.md) retains the rationale for independently invocable tools, prospective workspace intelligence and review. For current safety/verification and internal-interface decisions follow [Project Guidance](../PROJECT-GUIDANCE.md) and the accepted milestone amendments, not the older generic statements about idempotence or always-safe equivalent rewrites. Razor foundation is a planning draft (M0044); M0043 / PR #72 is independent. No new index or Autoreview feature is inferred or authorized here.
