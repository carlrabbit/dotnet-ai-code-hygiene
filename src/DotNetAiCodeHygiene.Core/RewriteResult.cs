namespace DotNetAiCodeHygiene.Core;

/// <summary>The Hygiene-facing outcome of one delegated formatting operation (the shape consumed by the CLI and report code).</summary>
public sealed record RewriteResult(string Command, int TargetCount, int ChangedCount, int UnchangedCount, IReadOnlyList<string> ChangedPaths, IReadOnlyList<string> SelectedRuleIds);
