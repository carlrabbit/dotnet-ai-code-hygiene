using System.Text.Json.Serialization;

namespace DotNetAiCodeHygiene.Core;

/// <summary>A retained rule. <see cref="DefaultEnabled"/> is false only for the optional German policy.</summary>
public sealed record Rule(
    string Id,
    int Version,
    string OutputKind,
    string Classification,
    string Purpose,
    bool DefaultEnabled = true
);

/// <summary>A deterministic diagnostic. Findings carry no persisted identity, handle or ignore state.</summary>
public sealed record Finding(
    string RuleId,
    int RuleVersion,
    string Path,
    int Line,
    int Column,
    string? Symbol,
    string Message,
    string Suggestion,
    string Observation,
    string Constraint,
    string Anchor
);

public sealed record ReviewQuestion(string Id, string Text);

public sealed record ReviewAnchor(
    string Project,
    string Path,
    int Line,
    int Column,
    string Symbol,
    string Relation
);

public sealed record ReviewEvidenceExcerpt(
    string Project,
    string Path,
    int StartLine,
    int EndLine,
    string Symbol,
    string Text,
    string SourceSha256
);

/// <summary>
/// The rule-level description of one subject needing agent judgment. Identity-free: it is rendered, never stored. Evidence
/// fields are filled by the materializer and are bounded per candidate (not in number of candidates).
/// </summary>
public sealed record ReviewItem(
    string Path,
    int Line,
    int Column,
    string Symbol,
    string Summary,
    string Declaration,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Question = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LegitimateCase = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ObservedSignal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LocalityReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContextStatus = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReviewAnchor? PrimaryAnchor = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReviewAnchor>? RelatedAnchors = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ReviewEvidenceExcerpt>? Evidence = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? MissingEvidence = null
);

/// <summary>One candidate for agent judgment, with its rule, question and the reason it is in scope. Not a verdict.</summary>
public sealed record ReviewCandidate(
    string RuleId,
    int RuleVersion,
    IReadOnlyList<ReviewQuestion> Questions,
    string EscalationCondition,
    ReviewItem Item
);

/// <summary>
/// One command's result. <see cref="Complete"/> is false when the analysis could not cover everything it was asked to; the
/// reasons are listed. A complete result with no findings or candidates is a clean result.
/// </summary>
public sealed record ScanResult(
    string Mode,
    string? BaseCommit,
    bool Complete,
    IReadOnlyList<string> IncompleteReasons,
    IReadOnlyList<string> Notes,
    IReadOnlyList<Rule> ExecutedRules,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<ReviewCandidate> Candidates
);

public sealed class ProductException(string message) : Exception(message);

public sealed class EnvironmentException(string message) : Exception(message);
