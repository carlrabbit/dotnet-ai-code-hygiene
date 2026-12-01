using Microsoft.Build.Locator;

namespace DotNetAiWorkbench.Autoformat.Core;

internal static class RoslynWorkspaceRegistration
{
    // Both workbench assemblies register the one process-wide MSBuild locator; they must share this lock to avoid a double registration.
    private static readonly object Gate = typeof(MSBuildLocator);

    internal static void EnsureRegistered()
    {
        lock (Gate)
        {
            if (!MSBuildLocator.IsRegistered)
            {
                MSBuildLocator.RegisterDefaults();
            }
        }
    }
}
