namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Independently scripted repository facts for one controlled Unit-test repository root. The test declares each fact it
/// means the repository to report (HEAD, branch, staged identity, working-tree entries, references, related history, changed
/// paths and hunks); the product then reads them through the same <see cref="RepositoryBoundary"/> contract production uses.
/// Nothing here constructs Git commands, walks history or derives one fact from another. Files on disk stay real.
/// </summary>
internal sealed class ScriptedRepository
{
    private readonly List<RepositoryPathStatus> status = [];
    private readonly Dictionary<string, string> references = new(StringComparer.Ordinal);
    private readonly HashSet<string> related = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> changedSince = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Reference, string Path), ChangedHunk[]> hunks = new();
    private string head = "UNBORN";
    private string branch = "main";

    private ScriptedRepository(string root) => Root = root;

    /// <summary>A repository with one committed checkpoint on <paramref name="branch"/>: the state most workflows start from.</summary>
    internal static ScriptedRepository Committed(string root, string branch = "main")
    {
        ScriptedRepository repository = new(root)
        {
            branch = branch
        };

        repository.Checkpoint("c0");
        return repository;
    }

    /// <summary>A repository with an unborn HEAD and no references: Git reports HEAD as "UNBORN" for it.</summary>
    internal static ScriptedRepository Unborn(string root) => new(root);

    internal string Root
    {
        get;
    }

    internal string Head => head;

    internal string Branch => branch;

    /// <summary>Commits everything: HEAD moves to <paramref name="commit"/>, the branch reference follows it, the worktree and index become clean.</summary>
    internal ScriptedRepository Checkpoint(string commit)
    {
        head = commit;
        references[branch] = commit;
        status.Clear();
        return this;
    }

    internal ScriptedRepository OnBranch(string name)
    {
        branch = name;

        if (head != "UNBORN")
        {
            references[name] = head;
        }

        return this;
    }

    internal ScriptedRepository Modify(string path) => Track(path, untracked: false, deleted: false);

    internal ScriptedRepository AddUntracked(string path) => Track(path, untracked: true, deleted: false);

    internal ScriptedRepository Delete(string path) => Track(path, untracked: false, deleted: true);

    internal ScriptedRepository Stage(string indexIdentity)
    {
        Staged = indexIdentity;
        return this;
    }

    internal string Staged { get; private set; } = "";

    internal ScriptedRepository RemoteHeadIs(string symbolicReference)
    {
        RemoteHead = symbolicReference;
        return this;
    }

    internal string RemoteHead { get; private set; } = "";

    /// <summary>Declares a reference that resolves to <paramref name="commit"/>, such as <c>origin/main</c>.</summary>
    internal ScriptedRepository Reference(string name, string commit)
    {
        references[name] = commit;
        return this;
    }

    /// <summary>Declares that the named reference shares history with HEAD, so it has a merge base.</summary>
    internal ScriptedRepository Related(string reference)
    {
        related.Add(reference);
        return this;
    }

    /// <summary>Declares the paths that differ between the merge base of <paramref name="reference"/> and the worktree.</summary>
    internal ScriptedRepository ChangedSince(string reference, params string[] paths)
    {
        changedSince[Key(reference)] = paths;
        return this;
    }

    /// <summary>Declares the changed hunks of <paramref name="path"/> against <paramref name="reference"/>.</summary>
    internal ScriptedRepository Hunk(
        string reference,
        string path,
        params ChangedHunk[] values
    )
    {
        hunks[(Key(reference), path)] = values;
        return this;
    }

    /// <summary>The product asks for changes by the merge-base commit, so declarations made by reference name are keyed by that commit.</summary>
    private string Key(string reference)
    {
        string commit = Resolve(reference);

        return commit.Length > 0 ? commit : reference;
    }

    /// <summary>The typed boundary the product reads. Evaluated lazily so each read observes the current scripted state.</summary>
    internal RepositoryBoundary Boundary => new(
        Head: () => head,
        Status: () => status.ToArray(),
        MergeBase: MergeBase,
        PathsChangedSince: merge => changedSince.TryGetValue(Key(merge), out string[]? paths)
            ? paths
            : Array.Empty<string>(),
        Hunks: (reference, path) => hunks.TryGetValue((Key(reference), path), out ChangedHunk[]? values)
            ? values
            : Array.Empty<ChangedHunk>(),
        Branch: () => branch,
        StagedIdentity: () => Staged,
        HasMergeBase: reference => Resolve(reference).Length > 0 && related.Contains(reference),
        RemoteHead: () => RemoteHead,
        ReferenceCommit: Resolve
    );

    private string MergeBase(string reference)
    {
        if (Resolve(reference).Length == 0 || !related.Contains(reference))
        {
            throw new DotNetAiCodeHygiene.Core.ProductException(
                $"Git ref '{reference}' is invalid or has no merge base with HEAD."
            );
        }

        return Resolve(reference);
    }

    /// <summary>Resolves a specification the way the adapter asks for it: <c>name^{commit}</c>, <c>refs/remotes/name</c> or a bare name.</summary>
    private string Resolve(string specification)
    {
        string name = specification.EndsWith("^{commit}", StringComparison.Ordinal)
            ? specification[..^"^{commit}".Length]
            : specification;

        if (name == "HEAD")
        {
            return head == "UNBORN" ? "" : head;
        }

        if (name.StartsWith("refs/remotes/", StringComparison.Ordinal))
        {
            name = name["refs/remotes/".Length..];
        }

        return references.TryGetValue(name, out string? commit) ? commit : "";
    }

    private ScriptedRepository Track(
        string path,
        bool untracked,
        bool deleted
    )
    {
        status.RemoveAll(entry => entry.Path == path);
        status.Add(new RepositoryPathStatus(path, untracked, deleted));
        return this;
    }
}
