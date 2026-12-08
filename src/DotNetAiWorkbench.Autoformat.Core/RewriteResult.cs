namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The outcome of one Autoformat run. <see cref="ChangedPaths"/> are the actual changed files of every language, and <see cref="Notices"/> the
/// meaningful diagnostics. <see cref="ExecutedPhases"/> lists the phases that actually executed; a zero-target result executes no native or SDK
/// phase. The C# counts and rule identifiers are C#-only: the Hygiene C# delegation translates them, and no mixed Biome count exists.
/// </summary>
public sealed record RewriteResult(string Command, IReadOnlyList<string> ChangedPaths, IReadOnlyList<string> Notices, IReadOnlyList<string>? Phases = null,
    CSharpOutcome? CSharp = null)
{
    /// <summary>The phases that actually executed for this run's selection (no native or SDK phase runs for a zero-target result).</summary>
    public IReadOnlyList<string> ExecutedPhases => Phases ?? [];

    /// <summary>The C#-only outcome: the eligible C# sources, the changed and unchanged among them, and the C# rules that claim the run.</summary>
    public CSharpOutcome CSharpOutcome => CSharp ?? new CSharpOutcome(0, 0, 0, []);
}

/// <summary>The C#-only outcome of one run, used by the Hygiene C# delegation for its legacy-internal domain translation.</summary>
public sealed record CSharpOutcome(int TargetCount, int ChangedCount, int UnchangedCount, IReadOnlyList<string> RuleIds);
