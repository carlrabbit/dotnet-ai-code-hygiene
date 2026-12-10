using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>One controlled project of a <see cref="Scenario"/>: its project file, sources (relative path to text) and referenced project files.</summary>
internal sealed record ScenarioProject(
    string ProjectFile,
    IReadOnlyDictionary<string, string> Sources,
    IReadOnlyList<string>? References = null,
    ControlledReferenceSet ReferenceSet = ControlledReferenceSet.Framework,
    string? AssemblyName = null
);

/// <summary>
/// A disposable repository whose projects are controlled Roslyn projects over real files, so Unit tests run the product's
/// rule execution and materialization unchanged without starting MSBuild or Git. A differential scan is driven by an explicit
/// <see cref="ChangeSet"/> built from the old and new text of a path, which the test states independently.
/// </summary>
internal sealed class Scenario : IDisposable
{
    private readonly ScenarioProject[] projects;

    private Scenario(string root, ScenarioProject[] projects)
    {
        Root = root;
        this.projects = projects;
    }

    internal string Root
    {
        get;
    }

    internal static Scenario Create(string source, string path = "src/Code.cs") =>
        Create(new ScenarioProject("src/App.csproj", new Dictionary<string, string> { [path] = source }));

    internal static Scenario Create(params ScenarioProject[] projects)
    {
        string root = ControlledDependencies.CreateRepository("hygiene-scenario");

        foreach (ScenarioProject project in projects)
        {
            WriteAll(
                root,
                project.ProjectFile,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            foreach ((string path, string text) in project.Sources)
            {
                WriteAll(root, path, text);
            }
        }

        return new Scenario(root, projects);
    }

    private static void WriteAll(
        string root,
        string relative,
        string text
    )
    {
        string full = Path.Combine(root, relative);

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    internal void Write(string relative, string text) => WriteAll(Root, relative, text);

    internal HygieneDependencies Dependencies() =>
        ControlledDependencies.Fixture(
            ControlledProjectGraph.Acquisition(
                projects.Select(
                    project => new ControlledProject(
                        Path.Combine(Root, project.ProjectFile),
                        project.Sources.Keys.Select(path => Path.Combine(Root, path)).ToArray(),
                        (project.References ?? []).Select(reference => Path.Combine(Root, reference)).ToArray(),
                        [],
                        project.ReferenceSet,
                        ControlledProjectGraph.SdkDebugConstants,
                        Nullable: true,
                        AssemblyName: project.AssemblyName
                    )
                ).ToArray()
            )
        );

    /// <summary>A full scan of the current source with the selected rules (all enabled rules when none are named).</summary>
    internal ScanResult Full(params string[] ruleIds) =>
        new HygieneScanner(Root, null, Dependencies()).Check(null, ruleIds);

    /// <summary>A differential scan of the current source against an explicit change model, bypassing Git.</summary>
    internal ScanResult Delta(ChangeSet changes, params string[] ruleIds)
    {
        IReadOnlyList<IRuleModule> selected = ruleIds.Length == 0
            ? RuleCatalog.Modules.Where(module => module.Descriptor.DefaultEnabled).ToArray()
            : RuleCatalog.Modules.Where(module => ruleIds.Contains(module.Descriptor.Id)).ToArray();

        using RepositorySession session = new(Root, Dependencies());
        RuleContext context = new(session, changes);

        RuleModuleExecution[] executions = selected.Select(
            module => new RuleModuleExecution(module.Descriptor, module.Evaluate(context))
        ).ToArray();

        return HygieneScanner.Materialize(
            context,
            "differential",
            changes.BaseCommit,
            selected.Select(module => module.Descriptor).ToArray(),
            [],
            executions,
            RuleCatalog.Modules
        );
    }

    /// <summary>A full scan that also reports how often each relationship family was enumerated over the loaded projects.</summary>
    internal (ScanResult Result, IReadOnlyDictionary<string, int> Enumerations) FullObserved(params string[] ruleIds)
    {
        IReadOnlyList<IRuleModule> selected = RuleCatalog.Modules.Where(
            module => ruleIds.Contains(module.Descriptor.Id)
        ).ToArray();

        using RepositorySession session = new(Root, Dependencies());
        RuleContext context = new(session);

        RuleModuleExecution[] executions = selected.Select(
            module => new RuleModuleExecution(module.Descriptor, module.Evaluate(context))
        ).ToArray();

        ScanResult result = HygieneScanner.Materialize(
            context,
            "full",
            null,
            selected.Select(module => module.Descriptor).ToArray(),
            [],
            executions,
            RuleCatalog.Modules
        );

        return (result, new Dictionary<string, int>(context.RelationshipEnumerations));
    }

    /// <summary>The change of one existing path edited from <paramref name="oldText"/> to its current text.</summary>
    internal SourceChange Modify(string path, string oldText) =>
        LineDiff.Modified(path, oldText, File.ReadAllText(Path.Combine(Root, path)));

    /// <summary>The change of a path that no longer exists: its whole old text is the removed hunk.</summary>
    internal static SourceChange Delete(string path, string oldText)
    {
        string[] removed = oldText.TrimEnd('\n').Split('\n');

        return new SourceChange(
            path,
            ChangeKind.Deleted,
            [new ChangeHunk(new LineRange(1, removed.Length), new LineRange(0, 0), removed, [])]
        );
    }

    internal static ChangeSet Set(params SourceChange[] files) => new("0000000000000000000000000000000000000000", files);

    /// <summary>The change model for one path edited from <paramref name="oldText"/> to its current text (one zero-context hunk).</summary>
    internal ChangeSet Edited(string path, string oldText) => new(
        "0000000000000000000000000000000000000000",
        [LineDiff.Modified(path, oldText, File.ReadAllText(Path.Combine(Root, path)))]
    );

    /// <summary>The change of a path that is new in the working tree: its whole current text is the added hunk.</summary>
    internal SourceChange Add(string path) => new(
        path,
        ChangeKind.Added,
        [LineDiff.WholeFile(File.ReadAllText(Path.Combine(Root, path)))],
        Untracked: true
    );

    internal ChangeSet Added(string path) => new(
        "0000000000000000000000000000000000000000",
        [
            new SourceChange(
                path,
                ChangeKind.Added,
                [LineDiff.WholeFile(File.ReadAllText(Path.Combine(Root, path)))],
                Untracked: true
            )
        ]
    );

    public void Dispose() => ControlledDependencies.DeleteTree(Root);
}

/// <summary>An independent minimal line diff: the common prefix and suffix are context and the rest is one hunk, as Git reports with zero context lines.</summary>
internal static class LineDiff
{
    private static string[] Lines(string text) =>
        text.Length == 0
            ? []
            : text.EndsWith('\n')
                ? text[..^1].Split('\n')
                : text.Split('\n');

    internal static ChangeHunk WholeFile(string text)
    {
        string[] added = Lines(text);

        return new ChangeHunk(new LineRange(0, 0), new LineRange(1, added.Length), [], added);
    }

    internal static SourceChange Modified(
        string path,
        string oldText,
        string newText
    )
    {
        string[] old = Lines(oldText), current = Lines(newText);
        int prefix = 0;

        while (prefix < old.Length
            && prefix < current.Length
            && old[prefix] == current[prefix])
        {
            prefix++;
        }

        int suffix = 0;

        while (suffix < old.Length - prefix
            && suffix < current.Length - prefix
            && old[^(suffix + 1)] == current[^(suffix + 1)])
        {
            suffix++;
        }

        string[] removed = old[prefix..(old.Length - suffix)], added = current[prefix..(current.Length - suffix)];

        ChangeHunk hunk = new(
            removed.Length == 0 ? new LineRange(prefix, 0) : new LineRange(prefix + 1, removed.Length),
            added.Length == 0 ? new LineRange(prefix, 0) : new LineRange(prefix + 1, added.Length),
            removed,
            added
        );

        return new SourceChange(path, ChangeKind.Modified, [hunk]);
    }
}
