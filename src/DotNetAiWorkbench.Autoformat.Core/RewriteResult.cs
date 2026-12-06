namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The outcome of one Autoformat run. <see cref="ExecutedPhases"/> lists the phases that actually executed for the selection; a zero-target
/// result executes no native or SDK phase and claims no rule.
/// </summary>
public sealed record RewriteResult(string Command, int TargetCount, int ChangedCount, int UnchangedCount, IReadOnlyList<string> SelectedPaths, IReadOnlyList<string> ChangedPaths, IReadOnlyList<string> SelectedRuleIds, IReadOnlyList<string> Notices, IReadOnlyList<string>? Phases = null)
{
    /// <summary>The phases that actually executed for this run's selection (no native or SDK phase runs for a zero-target result).</summary>
    public IReadOnlyList<string> ExecutedPhases => Phases ?? [];
}
