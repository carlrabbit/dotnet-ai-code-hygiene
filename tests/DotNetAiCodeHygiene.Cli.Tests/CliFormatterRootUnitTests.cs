using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// Formatter operations are keyed by the repository root, not by the directory a command was invoked from: an autonomous
/// lifecycle started in a subdirectory still asks the formatter for the root's normalize pass and root-relative paths.
/// </summary>
[Category("Unit")]
public sealed class CliFormatterRootUnitTests
{
    [Test]
    public async Task AutonomousFormatterPassIsKeyedByTheRepositoryRootWhenInvokedFromASubdirectory()
    {
        using var workspace = CliWorkspace.Create("hygiene-formatter-root");

        workspace.Write(
            "src/Fixture.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
        );

        workspace.Write("src/Nested/Fixture.cs", "public class Fixture { }\n");
        workspace.Commit("fixture checkpoint");

        List<string> formatterRoots = new();

        HygieneDependencies dependencies = ControlledDependencies.Scripted(workspace.Git) with
        {
            Formatter = root =>
            {
                formatterRoots.Add(root);
                return (command, _) => new RewriteResult(command, 0, 0, 0, [], []);
            },
        };

        ProcessResult result = await workspace.RunFromSubdirectory(
            "src/Nested",
            dependencies,
            "bootstrap",
            "--output",
            "json"
        );

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(formatterRoots.Count).IsGreaterThan(0);

        string expected = Path.GetFullPath(workspace.Root).TrimEnd(Path.DirectorySeparatorChar);

        await Assert.That(
            formatterRoots.All(root => Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) == expected)
        ).IsTrue();
    }
}
