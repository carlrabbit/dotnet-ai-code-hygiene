using System.Diagnostics;
using System.Text.Json;
using DotNetAiCodeHygiene.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.MSBuild;
using TUnit.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Real SDK interoperability through one shared fixture: MSBuild evaluation (configuration-specific and imported properties,
/// defining sources, evaluated Compile membership), project references, conditional symbols, Compile Remove, nested
/// EditorConfig and the positional-record summary subject. The fixture is built once per test process by the production
/// profile bootstrap and is never mutated: tests read it and publish no state, so restores and SDK loads are not repeated.
/// </summary>
[Category("Interop")]
public sealed class SdkInteropTests
{
    private static readonly Lazy<Task<SdkFixture>> Fixture = new(() => SdkFixture.CreateAsync());

    [Test]
    public async Task EvaluationRetainsConfigurationSpecificPropertiesAndCompileMembership()
    {
        SdkFixture sdk = await Fixture.Value;
        string project = Path.Combine("src", "App", "App.csproj");

        JsonElement debug = Evaluate(sdk.Root, project, "Debug");
        JsonElement release = Evaluate(sdk.Root, project, "Release");

        await Assert.That(ImportedMode(debug)).IsEqualTo(string.Empty);
        await Assert.That(ImportedMode(release)).IsEqualTo("release-only");

        string[] compile = release.GetProperty("Items").GetProperty("Compile").EnumerateArray()
            .Select(item => item.GetProperty("Identity").GetString()!.Replace('\\', '/')).ToArray();
        await Assert.That(compile.Any(identity => identity == "Included.cs")).IsTrue();
        await Assert.That(compile.Any(identity => identity == "Excluded.cs")).IsFalse();
        await Assert.That(compile.Any(identity => identity.EndsWith("ProjectGenerated.cs", StringComparison.Ordinal))).IsTrue();

        // Defining source is real SDK data: an explicit Compile Include is defined by the project file, while the SDK's
        // default glob is defined by its own props file.
        JsonElement[] compileItems = release.GetProperty("Items").GetProperty("Compile").EnumerateArray().ToArray();
        string explicitDefinition = Path.GetFileName(compileItems.Single(item => item.GetProperty("Identity").GetString()!.EndsWith("ProjectGenerated.cs", StringComparison.Ordinal))
            .GetProperty("DefiningProjectFullPath").GetString()!);
        string globDefinition = Path.GetFileName(compileItems.Single(item => item.GetProperty("Identity").GetString() == "Included.cs")
            .GetProperty("DefiningProjectFullPath").GetString()!);
        await Assert.That(explicitDefinition).IsEqualTo("App.csproj");
        await Assert.That(globDefinition).IsEqualTo("Microsoft.NET.Sdk.DefaultItems.props");
    }

    [Test]
    public async Task ProjectGraphProvidesReferencesConditionalSymbolsAndDocumentMembership()
    {
        SdkFixture sdk = await Fixture.Value;
        string source = Path.Combine(sdk.Root, "src", "App", "Consumer.cs");

        CheckResult result = new HygieneEngine(sdk.Root).Check([source], false, true, false, false);
        await Assert.That(result.Findings.Count(f => f.RuleId == "docs.summary.required" && f.Path == "src/App/Consumer.cs")).IsEqualTo(1);
        await Assert.That(result.Findings.Single(f => f.Path == "src/App/Consumer.cs").Symbol).IsEqualTo("Consumer");

        using var workspace = MSBuildWorkspace.Create();
        Project project = await workspace.OpenProjectAsync(Path.Combine(sdk.Root, "src", "App", "App.csproj"));
        Compilation compilation = (await project.GetCompilationAsync())!;
        SyntaxTree consumerTree = compilation.SyntaxTrees.Single(t => Path.GetFullPath(t.FilePath).Equals(source, StringComparison.OrdinalIgnoreCase));
        await Assert.That(((CSharpParseOptions)consumerTree.Options).LanguageVersion).IsEqualTo(LanguageVersion.CSharp10);

        SemanticModel model = compilation.GetSemanticModel(consumerTree);
        ClassDeclarationSyntax consumer = consumerTree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
        string[] baseTypes = consumer.BaseList!.Types.Select(t => model.GetTypeInfo(t.Type).Type).Select(t => t?.ToDisplayString() ?? "<null>").ToArray();
        await Assert.That(baseTypes.Contains("Shared.Dependency")).IsTrue();
        await Assert.That(baseTypes.Contains("Generated.IProjectGenerated")).IsTrue();
        await Assert.That(baseTypes.Contains("<null>")).IsFalse();

        // Nested EditorConfig: the SDK-loaded project exposes the directory's analyzer configuration to its syntax trees.
        bool hasPreference = project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GetOptions(consumerTree)
            .TryGetValue("dotnet_style_qualification_for_field", out string? preference);
        await Assert.That(hasPreference && preference == "false:warning").IsTrue();
    }

    [Test]
    public async Task CompileRemovedFilesAreRejectedAndProjectsAboveRepositoryRootAreNotDiscovered()
    {
        SdkFixture sdk = await Fixture.Value;
        var engine = new HygieneEngine(sdk.Root);

        CheckResult discovered = engine.Check([], false, true, false, false);
        await Assert.That(discovered.Findings.Any(f => f.Path == "src/App/Included.cs")).IsTrue();
        await Assert.That(discovered.Findings.Any(f => f.Path == "src/App/Excluded.cs")).IsFalse();
        await Assert.That(discovered.Findings.Any(f => f.Path.StartsWith("..", StringComparison.Ordinal))).IsFalse();

        string excluded = Path.Combine(sdk.Root, "src", "App", "Excluded.cs");
        await Assert.That(Throws(() => engine.Check([excluded], false, true, false, false))).IsTrue();
    }

    [Test]
    public async Task PositionalRecordPropertyIsSummarySubjectInRealSdkProject()
    {
        SdkFixture sdk = await Fixture.Value;
        CheckResult result = new HygieneEngine(sdk.Root).Check([], false, true, false, false);
        string[] summaries = result.Findings.Where(f => f.RuleId == "docs.summary.required" && f.Path == "src/App/Records.cs")
            .Select(f => f.Symbol!).ToArray();
        await Assert.That(summaries.Contains("T:App.PositionalRecord.Value")).IsTrue();
    }


    /// <summary>
    /// The production evaluation adapter reports the central package and path-analyzer metadata of the shared project: the
    /// PackageReference and Analyzer items are defined by the project file, the PackageVersion by the central props file.
    /// </summary>
    [Test]
    public async Task EvaluationAdapterReportsCentralPackageAndPathAnalyzerDefinitions()
    {
        SdkFixture sdk = await Fixture.Value;
        string project = Path.Combine(sdk.Root, "src", "App", "App.csproj");
        EffectiveEvaluation evaluation = MSBuildEvaluationAdapter.For(ExternalCommandAdapters.MSBuild, sdk.Root)(project, "Release");

        await Assert.That(evaluation.Property("ManagePackageVersionsCentrally")).IsEqualTo("true");
        EvaluatedItem reference = evaluation.Item("PackageReference").Single(item => item.Identity == "Example.Package");
        await Assert.That(Path.GetFileName(reference.DefiningProjectFullPath)).IsEqualTo("App.csproj");
        EvaluatedItem version = evaluation.Item("PackageVersion").Single(item => item.Identity == "Example.Package");
        await Assert.That(Path.GetFileName(version.DefiningProjectFullPath)).IsEqualTo("Directory.Packages.props");
        EvaluatedItem analyzer = evaluation.Item("Analyzer").Single(item => item.FullPath.EndsWith(Path.Combine("Analyzers", "Fixture.Analyzer.dll"), StringComparison.Ordinal));
        await Assert.That(analyzer.FullPath.EndsWith(Path.Combine("Analyzers", "Fixture.Analyzer.dll"), StringComparison.Ordinal)).IsTrue();
        await Assert.That(evaluation.Item("Compile").Any(item => Path.GetFileName(item.FullPath) == "Included.cs")).IsTrue();
        await Assert.That(evaluation.Item("Compile").Any(item => Path.GetFileName(item.FullPath) == "Excluded.cs")).IsFalse();
    }
    private static JsonElement Evaluate(string root, string project, string configuration)
    {
        ExternalCommandResult result = HygieneDependencies.Production.Evaluate(root,
            [project, "-property:Configuration=" + configuration, "-getProperty:Hygiene_Fixture_Mode", "-getItem:Compile"]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException("Real SDK evaluation failed: " + result.StandardError);
        }
        return JsonDocument.Parse(result.StandardOutput).RootElement.Clone();
    }

    private static string ImportedMode(JsonElement evaluation) =>
        evaluation.GetProperty("Properties").TryGetProperty("Hygiene_Fixture_Mode", out JsonElement value) ? value.GetString() ?? "" : "";

    private static bool Throws(Func<CheckResult> action)
    {
        try { _ = action(); return false; }
        catch (ProductException) { return true; }
    }

    /// <summary>The single real SDK repository: an outer decoy project above the root, a shared library and an application.</summary>
    private sealed record SdkFixture(string Root, string Outer)
    {
        internal static Task<SdkFixture> CreateAsync()
        {
            string outer = Path.Combine(Path.GetTempPath(), "hygiene-sdk-fixture-" + Guid.NewGuid().ToString("N"));
            string root = Path.Combine(outer, "repo");
            Directory.CreateDirectory(Path.Combine(root, "src", "App"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Shared"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Generated"));
            AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteTreeQuietly(outer);

            File.WriteAllText(Path.Combine(outer, "Outside.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            Run(root, "init", "-q");
            File.WriteAllText(Path.Combine(root, "src", "Shared", "Shared.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>
                """);
            File.WriteAllText(Path.Combine(root, "src", "Shared", "Dependency.cs"), "namespace Shared; public class Dependency { }");
            File.WriteAllText(Path.Combine(root, "src", "Generated", "ProjectGenerated.cs"), "namespace Generated; public interface IProjectGenerated { }");
            File.WriteAllText(Path.Combine(root, "src", "App", "Fixture.props"), """
                <Project>
                  <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                    <Hygiene_Fixture_Mode>release-only</Hygiene_Fixture_Mode>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(root, "src", "App", "App.csproj"), """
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
                """);
            File.WriteAllText(Path.Combine(root, "src", "App", ".editorconfig"), "root = false\n[*.cs]\ndotnet_style_qualification_for_field = false:warning\n");
            File.WriteAllText(Path.Combine(root, "src", "App", "Included.cs"), "public class Included { }");
            File.WriteAllText(Path.Combine(root, "src", "App", "Excluded.cs"), "public class Excluded { }");
            File.WriteAllText(Path.Combine(root, "src", "App", "Records.cs"), "namespace App; public record PositionalRecord(int Value);");
            File.WriteAllText(Path.Combine(root, "src", "App", "Consumer.cs"), """
                using Shared;
                using Generated;
                #if PROJECT_CONTEXT
                public class Consumer : Dependency, IProjectGenerated { }
                #endif
                """);

            File.WriteAllText(Path.Combine(root, "Directory.Packages.props"), """
                <Project>
                  <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
                  <ItemGroup><PackageVersion Include="Example.Package" Version="1.0.0" /></ItemGroup>
                </Project>
                """);
            new ProfileManager(root).Bootstrap();
            return Task.FromResult(new SdkFixture(root, outer));
        }

        private static void Run(string directory, params string[] arguments)
        {
            using Process process = Process.Start(new ProcessStartInfo("git", arguments)
            { WorkingDirectory = directory, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!;
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException("git " + string.Join(' ', arguments) + " failed.");
            }
        }

        private static void DeleteTreeQuietly(string path)
        {
            try { Directory.Delete(path, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
