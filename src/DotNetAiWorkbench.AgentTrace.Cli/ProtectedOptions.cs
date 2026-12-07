using System.CommandLine;

/// <summary>Known options whose parsed values protect the metrics destination. One shared instance per option, added to each command that accepts it.</summary>
internal static class ProtectedOptions
{
    public static readonly Option<string?> Repo = new("--repo") { Description = "Repository root; defaults to the current Git worktree." };

    /// <summary>The --out option of each file-writing command, keyed by command name, so each command protects its own destination.</summary>
    public static readonly Dictionary<string, Option<string?>> Outputs = new(StringComparer.Ordinal);
}
