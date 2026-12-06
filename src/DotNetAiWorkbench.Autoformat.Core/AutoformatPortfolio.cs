namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>How a portfolio entry is executed.</summary>
internal enum RuleMechanism
{
    /// <summary>Source-only custom syntax work (modernization or readability layout).</summary>
    CustomSyntax,

    /// <summary>Applied by the one combined SDK root invocation of normalize (whitespace plus the allowed style diagnostics).</summary>
    SdkCombined,

    /// <summary>The SDK whitespace-only invocation of format.</summary>
    SdkWhitespace
}

/// <summary>One fixed portfolio entry: its reported identifier, execution mechanism and the SDK diagnostic it enables, if any.</summary>
internal sealed record PortfolioEntry(string ReportedId, RuleMechanism Mechanism, string? SdkDiagnostic = null);

/// <summary>
/// The single fixed Autoformat portfolio. Diagnostic IDs, execution mechanism, reported rule identifiers and phase
/// names are derived from these entries; no other list is consulted for selection or reporting.
/// </summary>
internal static class AutoformatPortfolio
{
    /// <summary>SDK whitespace formatting, reported for both commands (normalize's combined invocation runs it internally).</summary>
    internal const string SdkWhitespaceRule = "format.csharp.sdk.whitespace";

    /// <summary>SDK style diagnostics the combined normalize invocation may apply. IDE0004 and IDE0005 are retired.</summary>
    internal static readonly PortfolioEntry[] SdkDiagnostics =
    [
        new("sdk.IDE0011", RuleMechanism.SdkCombined, "IDE0011"),
        new("sdk.IDE0036", RuleMechanism.SdkCombined, "IDE0036"),
        new("sdk.IDE0040", RuleMechanism.SdkCombined, "IDE0040"),
        new("sdk.IDE0090", RuleMechanism.SdkCombined, "IDE0090"),
        new("sdk.IDE0034", RuleMechanism.SdkCombined, "IDE0034"),
        new("sdk.IDE0037", RuleMechanism.SdkCombined, "IDE0037")
    ];

    internal static IReadOnlyList<string> SdkDiagnosticIds { get; } = SdkDiagnostics.Select(entry => entry.SdkDiagnostic!).ToArray();

    /// <summary>The reported rule identifiers of a command, in execution order.</summary>
    internal static IReadOnlyList<string> SelectedRuleIds(string command) => command == "format"
        ? [SdkWhitespaceRule]
        : ["canonicalize.csharp", .. CSharpCanonicalizer.Rules, SdkWhitespaceRule, .. SdkDiagnostics.Select(entry => entry.ReportedId)];

    /// <summary>The phase identifiers reported for a command. Normalize runs one combined SDK phase; format is whitespace only.</summary>
    internal static IReadOnlyList<string> Phases(string command) => command == "format"
        ? ["sdk-whitespace"]
        : ["csharp-canonicalization", "sdk-combined", "final-csharp-layout"];

    /// <summary>The SDK diagnostic allowlist passed to the combined invocation.</summary>
    internal static IReadOnlyList<string> CombinedDiagnostics => SdkDiagnosticIds;
}
