using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// Hygiene's delegated C# formatting: the production operation maps Autoformat's C#-only run into the Hygiene result shape and exception
/// types. Mechanical formatting is owned by Autoformat (<see cref="AutoformatCoordinator.RunCSharpForHygiene"/>); this is only the
/// necessary translation at the Hygiene boundary. A pre-existing dirty worktree is permitted by this delegation.
/// </summary>
internal static class HygieneFormatting
{
    /// <summary>Runs one <c>format</c> or <c>normalize</c> command over the selected C# targets of the repository containing <paramref name="cwd"/>.</summary>
    internal static RewriteResult Run(string? cwd, string command, string[] paths, ExecutionScope? scope = null)
    {
        try
        {
            DotNetAiWorkbench.Autoformat.Core.RewriteResult result = AutoformatCoordinator.RunCSharpForHygiene(cwd, command, paths, scope ?? ExecutionInvocation.Disabled.Root);
            // The Hygiene C# delegation translates the C#-only outcome; the common changed paths are the same files.
            DotNetAiWorkbench.Autoformat.Core.CSharpOutcome csharp = result.CSharpOutcome;
            return new(result.Command, csharp.TargetCount, csharp.ChangedCount, csharp.UnchangedCount, result.ChangedPaths, csharp.RuleIds);
        }
        catch (DotNetAiWorkbench.Autoformat.Core.ProductException e) { throw new ProductException(e.Message); }
        catch (DotNetAiWorkbench.Autoformat.Core.EnvironmentException e) { throw new EnvironmentException(e.Message); }
    }
}
