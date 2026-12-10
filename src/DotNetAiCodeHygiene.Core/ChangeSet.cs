using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DotNetAiCodeHygiene.Core;

/// <summary>One-based inclusive-start line range. A zero count is a boundary after line <see cref="Start"/> (0 is before the first line), never an included line.</summary>
internal readonly record struct LineRange(int Start, int Count)
{
    internal int EndExclusive => Start + Count;

    /// <summary>True when a non-empty range intersects the one-based inclusive line interval.</summary>
    internal bool Overlaps(int first, int lastInclusive) =>
        Count > 0
            && Start <= lastInclusive
            && first < EndExclusive;
}

/// <summary>One zero-context hunk with both sides' ranges and the exact removed and added lines (without the patch marker).</summary>
internal sealed record ChangeHunk(
    LineRange Old,
    LineRange New,
    IReadOnlyList<string> RemovedLines,
    IReadOnlyList<string> AddedLines
);

internal enum ChangeKind
{
    Added, Modified, Deleted, Other
}

/// <summary>
/// The net change of one repository path between the exact base commit and the current working source. Renames are not
/// detected: a rename is a deletion of the old path plus an addition of the new path. Mode-only, type and binary changes
/// carry no hunks and are <see cref="ChangeKind.Other"/> or hunk-less <see cref="ChangeKind.Modified"/>.
/// </summary>
internal sealed record SourceChange(
    string Path,
    ChangeKind Kind,
    IReadOnlyList<ChangeHunk> Hunks,
    bool Untracked = false
)
{
    /// <summary>True when the current file content differs textually from the base (or the file is new).</summary>
    internal bool HasTextualChange =>
        Kind == ChangeKind.Added
            || (Kind == ChangeKind.Modified && Hunks.Count > 0);
}

/// <summary>The consolidated, command-scoped change model for one differential scan. An empty set is a valid clean delta.</summary>
internal sealed record ChangeSet(string BaseCommit, IReadOnlyList<SourceChange> Files)
{
    private readonly Lazy<IReadOnlyDictionary<string, SourceChange>> index = new(
        () => Files.ToDictionary(file => file.Path, StringComparer.Ordinal)
    );

    internal bool IsEmpty => Files.Count == 0;

    internal SourceChange? Find(string path) => index.Value.GetValueOrDefault(path);
}

/// <summary>Parser for one repository-wide zero-context Git patch. Malformed output throws instead of silently dropping changes.</summary>
internal static partial class GitPatchParser
{
    internal sealed record Section(
        string? OldPath,
        string? NewPath,
        IReadOnlyList<ChangeHunk> Hunks
    )
    {
        internal string Path => NewPath ?? OldPath ?? "";
    }

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")]
    private static partial Regex HunkHeader();

    internal static IReadOnlyList<Section> Parse(string patch)
    {
        string[] lines = patch.Split('\n');
        int count = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        List<Section> sections = new();
        string? oldPath = null, newPath = null;
        bool haveMarkers = false;
        List<ChangeHunk>? hunks = null;

        for (int i = 0; i < count; i++)
        {
            string line = lines[i];

            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Flush();
                continue;
            }

            if (line.StartsWith("--- ", StringComparison.Ordinal) && hunks is null)
            {
                oldPath = MarkerPath(line[4..], "a/");
                haveMarkers = true;
                continue;
            }

            if (line.StartsWith("+++ ", StringComparison.Ordinal) && hunks is null)
            {
                newPath = MarkerPath(line[4..], "b/");
                hunks = [];
                continue;
            }

            Match header = HunkHeader().Match(line);

            if (header.Success && hunks is not null)
            {
                int oldStart = Number(header.Groups[1]), oldCount = header.Groups[2].Success
                    ? Number(header.Groups[2])
                    : 1;

                int newStart = Number(header.Groups[3]), newCount = header.Groups[4].Success
                    ? Number(header.Groups[4])
                    : 1;

                List<string> removed = new();
                List<string> added = new();
                int oldLeft = oldCount, newLeft = newCount;

                while (oldLeft > 0 || newLeft > 0)
                {
                    if (++i >= count)
                    {
                        throw new ProductException("Git patch ended inside a hunk; the change model is incomplete.");
                    }

                    string body = lines[i];

                    if (body.StartsWith('\\'))
                    {
                        continue;
                    }

                    if (body.StartsWith('-') && oldLeft > 0)
                    {
                        removed.Add(body[1..]);
                        oldLeft--;
                    }
                    else if (body.StartsWith('+') && newLeft > 0)
                    {
                        added.Add(body[1..]);
                        newLeft--;
                    }
                    else if (body.StartsWith(' ')
                        && oldLeft > 0
                        && newLeft > 0)
                    {
                        oldLeft--;
                        newLeft--;
                    }
                    else
                    {
                        throw new ProductException(
                            "Git patch hunk does not match its declared line counts; the change model is incomplete."
                        );
                    }
                }

                while (i + 1 < count && lines[i + 1].StartsWith('\\'))
                {
                    i++;
                }

                hunks.Add(
                    new ChangeHunk(new LineRange(oldStart, oldCount), new LineRange(newStart, newCount), removed, added)
                );
            }
        }

        Flush();
        return sections;

        void Flush()
        {
            if (haveMarkers && hunks is not null)
            {
                sections.Add(new Section(oldPath, newPath, hunks));
            }

            oldPath = null;
            newPath = null;
            haveMarkers = false;
            hunks = null;
        }
    }

    private static int Number(Group group) => int.Parse(group.Value, CultureInfo.InvariantCulture);

    private static string? MarkerPath(string text, string prefix)
    {
        string value = text.TrimEnd('\r');

        if (value.EndsWith('\t'))
        {
            value = value.TrimEnd('\t');
        }

        if (value == "/dev/null")
        {
            return null;
        }

        value = Unquote(value);

        if (!value.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new ProductException($"Git patch path marker '{text}' has an unexpected prefix.");
        }

        return value[prefix.Length..];
    }

    /// <summary>Decodes a Git C-quoted path; octal escapes are raw UTF-8 bytes, not code points.</summary>
    internal static string Unquote(string value)
    {
        if (value.Length < 2
            || value[0] != '"'
            || value[^1] != '"')
        {
            return value;
        }

        List<byte> bytes = new();

        for (int i = 1; i < value.Length - 1; i++)
        {
            char c = value[i];

            if (c != '\\')
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
                continue;
            }

            if (++i >= value.Length - 1)
            {
                throw new ProductException("Git quoted path ends inside an escape.");
            }

            char e = value[i];

            if (e is >= '0' and <= '7')
            {
                int digits = 1, octal = e - '0';

                while (digits < 3
                    && i + 1 < value.Length - 1
                    && value[i + 1] is >= '0' and <= '7')
                {
                    octal = octal * 8 + (value[++i] - '0');
                    digits++;
                }

                bytes.Add((byte)octal);
                continue;
            }

            bytes.Add(
                e switch
                {
                    'a' => 7,
                    'b' => 8,
                    'f' => 12,
                    'n' => 10,
                    'r' => 13,
                    't' => 9,
                    'v' => 11,
                    '"' => (byte)'"',
                    '\\' => (byte)'\\',
                    _ => throw new ProductException($"Git quoted path has an unknown escape '\\{e}'.")
                }
            );
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }
}

/// <summary>
/// Acquires the change model with a constant number of Git processes: one commit lookup, one raw inventory, one zero-context
/// patch and one untracked inventory, independent of the number of changed files. Renames are disabled on purpose.
/// </summary>
internal static class GitChangeReader
{
    internal static ChangeSet Read(
        GitCommandRunner git,
        string root,
        string reference
    )
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new ArgumentException("--base requires a local commit, branch, tag or other Git ref.");
        }

        string commit = Run(
            git,
            root,
            ["rev-parse", "--verify", "--end-of-options", reference + "^{commit}"],
            reference
        ).Trim();

        if (commit.Length < 40)
        {
            throw new ProductException($"Git ref '{reference}' did not resolve to a commit.");
        }

        string raw = Run(
            git,
            root,
            ["diff", "--no-ext-diff", "--no-textconv", "--no-color", "--no-renames", "--raw", "-z", commit, "--"]
        );

        string patch = Run(
            git,
            root,
            [
                "-c",
                "core.quotePath=true",
                "diff",
                "--no-ext-diff",
                "--no-textconv",
                "--no-color",
                "--no-renames",
                "--unified=0",
                "--src-prefix=a/",
                "--dst-prefix=b/",
                commit,
                "--"
            ]
        );

        string untracked = Run(git, root, ["ls-files", "--others", "--exclude-standard", "-z"]);

        Dictionary<string, char> statuses = new(StringComparer.Ordinal);
        string[] tokens = raw.Split('\0', StringSplitOptions.RemoveEmptyEntries);

        for (int i = 0; i < tokens.Length; i++)
        {
            if (tokens[i][0] != ':' || i + 1 >= tokens.Length)
            {
                throw new ProductException("Git raw inventory is malformed; the change model is incomplete.");
            }

            string[] meta = tokens[i].Split(' ');

            statuses[SafePath(tokens[++i])] = meta[^1][0];
        }

        Dictionary<string, GitPatchParser.Section> sections = new(StringComparer.Ordinal);

        foreach (GitPatchParser.Section section in GitPatchParser.Parse(patch))
        {
            string path = SafePath(section.Path);

            if (!statuses.ContainsKey(path) || !sections.TryAdd(path, section))
            {
                throw new ProductException(
                    $"Git patch and raw inventory disagree about '{path}'; the change model is incomplete."
                );
            }
        }

        Dictionary<string, SourceChange> files = new(StringComparer.Ordinal);

        foreach ((string path, char status) in statuses)
        {
            IReadOnlyList<ChangeHunk> hunks = sections.TryGetValue(path, out var section) ? section.Hunks : [];

            ChangeKind kind = status switch
            {
                'A' => ChangeKind.Added,
                'D' => ChangeKind.Deleted,
                'M' => ChangeKind.Modified,
                _ => ChangeKind.Other
            };

            files[path] = new SourceChange(path, kind, hunks);
        }

        foreach (string entry in untracked.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            string path = SafePath(entry);
            bool source = path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

            IReadOnlyList<string> current = source
                ? ReadLines(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)))
                : [];

            if (files.TryGetValue(path, out SourceChange? tracked))
            {
                // Staged deletion with a recreated working file: the net state is a replacement of the base content.
                if (tracked.Kind != ChangeKind.Deleted)
                {
                    continue;
                }

                IReadOnlyList<string> removed = tracked.Hunks.SelectMany(hunk => hunk.RemovedLines).ToArray();

                files[path] = new SourceChange(
                    path,
                    ChangeKind.Modified,
                    [
                        new ChangeHunk(
                            new LineRange(removed.Count == 0 ? 0 : 1, removed.Count),
                            new LineRange(current.Count == 0 ? 0 : 1, current.Count),
                            removed,
                            current
                        )
                    ],
                    Untracked: true
                );

                continue;
            }

            IReadOnlyList<ChangeHunk> added = current.Count == 0
                ? []
                : [new ChangeHunk(new LineRange(0, 0), new LineRange(1, current.Count), [], current)];

            files[path] = new SourceChange(path, ChangeKind.Added, added, Untracked: true);
        }

        return new ChangeSet(commit, files.Values.OrderBy(file => file.Path, StringComparer.Ordinal).ToArray());
    }

    private static IReadOnlyList<string> ReadLines(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        string text = File.ReadAllText(path);

        if (text.Length == 0)
        {
            return [];
        }

        string[] lines = text.Split('\n');

        if (lines[^1].Length == 0)
        {
            lines = lines[..^1];
        }

        return lines;
    }

    private static string SafePath(string path)
    {
        if (path.Length == 0
            || Path.IsPathRooted(path)
            || path.Split('/').Any(segment => segment == ".."))
        {
            throw new ProductException($"Git reported an unsafe repository path '{path}'.");
        }

        return path;
    }

    private static string Run(
        GitCommandRunner git,
        string root,
        string[] arguments,
        string? reference = null
    )
    {
        ExternalCommandResult result;

        try
        {
            result = git(root, arguments);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            throw new EnvironmentException("Git is unavailable.");
        }

        if (result.ExitCode == 0)
        {
            return result.StandardOutput;
        }

        if (reference is not null)
        {
            throw new ProductException($"Git ref '{reference}' does not resolve to a local commit.");
        }

        string detail = result.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "no diagnostic";

        throw new ProductException(
            $"Git '{arguments.First(argument => !argument.StartsWith('-') && argument != "core.quotePath=true")}' failed: {detail}"
        );
    }
}
