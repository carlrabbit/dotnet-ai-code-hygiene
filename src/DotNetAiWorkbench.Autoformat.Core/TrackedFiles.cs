using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The shared tracked-file inventory of one invocation: every tracked regular Git entry (modes 100644 and 100755), in ordinal order. Symbolic
/// links, submodule gitlinks and other modes are never included. Language-specific eligibility (Biome extensions, Razor names) is decided by
/// each pipeline over this single listing, so the invocation runs one `git ls-files` when either tracked language needs it.
/// </summary>
internal static class TrackedFiles
{
    internal static IReadOnlyList<string> Regular(ExecutionScope scope, string root)
    {
        string listing = AutoformatGit.Git(scope, root, "ls-files", "-s", "-z");
        var entries = new List<string>();
        foreach (string record in listing.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = record.IndexOf('\t');
            if (tab < 0) { continue; }
            string mode = record[..record.IndexOf(' ')];
            if (mode is not ("100644" or "100755")) { continue; }
            entries.Add(record[(tab + 1)..]);
        }

        entries.Sort(StringComparer.Ordinal);
        scope.AddCount("trackedRegular", entries.Count);
        return entries;
    }
}
