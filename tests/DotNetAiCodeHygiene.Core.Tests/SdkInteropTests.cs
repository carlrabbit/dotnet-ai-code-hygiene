using System.Diagnostics;
using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// One real SDK fixture (two SDK-style projects, Consumer referencing Provider, in a real Git repository) scanned through the
/// production scanner: real MSBuild project loading, project-reference semantic resolution and real Git acquisition. No analyzer
/// host or CodeStyle package is involved. Expectations are the names and paths the fixture itself writes.
/// </summary>
[Category("Interop")]
public sealed class SdkInteropTests
{
    private const string ProjectXml = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>{0}</Project>";

    private static string Git(string root, params string[] arguments)
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();

        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return output.Trim();
    }

    [Test]
    public async Task ProductionScannerResolvesProjectReferencesAndScansFullAndDifferentialWithoutWritingState()
    {
        string root = Path.Combine(Path.GetTempPath(), "hygiene-sdk-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Provider"));
            Directory.CreateDirectory(Path.Combine(root, "Consumer"));
            File.WriteAllText(Path.Combine(root, ".gitignore"), "bin/\nobj/\n");
            File.WriteAllText(Path.Combine(root, "Provider", "Provider.csproj"), string.Format(ProjectXml, ""));

            File.WriteAllText(
                Path.Combine(root, "Provider", "Greeter.cs"),
                "namespace Provider;\npublic class Greeter\n{\n    public string Greet(string name) => \"Hello \" + name;\n}\n"
            );

            File.WriteAllText(
                Path.Combine(root, "Consumer", "Consumer.csproj"),
                string.Format(
                    ProjectXml,
                    "<ItemGroup><ProjectReference Include=\"../Provider/Provider.csproj\" /></ItemGroup>"
                )
            );

            File.WriteAllText(
                Path.Combine(root, "Consumer", "Caller.cs"),
                "namespace Consumer;\npublic class Caller\n{\n    public string Run() => new Provider.Greeter().Greet(\"x\");\n}\n"
            );

            Git(root, "init", "-q", "-b", "main");
            Git(root, "config", "user.email", "fixture@example.invalid");
            Git(root, "config", "user.name", "Fixture");
            Git(root, "config", "core.autocrlf", "false");
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "base");

            HygieneScanner scanner = new(root);
            ScanResult full = scanner.Check(null, ["architecture.boundary.ownership"]);

            await Assert.That(full.Complete).IsTrue();

            ReviewCandidate crossProject = full.Candidates.Single(
                candidate => candidate.Item.Path == "Consumer/Caller.cs"
                    && candidate.Item.ObservedSignal!.Contains("Cross-assembly target", StringComparison.Ordinal)
            );

            await Assert.That(crossProject.Item.RelatedAnchors!.Single().Project).IsEqualTo("Provider/Provider.csproj");
            await Assert.That(crossProject.Item.RelatedAnchors!.Single().Path).IsEqualTo("Provider/Greeter.cs");

            // A header edit in the provider selects the provider's public boundary and, through the real project reference, the untouched
            // consumer that calls the changed method; the consumer is anchored at the provider's change.
            File.WriteAllText(
                Path.Combine(root, "Provider", "Greeter.cs"),
                "namespace Provider;\npublic class Greeter\n{\n    public string Greet(string name, string suffix = \"\") => \"Hello \" + name + suffix;\n}\n"
            );

            ScanResult differential = scanner.Check("HEAD", ["architecture.boundary.ownership"]);

            await Assert.That(differential.Complete).IsTrue();
            await Assert.That(differential.Mode).IsEqualTo("differential");

            await Assert.That(differential.Candidates.Select(candidate => candidate.Item.Path).Distinct().ToArray()).IsEquivalentTo(
                new[] { "Consumer/Caller.cs", "Provider/Greeter.cs" }
            );

            ReviewItem consumer = differential.Candidates.Select(candidate => candidate.Item).Single(
                item => item.Path == "Consumer/Caller.cs"
            );

            await Assert.That(consumer.PrimaryAnchor!.Path).IsEqualTo("Provider/Greeter.cs");
            await Assert.That(consumer.PrimaryAnchor.Project).IsEqualTo("Provider/Provider.csproj");

            await Assert.That(
                differential.Candidates.Any(
                    candidate => candidate.Item.Symbol.Contains("Greet", StringComparison.Ordinal)
                        && candidate.Item.LocalityReason!.Contains("public boundary changed", StringComparison.Ordinal)
                )
            ).IsTrue();

            // Read-only: the scans left exactly the one intended edit in the worktree and created no Hygiene state.
            await Assert.That(Git(root, "status", "--porcelain")).IsEqualTo("M Provider/Greeter.cs");
            await Assert.That(Directory.Exists(Path.Combine(root, ".hygiene"))).IsFalse();
        }
        finally
        {
            ControlledDependencies.DeleteTree(root);
        }
    }

    [Test]
    public async Task DeletionOnlyDeltaOnARealRepositoryAttributesTheRemovedRelationshipToSurvivingAbstractions()
    {
        string root = Path.Combine(Path.GetTempPath(), "hygiene-sdk-del-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, ".gitignore"), "bin/\nobj/\n");
            File.WriteAllText(Path.Combine(root, "App.csproj"), string.Format(ProjectXml, ""));

            File.WriteAllText(
                Path.Combine(root, "Contracts.cs"),
                "public interface IKept { void A(); }\npublic interface IAlso { void B(); }\npublic interface IUnrelated { void C(); }\n"
            );

            File.WriteAllText(
                Path.Combine(root, "Worker.cs"),
                "public class Worker : IKept, IAlso\n{\n    public void A() { }\n    public void B() { }\n}\n"
            );

            Git(root, "init", "-q", "-b", "main");
            Git(root, "config", "user.email", "fixture@example.invalid");
            Git(root, "config", "user.name", "Fixture");
            Git(root, "config", "core.autocrlf", "false");
            Git(root, "add", "-A");
            Git(root, "commit", "-q", "-m", "base");
            Git(root, "rm", "-q", "Worker.cs");

            ScanResult result = new HygieneScanner(root).Check("HEAD", ["architecture.abstraction.necessity"]);

            await Assert.That(result.Complete).IsTrue();

            await Assert.That(
                result.Notes.Any(note => note.Contains("no project was loaded", StringComparison.Ordinal))
            ).IsFalse();

            await Assert.That(
                result.Candidates.Select(candidate => candidate.Item.Symbol).Where(symbol => symbol.StartsWith('I')).Where(
                    symbol => !symbol.Contains('.', StringComparison.Ordinal)
                ).Order().ToArray()
            )
                .IsEquivalentTo(
                    new[] { "IAlso", "IKept" }
                );

            await Assert.That(result.Candidates.Any(candidate => candidate.Item.Symbol == "IUnrelated")).IsFalse();
        }
        finally
        {
            ControlledDependencies.DeleteTree(root);
        }
    }
}
