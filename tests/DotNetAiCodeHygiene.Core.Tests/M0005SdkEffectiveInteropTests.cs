using System.Diagnostics;
using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;


/// <summary>
/// Effective SDK interpretation that depends on real MSBuild imports and central package management, verified against the
/// real SDK. These cases are the profile contract the controlled evaluation cannot model; the controlled counterparts stay in M0005EvidenceTests.
/// </summary>
[Category("Interop")]
public sealed class M0005SdkEffectiveInteropTests
{
    [Test]
    public async Task EC05TopLevelSdkElementProjectParticipatesInProfileAnalysis()
    {
        string repo = await NewProfileRepo();
        try
        {
            string source = Path.Combine(repo, "src");
            Directory.CreateDirectory(source);
            await File.WriteAllTextAsync(Path.Combine(source, "App.csproj"), "<Project><Sdk Name=\"Microsoft.NET.Sdk\" /><PropertyGroup><TargetFramework>net11.0</TargetFramework><AnalysisLevel>10</AnalysisLevel><EnableNETAnalyzers>false</EnableNETAnalyzers><EnforceCodeStyleInBuild>false</EnforceCodeStyleInBuild><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include=\"Api.cs\" /><PackageReference Include=\"StyleCop.Analyzers\" /></ItemGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(source, "Api.cs"), "public class Api { }\n");
            await File.WriteAllTextAsync(Path.Combine(source, ".editorconfig"), "[*.cs]\ndotnet_diagnostic.IDE0011.severity = none\n");

            IReadOnlyList<ProfileFinding> findings = new ProfileManager(repo).Analyze();

            foreach (string setting in new[] { "AnalysisLevel", "EnableNETAnalyzers", "EnforceCodeStyleInBuild" })
            {
                await Assert.That(findings.Any(f => f.RuleId == "profile.dotnet.analysis.required" && f.Path == "src/App.csproj" && f.Message.Contains(setting, StringComparison.Ordinal))).IsTrue();
            }
            await Assert.That(findings.Any(f => f.RuleId == "profile.dotnet.analysis.required" && f.Path == "src/Api.cs" && f.Message.Contains("IDE0011", StringComparison.Ordinal))).IsTrue();
            await Assert.That(findings.Any(f => f.RuleId == "profile.stylecop.prohibited" && f.Path == "src/App.csproj")).IsTrue();
        }
        finally { DeleteTree(repo); }
    }

    [Test]
    public async Task EC05EffectiveImportedMsbuildPropertiesAndWarningPromotionAreReported()
    {
        string repo = await NewProfileRepo();
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Directory.Build.targets"), "<Project><PropertyGroup><AnalysisLevel>10</AnalysisLevel><EnableNETAnalyzers>false</EnableNETAnalyzers><EnforceCodeStyleInBuild>false</EnforceCodeStyleInBuild><TreatWarningsAsErrors>true</TreatWarningsAsErrors><WarningsAsErrors>CS0168</WarningsAsErrors></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Api.cs"), "public class Api { }\n");
            IReadOnlyList<ProfileFinding> findings = new ProfileManager(repo).Analyze();
            await Assert.That(findings.Any(f => f.RuleId == "profile.dotnet.analysis.required" && f.Path == "src/App.csproj" && f.Message.Contains("AnalysisLevel", StringComparison.Ordinal))).IsTrue();
            foreach (string setting in new[] { "TreatWarningsAsErrors", "WarningsAsErrors" })
            {
                await Assert.That(findings.Any(f => f.RuleId == "profile.dotnet.analysis.required" && f.Path == "src/Directory.Build.targets" && f.Message.Contains(setting, StringComparison.Ordinal))).IsTrue();
            }
            await Assert.That(findings.Any(f => f.Path == "src/App.csproj" && f.Message.Contains("EnableNETAnalyzers", StringComparison.Ordinal))).IsTrue();
            await Assert.That(findings.Any(f => f.Path == "src/App.csproj" && f.Message.Contains("EnforceCodeStyleInBuild", StringComparison.Ordinal))).IsTrue();
        }
        finally { DeleteTree(repo); }
    }

    [Test]
    public async Task EC09PackageCentralAndPathAnalyzerInputsAreDetectedWithoutDuplicateSourceFindings()
    {
        string repo = await NewProfileRepo(withProject: true);
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "lib"));
            await File.WriteAllTextAsync(Path.Combine(repo, "Directory.Packages.props"), "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup><PackageVersion Include=\"StyleCop.Analyzers\" Version=\"1.2.0\" /></ItemGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"StyleCop.Analyzers\" /><Analyzer Include=\"../lib/StyleCop.Analyzers.Custom.dll\" /></ItemGroup></Project>");
            IReadOnlyList<ProfileFinding> findings = new ProfileManager(repo).Analyze().Where(f => f.RuleId == "profile.stylecop.prohibited").ToArray();
            await Assert.That(findings.Count(f => f.Path == "src/App.csproj")).IsEqualTo(1);
            await Assert.That(findings.Count(f => f.Path == "Directory.Packages.props")).IsEqualTo(1);
        }
        finally { DeleteTree(repo); }
    }


    private static async Task<string> NewProfileRepo(bool withProject = false)
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-m0005-evidence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(repo);
        await RunGit(repo, "init", "-q");
        if (withProject)
        {
            Directory.CreateDirectory(Path.Combine(repo, "src"));
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Api.cs"), "public class Api { }\n");
        }
        _ = new ProfileManager(repo).Bootstrap();
        return repo;
    }

    private static async Task RunGit(string cwd, params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(await process.StandardError.ReadToEndAsync());
        }
    }

    private static void DeleteTree(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
