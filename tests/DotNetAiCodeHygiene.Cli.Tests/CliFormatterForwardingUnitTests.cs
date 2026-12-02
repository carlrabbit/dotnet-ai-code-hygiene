using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// Format and normalize argument forwarding on controlled formatter outcomes: the parser keeps only defined options, and every
/// positional token (including removed switches, which are not options) is forwarded to the formatter operation unchanged.
/// Rejection of such tokens is Autoformat's explicit-file validation, verified in <c>RewriteEngineRoutingUnitTests</c>.
/// </summary>
[Category("Unit")]
public sealed class CliFormatterForwardingUnitTests
{
    [Test]
    public async Task FormatAndNormalizeForwardPositionalTokensToTheFormatterOperation()
    {
        using var workspace = CliWorkspace.Create("hygiene-formatter-forwarding");

        workspace.Write(
            "src/Fixture.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
        );

        workspace.Write("src/Fixture.cs", "public class Fixture { }\n");
        workspace.Commit("clean fixture");

        List<string> forwarded = new();

        workspace.Formatter = (command, paths) =>
        {
            forwarded.Add(command + " " + string.Join(' ', paths));
            return new RewriteResult(command, paths.Length, 0, paths.Length, [], []);
        };

        ProcessResult format = await workspace.Run("format", "--check");
        ProcessResult normalize = await workspace.Run("normalize", "--changed");
        ProcessResult explicitFile = await workspace.Run("format", "src/Fixture.cs", "--output", "json");

        await Assert.That(format.ExitCode).IsEqualTo(0);
        await Assert.That(normalize.ExitCode).IsEqualTo(0);
        await Assert.That(explicitFile.ExitCode).IsEqualTo(0);

        await Assert.That(forwarded).IsEquivalentTo(
            new[] { "format --check", "normalize --changed", "format src/Fixture.cs" }
        );
    }
}
