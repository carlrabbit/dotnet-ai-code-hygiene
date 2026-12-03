using System.CommandLine;

/// <summary>Known options whose parsed values protect the metrics destination. One shared instance per option, added to each command that accepts it.</summary>
internal static class ProtectedOptions
{
    public static readonly Option<string?> Repo = new("--repo") { Description = "Repository root; defaults to the current Git worktree." };
    public static Option<string?>? Output;
}
