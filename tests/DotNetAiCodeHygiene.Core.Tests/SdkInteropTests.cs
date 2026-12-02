using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Real SDK interoperability through one shared fixture built once per test process and never mutated. The fixture is one
/// committed repository with two projects (App references Shared), a profile prepared with controlled evaluation, one loaded
/// repository session owning the Roslyn projects, one actual adapter evaluation per configuration, and one documentation-rule run
/// over the session's documents. Tests read these shared facts; none starts another workspace, complete Hygiene check or SDK
/// evaluation. Compiler-resolution assertions reject error-type symbols and check the expected referenced assembly identity.
/// </summary>
[Category("Interop")]
public sealed class SdkInteropTests
{
    private static readonly Lazy<SdkFixture> Fixture = new(SdkFixture.Create);

    [Test]
    public async Task EvaluationAdapterRetainsConfigurationSpecificImportsAndCompileMembership()
    {
        SdkFixture sdk = Fixture.Value;

        // The profile's Directory.Build.props sets AnalysisLevel for every configuration; the imported Release-only override is
        // visible through the adapter only for Release.
        await Assert.That(sdk.Debug.Property("AnalysisLevel")).IsEqualTo("11");
        await Assert.That(sdk.Release.Property("AnalysisLevel")).IsEqualTo("latest-recommended");

        string[] compile = sdk.Release.Item("Compile").Select(item => item.Identity.Replace('\\', '/')).ToArray();

        await Assert.That(compile.Any(identity => identity == "Included.cs")).IsTrue();
        await Assert.That(compile.Any(identity => identity == "Excluded.cs")).IsFalse();
        await Assert.That(compile.Any(identity => identity.EndsWith("ProjectGenerated.cs", StringComparison.Ordinal))).IsTrue();

        // Defining source is real SDK data: an explicit Compile Include is defined by the project file, while the SDK's default
        // glob is defined by its own props file.
        EvaluatedItem explicitItem = sdk.Release.Item("Compile").Single(
            item => item.Identity.EndsWith("ProjectGenerated.cs", StringComparison.Ordinal)
        );

        EvaluatedItem globItem = sdk.Release.Item("Compile").Single(item => item.Identity == "Included.cs");

        await Assert.That(Path.GetFileName(explicitItem.DefiningProjectFullPath)).IsEqualTo("App.csproj");

        await Assert.That(Path.GetFileName(globItem.DefiningProjectFullPath)).IsEqualTo(
            "Microsoft.NET.Sdk.DefaultItems.props"
        );
    }

    [Test]
    public async Task EvaluationAdapterReportsCentralPackageAndPathAnalyzerDefinitions()
    {
        SdkFixture sdk = Fixture.Value;

        await Assert.That(sdk.Release.Property("ManagePackageVersionsCentrally")).IsEqualTo("true");

        EvaluatedItem reference = sdk.Release.Item("PackageReference").Single(
            item => item.Identity == "Example.Package"
        );

        await Assert.That(Path.GetFileName(reference.DefiningProjectFullPath)).IsEqualTo("App.csproj");

        EvaluatedItem version = sdk.Release.Item("PackageVersion").Single(item => item.Identity == "Example.Package");

        await Assert.That(Path.GetFileName(version.DefiningProjectFullPath)).IsEqualTo("Directory.Packages.props");

        // The SDK adds implicit analyzer items, so the fixture's own path-based analyzer is selected by its path.
        EvaluatedItem analyzer = sdk.Release.Item("Analyzer").Single(
            item => item.FullPath.EndsWith(Path.Combine("Analyzers", "Fixture.Analyzer.dll"), StringComparison.Ordinal)
        );

        await Assert.That(Path.GetFileName(analyzer.DefiningProjectFullPath)).IsEqualTo("App.csproj");
    }

    [Test]
    public async Task ProjectReferenceConditionalSymbolAndNestedAnalyzerPreferenceResolveInTheLoadedProject()
    {
        SdkFixture sdk = Fixture.Value;
        SyntaxTree consumerTree = sdk.Consumer;

        await Assert.That(((CSharpParseOptions)consumerTree.Options).LanguageVersion).IsEqualTo(
            LanguageVersion.CSharp10
        );

        SemanticModel model = sdk.AppCompilation.GetSemanticModel(consumerTree);
        ClassDeclarationSyntax consumer = consumerTree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single();

        // The conditional symbol PROJECT_CONTEXT is defined: the class exists and is resolved from the App assembly.
        INamedTypeSymbol? consumerSymbol = model.GetDeclaredSymbol(consumer);

        await Assert.That(IsResolved(consumerSymbol)).IsTrue();
        await Assert.That(consumerSymbol!.ContainingAssembly.Identity.Name).IsEqualTo("App");

        // Base types are compiler-resolved: neither is an error type, and each comes from the assembly that defines it.
        ITypeSymbol? dependency = model.GetTypeInfo(consumer.BaseList!.Types[0].Type).Type;

        await Assert.That(IsResolved(dependency)).IsTrue();
        await Assert.That(dependency!.ToDisplayString()).IsEqualTo("Shared.Dependency");
        await Assert.That(dependency.ContainingAssembly.Identity.Name).IsEqualTo("Shared");

        ITypeSymbol? generated = model.GetTypeInfo(consumer.BaseList!.Types[1].Type).Type;

        await Assert.That(IsResolved(generated)).IsTrue();
        await Assert.That(generated!.ToDisplayString()).IsEqualTo("Generated.IProjectGenerated");
        await Assert.That(generated.ContainingAssembly.Identity.Name).IsEqualTo("App");

        // No unresolved-name diagnostic exists anywhere in the loaded App compilation.
        await Assert.That(
            sdk.AppCompilation.GetDiagnostics().Any(
                d => d.Severity == DiagnosticSeverity.Error && d.Id is "CS0246"
                    or "CS0234"
                    or "CS0103"
            )
        ).IsFalse();

        // Nested EditorConfig: the loaded project exposes the directory's analyzer configuration to its syntax trees.
        bool hasPreference = sdk.App.AnalyzerOptions.AnalyzerConfigOptionsProvider.GetOptions(consumerTree)
            .TryGetValue(
                "dotnet_style_qualification_for_field",
                out string? preference
            );

        await Assert.That(hasPreference && preference == "false:warning").IsTrue();

        // The documentation rule, run on the same loaded session, reports the consumer's undocumented symbol.
        await Assert.That(
            sdk.Findings.Count(
                f => f.RuleId == "docs.summary.required"
                    && f.Path == "src/App/Consumer.cs"
                    && f.Symbol == "Consumer"
            )
        ).IsEqualTo(
            1
        );
    }

    [Test]
    public async Task CompileRemovedFilesAreNotLoadedOrTargetedAndProjectsAboveRepositoryRootAreNotDiscovered()
    {
        SdkFixture sdk = Fixture.Value;

        string[] trees = sdk.AppCompilation.SyntaxTrees.Select(tree => Path.GetFileName(tree.FilePath)).ToArray();

        await Assert.That(trees.Contains("Included.cs")).IsTrue();
        await Assert.That(trees.Contains("Excluded.cs")).IsFalse();

        await Assert.That(
            sdk.Session.Projects.All(
                project => project.FilePath!.StartsWith(sdk.Root, StringComparison.OrdinalIgnoreCase)
            )
        ).IsTrue();

        await Assert.That(sdk.Session.Projects.Any(project => Path.GetFileName(project.FilePath) == "Outside.csproj")).IsFalse();

        // The product's target resolution rejects an explicit path to the removed file; the included file remains a target.
        string excluded = Path.Combine(sdk.Root, "src", "App", "Excluded.cs");
        bool rejected = false;

        try
        {
            _ = sdk.Session.AssignTargets(sdk.Session.ResolveTargets([excluded], false), [excluded]);
        }
        catch (ProductException)
        {
            rejected = true;
        }

        await Assert.That(rejected).IsTrue();

        await Assert.That(sdk.Findings.Any(f => f.Path == "src/App/Included.cs")).IsTrue();
        await Assert.That(sdk.Findings.Any(f => f.Path == "src/App/Excluded.cs")).IsFalse();
        await Assert.That(sdk.Findings.Any(f => f.Path.StartsWith("..", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task PositionalRecordPropertyIsSummarySubjectInRealSdkProject()
    {
        SdkFixture sdk = Fixture.Value;

        string[] summaries = sdk.Findings.Where(
            f => f.RuleId == "docs.summary.required" && f.Path == "src/App/Records.cs"
        )
            .Select(
                f => f.Symbol!
            ).ToArray();

        await Assert.That(summaries.Contains("T:App.PositionalRecord.Value")).IsTrue();
    }

    private static bool IsResolved(ISymbol? symbol) =>
        symbol is not null
            && symbol is not IErrorTypeSymbol
            && (symbol is not ITypeSymbol type || type.TypeKind != TypeKind.Error);

    /// <summary>
    /// The one real SDK repository: an outer decoy project above the root, a shared library and an application that references it.
    /// The profile is prepared with controlled evaluation; the SDK is consulted only for the two adapter evaluations and the one
    /// loaded session.
    /// </summary>
    private sealed record SdkFixture(
        string Root,
        string Outer,
        RepositorySession Session,
        Project App,
        Compilation AppCompilation,
        SyntaxTree Consumer,
        EffectiveEvaluation Debug,
        EffectiveEvaluation Release,
        IReadOnlyList<Finding> Findings
    )
    {
        internal static SdkFixture Create()
        {
            string outer = Path.Combine(Path.GetTempPath(), "hygiene-sdk-fixture-" + Guid.NewGuid().ToString("N"));
            string root = Path.Combine(outer, "repo");

            Directory.CreateDirectory(Path.Combine(root, "src", "App"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Shared"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Generated"));

            File.WriteAllText(
                Path.Combine(outer, "Outside.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            File.WriteAllText(
                Path.Combine(root, "src", "Shared", "Shared.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>
                """
            );

            File.WriteAllText(
                Path.Combine(root, "src", "Shared", "Dependency.cs"),
                "namespace Shared; public class Dependency { }"
            );

            File.WriteAllText(
                Path.Combine(root, "src", "Generated", "ProjectGenerated.cs"),
                "namespace Generated; public interface IProjectGenerated { }"
            );

            File.WriteAllText(
                Path.Combine(root, "Directory.Packages.props"),
                """
                <Project>
                  <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
                  <ItemGroup><PackageVersion Include="Example.Package" Version="1.0.0" /></ItemGroup>
                </Project>
                """
            );

            File.WriteAllText(
                Path.Combine(root, "src", "App", "Fixture.props"),
                """
                <Project>
                  <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                    <AnalysisLevel>latest-recommended</AnalysisLevel>
                  </PropertyGroup>
                </Project>
                """
            );

            File.WriteAllText(
                Path.Combine(root, "src", "App", "App.csproj"),
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="Fixture.props" />
                  <PropertyGroup><TargetFramework>net11.0</TargetFramework><LangVersion>10.0</LangVersion><DefineConstants>$(DefineConstants);PROJECT_CONTEXT</DefineConstants></PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Shared\Shared.csproj" />
                    <PackageReference Include="Example.Package" />
                    <Analyzer Include="..\Analyzers\Fixture.Analyzer.dll" />
                    <Compile Include="..\Generated\ProjectGenerated.cs" Link="Generated\ProjectGenerated.cs" />
                    <Compile Remove="Excluded.cs" />
                  </ItemGroup>
                </Project>
                """
            );

            File.WriteAllText(
                Path.Combine(root, "src", "App", ".editorconfig"),
                "root = false\n[*.cs]\ndotnet_style_qualification_for_field = false:warning\n"
            );

            File.WriteAllText(Path.Combine(root, "src", "App", "Included.cs"), "public class Included { }");
            File.WriteAllText(Path.Combine(root, "src", "App", "Excluded.cs"), "public class Excluded { }");

            File.WriteAllText(
                Path.Combine(root, "src", "App", "Records.cs"),
                "namespace App; public record PositionalRecord(int Value);"
            );

            File.WriteAllText(
                Path.Combine(root, "src", "App", "Consumer.cs"),
                """
                using Shared;
                using Generated;
                #if PROJECT_CONTEXT
                public class Consumer : Dependency, IProjectGenerated { }
                #endif
                """
            );

            Run(root, "init", "-q");

            // The profile is a supported current state written with controlled evaluation; no real SDK evaluation is spent on setup.
            _ = new ProfileManager(root, null, ControlledDependencies.Bootstrapped().EffectiveFor(root)).Bootstrap();

            string app = Path.Combine(root, "src", "App", "App.csproj");
            ProjectEvaluator evaluate = MSBuildEvaluationAdapter.For(ExternalCommandAdapters.MSBuild, root);
            EffectiveEvaluation debug = evaluate(app, "Debug");
            EffectiveEvaluation release = evaluate(app, "Release");

            // One owning session loads the SDK projects once; the compilation and the documentation rule read that same load.
            RepositorySession session = new(root);

            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                session.Dispose();
                DeleteTreeQuietly(outer);
            };

            Project project = session.Projects.Single(
                candidate => string.Equals(
                    Path.GetFileName(candidate.FilePath),
                    "App.csproj",
                    StringComparison.OrdinalIgnoreCase
                )
            );

            Compilation compilation = session.GetCompilation(project);

            SyntaxTree consumer = compilation.SyntaxTrees.Single(
                tree => Path.GetFileName(tree.FilePath) == "Consumer.cs"
            );

            Document[] documents = session.Projects.SelectMany(candidate => candidate.Documents).ToArray();

            IReadOnlyList<Finding> findings = new DocumentationSummaryRequiredRuleModule().Evaluate(
                new RuleContext(session, documents)
            ).Findings;

            return new SdkFixture(root, outer, session, project, compilation, consumer, debug, release, findings);
        }

        private static void Run(string directory, params string[] arguments)
        {
            using Process process = Process.Start(
                new ProcessStartInfo("git", arguments)
                {
                    WorkingDirectory = directory,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true
                }
            )!;

            process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("git " + string.Join(' ', arguments) + " failed.");
            }
        }

        private static void DeleteTreeQuietly(string path)
        {
            try
            {
                Directory.Delete(path, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
