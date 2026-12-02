using System.Text.RegularExpressions;

namespace DotNetAiCodeHygiene.Core;

/// <summary>One repository path reported by the working-tree status: the path is relative and POSIX-separated.</summary>
internal sealed record RepositoryPathStatus(
    string Path,
    bool IsUntracked,
    bool IsDeleted
);

/// <summary>One added or changed line range in the new file, as reported by a unified-zero diff.</summary>
internal sealed record ChangedHunk(int NewStart, int NewCount);

/// <summary>
/// Typed repository facts consumed by product decisions (target selection, changed-line attribution, checkpoint identity,
/// autonomous base selection). Command construction, process execution and output decoding belong to
/// <see cref="GitRepositoryAdapter"/>; tests supply independently specified facts directly and never reproduce Git semantics.
/// Reference lookups return an empty string when the reference does not resolve; invalid requests throw instead.
/// </summary>
internal sealed record RepositoryBoundary(
    Func<string> Head,
    Func<IReadOnlyList<RepositoryPathStatus>> Status,
    Func<string, string> MergeBase,
    Func<string, IReadOnlyList<string>> PathsChangedSince,
    Func<string, string, IReadOnlyList<ChangedHunk>> Hunks,
    Func<string> Branch,
    Func<string> StagedIdentity,
    Func<string, bool> HasMergeBase,
    Func<string> RemoteHead,
    Func<string, string> ReferenceCommit
);

/// <summary>
/// Product policy for choosing the comparison base of an autonomous feature-branch gate, built only from typed facts.
/// The remote default is origin/HEAD when it resolves; otherwise the single resolvable origin/main or origin/master.
/// Absence and ambiguity both return no base, which makes the gate fail closed.
/// </summary>
internal static class RepositoryReferences
{
    internal static string DefaultBase(RepositoryBoundary repository)
    {
        string symbolic = repository.RemoteHead();

        if (symbolic.StartsWith("origin/", StringComparison.Ordinal)
            && repository.ReferenceCommit("refs/remotes/" + symbolic).Length > 0)
        {
            return symbolic;
        }

        string[] remote = new[] { "origin/main", "origin/master" }
            .Where(
                reference => repository.ReferenceCommit(reference + "^{commit}").Length > 0
            )
            .ToArray();

        return remote.Length == 1 ? remote[0] : "";
    }
}

/// <summary>
/// The real Git adapter: builds the Git commands, runs them through the explicit runner, and decodes their output into
/// typed facts. Unborn HEAD, missing Git and invalid refs keep their distinct outcomes: unborn is the value "UNBORN",
/// a missing executable throws (<see cref="System.ComponentModel.Win32Exception"/>), and an invalid reference raises
/// <see cref="ProductException"/>.
/// </summary>
internal static class GitRepositoryAdapter
{
    private static readonly Regex HunkPattern = new(
        @"(?m)^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@",
        RegexOptions.Compiled
    );

    internal static RepositoryBoundary For(GitCommandRunner git, string root) => new(
        Head: () => ReadHead(git, root),
        Status: () => ReadStatus(git, root),
        MergeBase: reference => ReadMergeBase(git, root, reference),
        PathsChangedSince: merge => ReadPathsChangedSince(git, root, merge),
        Hunks: (reference, relative) => ReadHunks(git, root, reference, relative),
        Branch: () => Output(git, root, "branch", "--show-current"),
        StagedIdentity: () => Output(git, root, "diff", "--cached", "--binary"),
        HasMergeBase: reference => Invoke(git, root, ["merge-base", reference, "HEAD"]).ExitCode == 0,
        RemoteHead: () => Output(git, root, "symbolic-ref", "--short", "refs/remotes/origin/HEAD"),
        ReferenceCommit: specification => Output(git, root, "rev-parse", "--verify", specification)
    );

    /// <summary>
    /// The only place a Git process start failure is classified: a missing or unstartable executable is the environment
    /// condition (exit 4), distinct from a failed Git command, which callers interpret from its exit status.
    /// </summary>
    private static ExternalCommandResult Invoke(
        GitCommandRunner git,
        string root,
        IReadOnlyList<string> arguments
    )
    {
        try
        {
            return git(root, arguments);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            throw new EnvironmentException("Git is unavailable.");
        }
    }

    private static string Run(
        GitCommandRunner git,
        string root,
        params string[] arguments
    )
    {
        ExternalCommandResult result = Invoke(git, root, arguments);

        if (result.ExitCode != 0)
        {
            throw new IOException(result.StandardError);
        }

        return result.StandardOutput;
    }

    /// <summary>Non-throwing lookup: a failed reference or query yields an empty fact rather than a process error.</summary>
    private static string Output(
        GitCommandRunner git,
        string root,
        params string[] arguments
    )
    {
        ExternalCommandResult result = Invoke(git, root, arguments);

        return result.ExitCode == 0 ? result.StandardOutput.Trim() : "";
    }

    private static string ReadHead(GitCommandRunner git, string root)
    {
        try
        {
            return Run(git, root, "rev-parse", "--verify", "HEAD").Trim();
        }
        catch (IOException e) when (
            e.Message.Contains("Needed a single revision", StringComparison.Ordinal)
                || e.Message.Contains("unknown revision", StringComparison.Ordinal)
        )
        {
            return "UNBORN";
        }
    }

    private static string ReadMergeBase(
        GitCommandRunner git,
        string root,
        string reference
    )
    {
        try
        {
            return Run(git, root, "merge-base", reference, "HEAD").Trim();
        }
        catch (IOException)
        {
            throw new ProductException($"Git ref '{reference}' is invalid or has no merge base with HEAD.");
        }
    }

    private static IReadOnlyList<RepositoryPathStatus> ReadStatus(GitCommandRunner git, string root)
    {
        string[] entries = Run(git, root, "status", "--porcelain", "-z", "--untracked-files=all").Split(
            '\0',
            StringSplitOptions.RemoveEmptyEntries
        );

        List<RepositoryPathStatus> status = new();

        for (int i = 0; i < entries.Length; i++)
        {
            string entry = entries[i];

            if (entry.Length < 4)
            {
                continue;
            }

            bool deleted = entry.StartsWith(" D", StringComparison.Ordinal)
                || entry.StartsWith("D ", StringComparison.Ordinal);

            string relative = entry[3..];

            if (!deleted
                && (entry.StartsWith("R", StringComparison.Ordinal) || entry.StartsWith("C", StringComparison.Ordinal)))
            {
                i++;
            }

            status.Add(new RepositoryPathStatus(relative, entry.StartsWith("??", StringComparison.Ordinal), deleted));
        }

        return status;
    }

    private static IReadOnlyList<string> ReadPathsChangedSince(
        GitCommandRunner git,
        string root,
        string merge
    ) =>
        Run(git, root, "diff", "--name-only", "--no-renames", "--diff-filter=ACMRTUXB", "-z", merge, "--")
            .Split(
                '\0',
                StringSplitOptions.RemoveEmptyEntries
            );

    private static IReadOnlyList<ChangedHunk> ReadHunks(
        GitCommandRunner git,
        string root,
        string reference,
        string relative
    )
    {
        string diff = Run(git, root, "diff", "--no-ext-diff", "--unified=0", reference, "--", relative);
        List<ChangedHunk> hunks = new();

        foreach (Match match in HunkPattern.Matches(diff))
        {
            int start = int.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);

            int count = match.Groups[4].Success
                ? int.Parse(match.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture)
                : 1;

            hunks.Add(new ChangedHunk(start, count));
        }

        return hunks;
    }
}
