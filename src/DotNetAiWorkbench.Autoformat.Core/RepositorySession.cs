using System.Xml.Linq;
using DotNetAiWorkbench.ExecutionMetrics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>Command-scoped owner for repository targets, the effective document index and shared Roslyn project context.</summary>
internal sealed class RepositorySession : IDisposable
{
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
    private readonly Lazy<MSBuildWorkspace> workspace;
    private readonly Lazy<Project[]> projects;
    private readonly Lazy<Dictionary<string, (Project Project, Document Document)[]>> ownerIndex;
    private readonly Lazy<RepositoryInventory> inventory;
    private readonly ExecutionScope scope;
    private readonly HashSet<string> pruned;

    /// <summary>The single pruned walk of the repository: C# candidates and SDK project candidates, both sorted ordinally.</summary>
    private sealed record RepositoryInventory(string[] Sources, string[] ProjectFiles);

    /// <summary>
    /// One C# discovery policy for every mode: .git, bin, obj and node_modules are pruned (an installed JavaScript package tree is never a
    /// project source), so standalone formatting and Hygiene's C# delegation discover the same sources.
    /// </summary>
    internal RepositorySession(string root, ExecutionScope? scope = null)
    {
        Root = Path.GetFullPath(root);
        this.scope = scope ?? ExecutionInvocation.Disabled.Root;
        pruned = new(StringComparer.OrdinalIgnoreCase) { ".git", "bin", "obj", "node_modules" };
        workspace = new Lazy<MSBuildWorkspace>(CreateWorkspace, LazyThreadSafetyMode.ExecutionAndPublication);
        inventory = new Lazy<RepositoryInventory>(BuildInventory, LazyThreadSafetyMode.ExecutionAndPublication);
        projects = new Lazy<Project[]>(LoadProjects, LazyThreadSafetyMode.ExecutionAndPublication);
        ownerIndex = new Lazy<Dictionary<string, (Project Project, Document Document)[]>>(BuildOwnerIndex, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    internal static string FindRoot(string? cwd)
    {
        string directory = Path.GetFullPath(cwd ?? Environment.CurrentDirectory);

        while (!Directory.Exists(Path.Combine(directory, ".git")) && !File.Exists(Path.Combine(directory, ".git")))
        {
            directory = Directory.GetParent(directory)?.FullName ?? throw new ProductException("Current directory is not inside a Git repository.");
        }

        return directory;
    }

    internal string Root { get; }
    internal MSBuildWorkspace Workspace => workspace.Value;
    internal IReadOnlyList<Project> Projects => projects.Value;

    /// <summary>
    /// Resolves C# source targets. With no paths, every inventoried source is a target. Explicit inputs are validated first (containment,
    /// reparse points and existence), so a rejected input never starts a walk. Explicit files are resolved directly; selected folders are
    /// normalized into disjoint scopes (see <see cref="SourcesBeneath"/>).
    /// </summary>
    internal string[] ResolveTargets(string[] paths)
    {
        IEnumerable<string> files;

        if (paths.Length == 0)
        {
            files = inventory.Value.Sources;
        }
        else
        {
            var explicitFiles = new List<string>();
            var directories = new List<string>();

            foreach (string raw in paths)
            {
                string full = Path.GetFullPath(Path.IsPathRooted(raw) ? raw : Path.Combine(Root, raw));

                if (!WithinRoot(full))
                {
                    throw new ProductException("Target is outside the repository.");
                }

                // A lexical path inside the root can still reach outside it through a symbolic link or junction; reject before any read.
                if (ReachesThroughReparsePoint(full))
                {
                    throw new ProductException($"Target is or is below a symbolic link or junction and is not followed: {raw}");
                }

                if (File.Exists(full))
                {
                    if (!full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ProductException($"Unsupported explicit file: {raw}");
                    }

                    explicitFiles.Add(full);
                }
                else if (Directory.Exists(full))
                {
                    directories.Add(full);
                }
                else
                {
                    throw new ProductException($"Target does not exist: {raw}");
                }
            }

            files = explicitFiles.Concat(SourcesBeneath(directories));
        }

        string[] resolved = files.Select(Path.GetFullPath).Distinct(PathComparer)
            .Where(File.Exists).Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !Excluded(p) && !GeneratedSource(p))
            .Order(StringComparer.Ordinal).ToArray();
        scope.AddCount("candidateFiles", resolved.Length);
        return resolved;
    }

    /// <summary>
    /// The C# sources beneath the selected folders. Excluded folders (for example an installed node_modules subtree) are skipped before any
    /// walk. A folder covered by another selected ancestor is dropped, using a separator boundary, so overlapping selections never walk the same
    /// subtree twice. Selecting the repository root uses the single inventory and never starts a separate root walk.
    /// </summary>
    private IEnumerable<string> SourcesBeneath(List<string> directories)
    {
        var scopes = new List<string>();
        foreach (string directory in directories.Select(directory => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))).Distinct(PathComparer).OrderBy(d => d.Length).ThenBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            if (Excluded(directory)) { continue; }
            if (scopes.Any(ancestor => IsBeneath(directory, ancestor))) { continue; }
            scopes.Add(directory);
        }

        if (scopes.Any(scope => PathComparer.Equals(scope, Root))) { return inventory.Value.Sources; }
        return scopes.SelectMany(WalkSourcesBeneath).ToArray();
    }

    /// <summary>Whether a full path is strictly below an ancestor directory, compared with Windows path semantics and a separator boundary.</summary>
    private static bool IsBeneath(string path, string ancestor) => path.StartsWith(ancestor + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>The C# sources beneath one folder: a pruned walk of that subtree only, recorded as its own discovery span.</summary>
    private string[] WalkSourcesBeneath(string directory)
    {
        using ExecutionScope walk = scope.Child("directoryDiscovery");
        var sources = new List<string>();
        long directories = 0, files = 0;
        Walk(Path.GetFullPath(directory), (file, isProject) => { if (!isProject) { sources.Add(file); } }, ref directories, ref files);
        walk.AddWorkload("directoriesTraversed", directories);
        walk.AddWorkload("filesEnumerated", files);
        walk.Finish(ExecutionOutcome.Complete);
        return sources.ToArray();
    }

    /// <summary>
    /// The one pruned walk of the repository for this command. Pruned directories are never descended into, reparse points are not
    /// traversed, and traversal volume is recorded as workload so repeated discovery is observable.
    /// </summary>
    private RepositoryInventory BuildInventory()
    {
        using ExecutionScope walk = scope.Child("repositoryInventory");
        var sources = new List<string>();
        var projectFiles = new List<string>();
        long directories = 0, files = 0;
        Walk(Root, (file, isProject) => { if (isProject) { projectFiles.Add(file); } else { sources.Add(file); } }, ref directories, ref files);
        walk.AddWorkload("directoriesTraversed", directories);
        walk.AddWorkload("filesEnumerated", files);
        walk.AddCount("sourceCandidates", sources.Count);
        walk.AddCount("projectCandidates", projectFiles.Count);
        walk.Finish(ExecutionOutcome.Complete);
        return new RepositoryInventory(sources.Order(StringComparer.Ordinal).ToArray(), projectFiles.Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>Visits the C# sources and SDK project candidates under a start directory, skipping pruned folders and reparse points.</summary>
    private void Walk(string start, Action<string, bool> visit, ref long directories, ref long files)
    {
        var pending = new Stack<string>();
        pending.Push(start);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            directories++;
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                files++;
                string extension = Path.GetExtension(file);
                bool isSource = extension.Equals(".cs", StringComparison.OrdinalIgnoreCase);
                bool isProject = extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase);
                // Symbolic links and other reparse points are never inventoried, so they are neither read nor evaluated.
                if ((isSource || isProject) && !IsReparsePoint(file)) { visit(file, isProject); }
            }

            foreach (string child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
            {
                if (pruned.Contains(Path.GetFileName(child))) { continue; }
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) { continue; }
                pending.Push(child);
            }
        }
    }

    private static bool GeneratedSource(string path)
    {
        string file = Path.GetFileName(path);
        if (file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)) { return true; }
        using var reader = new StreamReader(path);
        for (int line = 0; line < 5 && reader.ReadLine() is string text; line++)
        {
            if (text.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        return false;
    }

    /// <summary>
    /// Assigns each target to one effective owner. An explicitly named file first uses its nearest SDK project, so only the
    /// projects a selected file needs are opened. Every other target, and any explicit file that the nearest project does not
    /// include, uses the one shared effective document index (built only when such a target exists).
    /// </summary>
    internal Dictionary<string, (Project Project, Document Document)> AssignTargets(string[] targets, string[] inputPaths)
    {
        var directlyTargeted = inputPaths.Select(ResolveInput).Where(File.Exists).ToHashSet(PathComparer);
        var assigned = new Dictionary<string, (Project Project, Document Document)>(PathComparer);

        foreach (string target in targets)
        {
            if (directlyTargeted.Contains(target) && TryAssignNearestProject(target, out var nearest))
            {
                assigned[target] = nearest;
            }
        }

        string[] unresolved = targets.Where(target => !assigned.ContainsKey(target)).ToArray();
        if (unresolved.Length > 0)
        {
            var index = ownerIndex.Value;
            foreach (string path in unresolved)
            {
                if (!index.TryGetValue(path, out var owners) || owners.Length == 0)
                {
                    if (directlyTargeted.Contains(path))
                    {
                        throw new ProductException($"C# file is not included by a discoverable SDK-style project: {Relative(path)}");
                    }

                    continue;
                }
                assigned[path] = owners[0];
            }
        }

        scope.AddCount("assignedFiles", assigned.Count);
        return assigned;
    }

    /// <summary>
    /// Nearest-project owner of one explicit file: the first SDK-style project in the closest directory that has any project,
    /// walking upward within the repository. Returns false when that project does not include the file (linked, removed or
    /// unusual layouts), so the complete index decides.
    /// </summary>
    private bool TryAssignNearestProject(string target, out (Project Project, Document Document) owner)
    {
        owner = default;
        string? directory = Path.GetDirectoryName(target);
        while (directory is not null && WithinRoot(directory))
        {
            string[] candidates = Directory.EnumerateFiles(directory, "*.csproj", SearchOption.TopDirectoryOnly)
                .Where(candidate => !IsReparsePoint(candidate))
                .Order(StringComparer.Ordinal).ToArray();
            if (candidates.Length > 0)
            {
                foreach (string projectPath in candidates)
                {
                    try
                    {
                        XDocument projectDocument = XDocument.Load(projectPath);
                        if (!SdkProjectDetection.IsSdkStyle(projectDocument)) { continue; }
                        // Reuse the project if it is already in the workspace: one evaluation per project per command.
                        Project? existing = Workspace.CurrentSolution.Projects.FirstOrDefault(p => Path.GetFullPath(p.FilePath ?? "").Equals(Path.GetFullPath(projectPath), StringComparison.OrdinalIgnoreCase));
                        // Open first, then read the solution: CurrentSolution must be captured after the open, not before it.
                        Project opened = existing ?? Workspace.OpenProjectAsync(projectPath).GetAwaiter().GetResult();
                        Project project = Workspace.CurrentSolution.GetProject(opened.Id)!;
                        Document? document = project.Documents.FirstOrDefault(candidate => candidate.FilePath is not null
                            && Path.GetFullPath(candidate.FilePath).Equals(target, StringComparison.OrdinalIgnoreCase));
                        if (document is not null)
                        {
                            owner = (project, document);
                            return true;
                        }
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        // Preserve the established full discovery/error path for unusual or linked-file project layouts.
                        break;
                    }
                }

                return false;
            }

            if (string.Equals(directory, Root, StringComparison.OrdinalIgnoreCase)) { break; }
            directory = Directory.GetParent(directory)?.FullName;
        }

        return false;
    }

    /// <summary>One index of normalized effective document paths to their candidate owners, ordered by preference.</summary>
    private Dictionary<string, (Project Project, Document Document)[]> BuildOwnerIndex()
    {
        var builder = new Dictionary<string, List<(Project Project, Document Document)>>(PathComparer);
        long documents = 0;
        foreach (Project project in Projects)
        {
            foreach (Document document in project.Documents)
            {
                if (document.FilePath is null) { continue; }
                documents++;
                string key = Path.GetFullPath(document.FilePath);
                if (!builder.TryGetValue(key, out var owners)) { builder[key] = owners = []; }
                owners.Add((project, document));
            }
        }

        scope.AddCount("effectiveDocuments", documents);
        return builder.ToDictionary(pair => pair.Key, pair => pair.Value
            .OrderBy(owner => Path.GetFullPath(owner.Project.FilePath ?? "").Length)
            .ThenBy(owner => Path.GetFullPath(owner.Project.FilePath ?? ""), StringComparer.Ordinal)
            .ToArray(), PathComparer);
    }

    /// <summary>Resolves a user-supplied path against the repository root, the same base used for explicit targets.</summary>
    private string ResolveInput(string raw) => Path.GetFullPath(Path.IsPathRooted(raw) ? raw : Path.Combine(Root, raw));

    private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    internal string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');
    internal bool WithinRoot(string path) => Path.GetFullPath(path).Equals(Root, StringComparison.OrdinalIgnoreCase)
        || Path.GetFullPath(path).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private bool Excluded(string path) => Path.GetRelativePath(Root, path).Split(Path.DirectorySeparatorChar).Any(pruned.Contains);

    /// <summary>True when the path, or any directory between it and the repository root, is a reparse point.</summary>
    private bool ReachesThroughReparsePoint(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null && current.Length > Root.Length; current = Path.GetDirectoryName(current))
        {
            if (!Path.Exists(current)) { continue; }
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) { return true; }
        }
        return false;
    }

    private MSBuildWorkspace CreateWorkspace()
    {
        using ExecutionScope creation = scope.Child("workspace.create");
        RoslynWorkspaceRegistration.EnsureRegistered();
        MSBuildWorkspace created = MSBuildWorkspace.Create(new Dictionary<string, string> { ["DesignTimeBuild"] = "true" });
        creation.Finish(ExecutionOutcome.Complete);
        return created;
    }

    private Project[] LoadProjects()
    {
        using ExecutionScope acquisition = scope.Child("projectAcquisition");
        var loadedProjects = new List<Project>();

        foreach (string path in inventory.Value.ProjectFiles)
        {
            try
            {
                XDocument document = XDocument.Load(path);

                if (!SdkProjectDetection.IsSdkStyle(document))
                {
                    continue;
                }

                Project? existing = Workspace.CurrentSolution.Projects.FirstOrDefault(p => Path.GetFullPath(p.FilePath ?? "").Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
                Project loaded = existing ?? Workspace.OpenProjectAsync(path).GetAwaiter().GetResult();
                loadedProjects.Add(Workspace.CurrentSolution.GetProject(loaded.Id)!);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new ProductException($"Unable to evaluate SDK-style project '{Relative(path)}': {e.Message}");
            }
        }

        acquisition.AddCount("projectsEvaluated", loadedProjects.Count);
        acquisition.Finish(ExecutionOutcome.Complete);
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
