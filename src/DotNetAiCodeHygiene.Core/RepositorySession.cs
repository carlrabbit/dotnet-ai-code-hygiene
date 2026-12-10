using System.Collections.Concurrent;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// Command-scoped owner of the lazily loaded Roslyn workspace, project compilations and shared analysis facts. Nothing is
/// persisted: the session and everything it caches end with the command.
/// </summary>
internal sealed class RepositorySession : IDisposable
{
    /// <summary>Repository-relative paths compare the way the host file system does.</summary>
    internal static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly Lazy<Workspace> workspace;
    private readonly Lazy<Project[]> projects;
    private readonly Lazy<IReadOnlyDictionary<string, Document[]>> documentsByPath;
    private readonly ConcurrentDictionary<ProjectId, Lazy<Compilation>> compilations = new();
    private readonly ConcurrentDictionary<object, Lazy<object>> facts = new();
    private readonly ConcurrentDictionary<object, int> factComputations = new();
    private readonly ProjectAcquisition acquisition;

    /// <summary>Creates a command-scoped session whose Roslyn projects come from the supplied dependencies.</summary>
    internal RepositorySession(string root, HygieneDependencies dependencies)
    {
        Root = Path.GetFullPath(root);
        Dependencies = dependencies;
        acquisition = dependencies.Projects;
        workspace = new Lazy<Workspace>(acquisition.CreateWorkspace, LazyThreadSafetyMode.ExecutionAndPublication);
        projects = new Lazy<Project[]>(LoadProjects, LazyThreadSafetyMode.ExecutionAndPublication);

        documentsByPath = new Lazy<IReadOnlyDictionary<string, Document[]>>(
            () => Projects.SelectMany(project => project.Documents)
                .Where(document => document.FilePath is not null)
                .GroupBy(
                    document => Relative(document.FilePath!),
                    PathComparer
                )
                .ToDictionary(
                    group => group.Key,
                    group => group.ToArray(),
                    PathComparer
                ),
            LazyThreadSafetyMode.ExecutionAndPublication
        );
    }

    internal HygieneDependencies Dependencies
    {
        get;
    }

    internal string Root
    {
        get;
    }

    internal Workspace Workspace => workspace.Value;

    internal IReadOnlyList<Project> Projects => projects.Value;

    internal bool HasProjects => projects.IsValueCreated;

    internal int CompilationCount => compilations.Count;

    internal int FactComputations(object key) => factComputations.GetValueOrDefault(key);

    internal static string FindRoot(string? cwd)
    {
        string directory = Path.GetFullPath(cwd ?? Environment.CurrentDirectory);

        while (!Directory.Exists(Path.Combine(directory, ".git")) && !File.Exists(Path.Combine(directory, ".git")))
        {
            directory = Directory.GetParent(directory)?.FullName ?? throw new ProductException(
                "Current directory is not inside a Git repository."
            );
        }

        return directory;
    }

    /// <summary>The documents loaded for one repository-relative path (more than one when projects link the same file).</summary>
    internal IReadOnlyList<Document> DocumentsAt(string relativePath) =>
        documentsByPath.Value.TryGetValue(relativePath, out Document[]? documents) ? documents : [];

    internal Compilation GetCompilation(Project project) => compilations.GetOrAdd(
        project.Id,
        _ => new Lazy<Compilation>(
            () => project.GetCompilationAsync().GetAwaiter().GetResult()
                ?? throw new ProductException(
                    $"Roslyn did not produce a compilation for '{Relative(project.FilePath ?? Root)}'."
                ),
            LazyThreadSafetyMode.ExecutionAndPublication
        )
    ).Value;

    internal T GetFact<T>(object key, Func<T> factory) where T : notnull =>
        (T)facts.GetOrAdd(
            key,
            _ => new Lazy<object>(
                () =>
                {
                    factComputations.AddOrUpdate(key, 1, static (_, count) => count + 1);
                    return factory();
                },
                LazyThreadSafetyMode.ExecutionAndPublication
            )
        ).Value;

    internal string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    internal bool WithinRoot(string path) =>
        Path.GetFullPath(path).Equals(Root, StringComparison.OrdinalIgnoreCase)
            || Path.GetFullPath(path).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private bool Excluded(string path) =>
        Path.GetRelativePath(Root, path).Split(Path.DirectorySeparatorChar).Any(
            x => x is ".git"
                or ".hygiene"
                or "bin"
                or "obj"
        );

    private Project[] LoadProjects()
    {
        List<Project> loadedProjects = new();
        Stack<string> pending = new();

        pending.Push(Root);

        while (pending.Count > 0)
        {
            string directory = pending.Pop();

            foreach (string path in Directory.EnumerateFiles(directory, "*.csproj", SearchOption.TopDirectoryOnly).Order(
                StringComparer.Ordinal
            ))
            {
                try
                {
                    if (!SdkProjectDetection.IsSdkStyle(XDocument.Load(path)))
                    {
                        continue;
                    }

                    Project? existing = Workspace.CurrentSolution.Projects.FirstOrDefault(
                        p => Path.GetFullPath(p.FilePath ?? "").Equals(
                            Path.GetFullPath(path),
                            StringComparison.OrdinalIgnoreCase
                        )
                    );

                    Project loaded = existing ?? acquisition.OpenProject(Workspace, path);

                    loadedProjects.Add(Workspace.CurrentSolution.GetProject(loaded.Id)!);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    throw new ProductException($"Unable to evaluate SDK-style project '{Relative(path)}': {e.Message}");
                }
            }

            foreach (string child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
            {
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0
                    && !Excluded(child)
                    && WithinRoot(child))
                {
                    pending.Push(child);
                }
            }
        }

        return loadedProjects.OrderBy(p => p.FilePath, StringComparer.Ordinal).ToArray();
    }

    public void Dispose()
    {
        if (workspace.IsValueCreated)
        {
            workspace.Value.Dispose();
        }
    }
}
