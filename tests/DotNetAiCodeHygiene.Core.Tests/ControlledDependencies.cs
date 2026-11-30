using DotNetAiCodeHygiene.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Controlled external dependencies for ordinary Unit tests. Product logic runs unchanged; only the expensive boundaries
/// are replaced: Git answers a clean repository with no commits from scripted outcomes, SDK evaluation fails if reached,
/// and Roslyn projects are real in-memory workspaces whose documents are the fixture's real files on disk.
/// Any unscripted Git command or SDK evaluation fails the test, so a Unit test cannot silently start a process.
/// </summary>
internal static class ControlledDependencies
{
    /// <summary>A repository root marker (the command-scoped root discovery requires a .git entry) without starting Git.</summary>
    internal static string CreateRepository(string prefix)
    {
        string root = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        return root;
    }

    /// <summary>Unborn HEAD, no working-tree or index changes, no merge base. Other Git invocations are not scripted.</summary>
    internal static HygieneDependencies UnbornCleanRepository() =>
        new(new UnbornCleanGit().Run, FailOnSdkEvaluation, InMemoryProjects);

    /// <summary>
    /// Unborn clean repository whose SDK evaluation returns the effective result of a bootstrapped dotnet-11 profile for any
    /// project: the three profile properties at their supported values, and the project's own .cs files as Compile items.
    /// Independent of MSBuild: the expectation is written here, not derived from the project's XML.
    /// </summary>
    internal static HygieneDependencies Bootstrapped() =>
        new(new UnbornCleanGit().Run, BootstrappedEvaluation, InMemoryProjects);

    internal static HygieneDependencies WithGit(GitCommandRunner git) => new(git, FailOnSdkEvaluation, InMemoryProjects);

    /// <summary>
    /// Independently specified typed repository facts for product tests. No Git command runs: the Git runner throws if
    /// anything asks it for a process, and the SDK boundary fails as in other Unit fixtures.
    /// </summary>
    /// <summary>Supplies independently specified formatter operation outcomes (changed paths and counts) instead of running Autoformat.</summary>
    internal static HygieneDependencies WithFormatterOutcome(HygieneDependencies dependencies, Func<string, string[], RewriteResult> outcome) =>
        dependencies with { Formatter = _ => outcome };

    internal static HygieneDependencies TypedFacts(RepositoryBoundary facts) =>
        new(static (_, _) => throw new InvalidOperationException("Unexpected Git process in a typed-facts Unit test."),
            FailOnSdkEvaluation, InMemoryProjects, _ => facts);

    private static ExternalCommandResult BootstrappedEvaluation(string workingDirectory, IReadOnlyList<string> arguments)
    {
        string projectDirectory = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(workingDirectory, arguments[0])))!;
        var compile = Directory.EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(IsFixtureContent).Order(StringComparer.Ordinal)
            .Select(file => new { Identity = Path.GetRelativePath(projectDirectory, file), FullPath = file, DefiningProjectFullPath = "" });
        var evaluation = new
        {
            Properties = new Dictionary<string, string>
            {
                ["AnalysisLevel"] = "11", ["EnableNETAnalyzers"] = "true", ["EnforceCodeStyleInBuild"] = "true", ["ManagePackageVersionsCentrally"] = "false",
            },
            Items = new Dictionary<string, object>
            {
                ["Analyzer"] = Array.Empty<object>(), ["PackageReference"] = Array.Empty<object>(), ["PackageVersion"] = Array.Empty<object>(), ["Compile"] = compile.ToArray(),
            },
        };
        return new ExternalCommandResult(0, System.Text.Json.JsonSerializer.Serialize(evaluation), "");
    }

    /// <summary>Real Roslyn projects in memory; each documented source file keeps its real path under the fixture root.</summary>
    internal static readonly ProjectAcquisition InMemoryProjects = new(
        () => new AdhocWorkspace(),
        static (workspace, projectFile) => OpenInMemoryProject((AdhocWorkspace)workspace, projectFile));

    private static Project OpenInMemoryProject(AdhocWorkspace workspace, string projectFile)
    {
        string projectDirectory = Path.GetDirectoryName(projectFile)!;
        ProjectInfo info = ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), Path.GetFileNameWithoutExtension(projectFile),
            Path.GetFileNameWithoutExtension(projectFile), LanguageNames.CSharp, filePath: projectFile,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary), metadataReferences: TrustedReferences);
        Project project = workspace.AddProject(info);
        foreach (string file in Directory.EnumerateFiles(projectDirectory, "*.cs", SearchOption.AllDirectories)
                     .Where(IsFixtureContent)
                     .Order(StringComparer.Ordinal))
        {
            string text = File.ReadAllText(file);
            workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(project.Id), Path.GetFileName(file), filePath: file,
                loader: TextLoader.From(TextAndVersion.Create(SourceText.From(text), VersionStamp.Create()))));
        }
        // Analyzer options come from the real .editorconfig hierarchy, as an SDK-loaded project would receive them.
        foreach (string file in Directory.EnumerateFiles(projectDirectory, ".editorconfig", SearchOption.AllDirectories)
                     .Where(IsFixtureContent)
                     .Order(StringComparer.Ordinal))
        {
            Solution solution = workspace.CurrentSolution.AddAnalyzerConfigDocument(DocumentId.CreateNewId(project.Id), Path.GetFileName(file),
                SourceText.From(File.ReadAllText(file)), filePath: file);
            workspace.TryApplyChanges(solution);
        }
        return workspace.CurrentSolution.GetProject(project.Id)!;
    }

    /// <summary>
    /// The runtime's trusted platform assemblies, loaded once per test process: metadata references are immutable, so
    /// sharing them keeps each controlled workspace cheap without sharing any mutable project state.
    /// </summary>
    private static readonly MetadataReference[] TrustedReferences = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    private static bool IsFixtureContent(string path) =>
        !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or ".git" or ".hygiene");

    private static ExternalCommandResult FailOnSdkEvaluation(string workingDirectory, IReadOnlyList<string> arguments) =>
        throw new InvalidOperationException("Unexpected SDK evaluation in a Unit test: " + string.Join(' ', arguments));

    private sealed class UnbornCleanGit
    {
        private static readonly ExternalCommandResult UnbornHead = new(128, "", "fatal: Needed a single revision");
        private static readonly ExternalCommandResult Clean = new(0, "", "");

        public ExternalCommandResult Run(string workingDirectory, IReadOnlyList<string> arguments)
        {
            string command = string.Join(' ', arguments);
            if (command == "rev-parse --verify HEAD") { return UnbornHead; }
            if (command.StartsWith("status --porcelain", StringComparison.Ordinal)) { return Clean; }
            if (command.StartsWith("merge-base ", StringComparison.Ordinal)) { return new ExternalCommandResult(128, "", "fatal: invalid ref"); }
            throw new InvalidOperationException("Unscripted Git invocation in a Unit test: " + command);
        }
    }
}
