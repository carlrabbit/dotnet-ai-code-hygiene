using System.Runtime.InteropServices;
using DotNetAiCodeHygiene.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>Which installed reference assemblies a controlled project compiles against.</summary>
internal enum ControlledReferenceSet
{
    /// <summary>The reference assemblies a plain net11.0 library compiles against.</summary>
    Framework,

    /// <summary>The framework set plus the ASP.NET Core reference assemblies used by MVC fixtures.</summary>
    AspNetCore,
}

/// <summary>
/// The intended description of one controlled Roslyn project. The test states the project's identity, its explicit source
/// and analyzer-configuration documents (real files), its project references, its preprocessor symbols and nullable setting, and
/// its reference set. Nothing here reads SDK XML or infers references from directory names.
/// </summary>
internal sealed record ControlledProject(
    string ProjectFile,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> AnalyzerConfigs,
    ControlledReferenceSet References = ControlledReferenceSet.Framework,
    IReadOnlyList<string>? DefineConstants = null,
    bool Nullable = false,
    string TargetFramework = ControlledReferences.DefaultTargetFramework,
    string? AssemblyName = null
);

/// <summary>
/// Immutable installed reference assemblies from the matching reference packs of the running runtime. Each list is a small,
/// named sufficient set (see <see cref="FrameworkAssemblies"/>); missing packs fail the test instead of silently falling back.
/// </summary>
internal static class ControlledReferences
{
    /// <summary>Framework reference assemblies sufficient for the analyzer, code-fix and profile fixtures.</summary>
    internal static readonly string[] FrameworkAssemblies =
    [
        "System.Runtime",
        "System.Collections",
        "System.Collections.Immutable",
        "System.Linq",
        "System.Linq.Expressions",
        "System.Memory",
        "System.Threading",
        "System.Threading.Tasks",
        "System.Threading.Tasks.Extensions",
        "System.Text.Json",
        "System.Text.RegularExpressions",
        "System.Console",
        "System.Runtime.InteropServices",
        "System.ComponentModel.Primitives",
        "System.ObjectModel",
        "System.Reflection.Primitives",
        "System.Globalization",
        "System.ComponentModel.Annotations",
        "netstandard",
        "Microsoft.CSharp",
    ];

    /// <summary>Additional ASP.NET Core reference assemblies needed to bind MVC attributes and binder types.</summary>
    internal static readonly string[] AspNetCoreAssemblies =
    [
        "Microsoft.AspNetCore.Mvc.Core",
        "Microsoft.AspNetCore.Mvc.Abstractions",
        "Microsoft.AspNetCore.Http.Abstractions",
        "Microsoft.AspNetCore.Http.Features",
        "Microsoft.AspNetCore.Routing.Abstractions",
        "Microsoft.Net.Http.Headers",
    ];

    /// <summary>The target framework of controlled projects unless a test states another one.</summary>
    internal const string DefaultTargetFramework = "net11.0";

    private static readonly Dictionary<(ControlledReferenceSet Set, string Framework), MetadataReference[]> Cache = [];
    private static readonly Lock CacheLock = new();

    /// <summary>The references of one set for one target framework, loaded once per process and immutable once returned.</summary>
    internal static IReadOnlyList<MetadataReference> For(ControlledReferenceSet set, string targetFramework = DefaultTargetFramework)
    {
        lock (CacheLock)
        {
            if (!Cache.TryGetValue((set, targetFramework), out MetadataReference[]? references))
            {
                references = Load(set, targetFramework);
                Cache[(set, targetFramework)] = references;
            }

            return references;
        }
    }

    /// <summary>
    /// The reference packs the SDK context resolves for the target framework: the dotnet installation that hosts the running SDK
    /// and runtime is searched for reference packs that provide <paramref name="targetFramework"/>. The newest version providing
    /// the target framework in every required pack is used; the runtime's own version is not assumed to match, so a newer or older
    /// pack for the same framework resolves the same way the SDK would. No pack for the target framework fails closed.
    /// </summary>
    private static MetadataReference[] Load(ControlledReferenceSet set, string targetFramework)
    {
        string runtime = RuntimeEnvironment.GetRuntimeDirectory().TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar
        );

        string dotnetRoot = Path.GetFullPath(Path.Combine(runtime, "..", "..", ".."));

        string[] requiredPacks = set == ControlledReferenceSet.AspNetCore
            ? ["Microsoft.NETCore.App.Ref", "Microsoft.AspNetCore.App.Ref"]
            : ["Microsoft.NETCore.App.Ref"];

        string version = NewestPackVersion(dotnetRoot, requiredPacks, targetFramework)
            ?? throw new InvalidOperationException(
                $"No installed reference pack under '{dotnetRoot}' provides target framework '{targetFramework}'."
            );

        List<MetadataReference> references = new();

        foreach (string pack in requiredPacks)
        {
            string directory = Path.Combine(dotnetRoot, "packs", pack, version, "ref", targetFramework);

            foreach (string name in pack == "Microsoft.AspNetCore.App.Ref" ? AspNetCoreAssemblies : FrameworkAssemblies)
            {
                string path = Path.Combine(directory, name + ".dll");

                if (!File.Exists(path))
                {
                    throw new InvalidOperationException($"Reference assembly '{name}' is missing from '{directory}'.");
                }

                references.Add(MetadataReference.CreateFromFile(path));
            }
        }

        return [.. references];
    }

    /// <summary>The newest version present in every required pack with a reference directory for the target framework.</summary>
    private static string? NewestPackVersion(
        string dotnetRoot,
        string[] packs,
        string targetFramework
    )
    {
        IEnumerable<string>? common = null;

        foreach (string pack in packs)
        {
            string packRoot = Path.Combine(dotnetRoot, "packs", pack);

            if (!Directory.Exists(packRoot))
            {
                return null;
            }

            string[] versions = Directory.EnumerateDirectories(packRoot)
                .Where(
                    directory => Directory.Exists(Path.Combine(directory, "ref", targetFramework))
                )
                .Select(
                    Path.GetFileName
                ).Select(
                    name => name!
                ).ToArray();

            common = common is null ? versions : common.Intersect(versions, StringComparer.Ordinal);
        }

        // Order by the numeric core, then by the full name so that prerelease labels remain deterministic.
        return common?
            .OrderByDescending(
                version => Version.TryParse(version.Split('-')[0], out Version? parsed) ? parsed : new Version(0, 0)
            )
            .ThenByDescending(
                version => version,
                StringComparer.Ordinal
            )
            .FirstOrDefault();
    }
}

/// <summary>
/// Controlled Roslyn acquisition for an explicit project graph. The first open adds the whole described graph to the session's
/// own workspace (project identities, documents, analyzer configuration and references are created before the references are
/// wired); later opens return the same solution snapshot. Documents keep their real paths. Independent of MSBuild.
/// </summary>
internal static class ControlledProjectGraph
{
    internal static ProjectAcquisition Acquisition(params ControlledProject[] graph) =>
        new(() => new AdhocWorkspace(), (workspace, projectFile) => Open((AdhocWorkspace)workspace, graph, projectFile));

    private static Project Open(
        AdhocWorkspace workspace,
        ControlledProject[] graph,
        string projectFile
    )
    {
        string requested = Path.GetFullPath(projectFile);

        Project? existing = workspace.CurrentSolution.Projects.FirstOrDefault(
            project => string.Equals(project.FilePath, requested, StringComparison.OrdinalIgnoreCase)
        );

        if (existing is not null)
        {
            return existing;
        }

        ControlledProject[] described = graph.Select(
            project => project with { ProjectFile = Path.GetFullPath(project.ProjectFile) }
        ).ToArray();

        if (!described.Any(project => string.Equals(project.ProjectFile, requested, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Project is not part of the controlled graph: " + requested);
        }

        Dictionary<string, ProjectId> identities = described.ToDictionary(
            project => project.ProjectFile,
            _ => ProjectId.CreateNewId(),
            StringComparer.OrdinalIgnoreCase
        );

        Solution solution = workspace.CurrentSolution;

        foreach (ControlledProject project in described)
        {
            ProjectId identity = identities[project.ProjectFile];
            string name = Path.GetFileNameWithoutExtension(project.ProjectFile);

            var info = ProjectInfo.Create(
                identity,
                VersionStamp.Create(),
                name,
                project.AssemblyName ?? name,
                LanguageNames.CSharp,
                filePath: project.ProjectFile,
                compilationOptions: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: project.Nullable
                        ? NullableContextOptions.Enable
                        : NullableContextOptions.Disable
                ),
                parseOptions: new CSharpParseOptions(
                    LanguageVersion.Latest,
                    preprocessorSymbols: project.DefineConstants ?? []
                ),
                metadataReferences: ControlledReferences.For(project.References, project.TargetFramework),
                projectReferences: project.ProjectReferences.Select(
                    reference => new ProjectReference(identities[Path.GetFullPath(reference)])
                )
            );

            solution = solution.AddProject(info);
        }

        foreach (ControlledProject project in described)
        {
            ProjectId identity = identities[project.ProjectFile];

            foreach (string source in project.Sources)
            {
                string path = Path.GetFullPath(source);

                solution = solution.AddDocument(
                    DocumentId.CreateNewId(identity),
                    Path.GetFileName(path),
                    SourceText.From(File.ReadAllText(path)),
                    filePath: path
                );
            }

            foreach (string config in project.AnalyzerConfigs)
            {
                string path = Path.GetFullPath(config);

                solution = solution.AddAnalyzerConfigDocument(
                    DocumentId.CreateNewId(identity),
                    Path.GetFileName(path),
                    SourceText.From(File.ReadAllText(path)),
                    filePath: path
                );
            }
        }

        if (!workspace.TryApplyChanges(solution))
        {
            throw new InvalidOperationException("The controlled project graph could not be applied to its workspace.");
        }

        return workspace.CurrentSolution.GetProject(identities[requested])!;
    }

    /// <summary>The preprocessor symbols the SDK defines for a net11.0 Debug build; a controlled project states them explicitly.</summary>
    internal static readonly string[] SdkDebugConstants = [
        "DEBUG",
        "TRACE",
        "NET",
        "NET11_0",
        "NETCOREAPP",
        "NETCOREAPP11_0"
    ];

    /// <summary>Command-scoped dependencies whose only expensive boundary is the controlled project graph (repository facts stay unborn and clean).</summary>
    internal static HygieneDependencies Dependencies(params ControlledProject[] graph) =>
        ControlledDependencies.Fixture(Acquisition(graph));
}
