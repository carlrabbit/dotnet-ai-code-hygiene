using System.Text.Json;
using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Cli.Tests;

public sealed partial class CliWorkflowUnitTests
{
    private const string FixtureSource = "public class Fixture{public void Run(){}}\n";

    [Test]
    public async Task FormatterSwitchesAreRemovedAndFormatReportsItsOutcomeThroughTheSeam()
    {
        using var workspace = CliWorkspace.Create("hygiene-formatter-seam");

        workspace.Write("src/Fixture.csproj", ProjectFile);
        workspace.Write("src/Fixture.cs", "public class Fixture{public void Run(){}}");
        workspace.Commit("clean fixture");

        string file = Path.Combine(workspace.Root, "src", "Fixture.cs");

        // Removed switches are rejected by the real Autoformat path validation (see CliNormalizationInteropTests), not here.
        // The formatter outcome is the operation's result: the reported paths and counts come from the seam, not from a rewrite.
        int calls = 0;

        workspace.Formatter = (command, paths) => ++calls == 1
            ? new RewriteResult(command, 1, 1, 0, ["src/Fixture.cs"], ["format.csharp.sdk.whitespace"])
            : new RewriteResult(command, 1, 0, 1, [], []);

        ProcessResult format = await workspace.Run("format", "src/Fixture.cs", "--output", "json");

        await Assert.That(format.ExitCode).IsEqualTo(0);

        using JsonDocument formatted = JsonDocument.Parse(format.StandardOutput);

        await Assert.That(formatted.RootElement.TryGetProperty("checkOnly", out _)).IsFalse();

        await Assert.That(
            formatted.RootElement.GetProperty("changedPaths").EnumerateArray().Any(
                path => path.GetString() == "src/Fixture.cs"
            )
        ).IsTrue();

        // A repeated pass reports no change, so a checkpoint after formatting is not followed by mutation.
        workspace.Commit("formatted fixture");

        ProcessResult repeat = await workspace.Run("format", "src/Fixture.cs", "--output", "json");
        using JsonDocument repeated = JsonDocument.Parse(repeat.StandardOutput);

        await Assert.That(repeated.RootElement.GetProperty("changedCount").GetInt32()).IsEqualTo(0);

        // A dirty worktree is refused before the formatter runs, and its bytes stay exactly as they were.
        workspace.Edit("src/Fixture.cs", "public class Fixture{public void Run(){}}\n");

        byte[] dirty = await File.ReadAllBytesAsync(file);
        ProcessResult rejected = await workspace.Run("normalize");

        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
        await Assert.That((await File.ReadAllBytesAsync(file)).AsSpan().SequenceEqual(dirty)).IsTrue();
        await Assert.That(calls).IsEqualTo(2);
    }

    [Test]
    public async Task ManualNormalizeRequiresValidHeadEvenWhenUnbornRepositoryIsClean()
    {
        using var workspace = CliWorkspace.CreateUnborn("hygiene-unborn-format");

        workspace.Write("Fixture.csproj", ProjectFile);

        string source = Path.Combine(workspace.Root, "Fixture.cs");

        File.WriteAllText(source, FixtureSource);

        byte[] before = await File.ReadAllBytesAsync(source);
        ProcessResult rejected = await workspace.Run("normalize", "Fixture.cs");

        await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
        await Assert.That(rejected.StandardError).Contains("valid Git HEAD recovery checkpoint");
        await Assert.That((await File.ReadAllBytesAsync(source)).AsSpan().SequenceEqual(before)).IsTrue();
    }
}
