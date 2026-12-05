using System.Text.Json;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;
using TUnit.Core;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// Regression for the retired executable-managed package lifecycle (M0038 REM-02). The autonomous lifecycle may run SDK
/// commands (formatter verification and dependency restore) but must never request runtime package management: no
/// <c>dotnet tool</c> install, list, update or search, and no detached helper. The recording boundary captures every
/// <c>dotnet</c> invocation of the real command path; the tool is not replaced, so the assertion holds for whichever
/// workbench version this build carries (the retired stable and preview branches no longer exist in product code).
/// </summary>
[Category("Unit")]
public sealed class CliAutonomousNoPackageManagementUnitTests
{
    [Test]
    public async Task AutonomousLifecycleRequestsNoPackageManagementOrDiscovery()
    {
        using var workspace = CliWorkspace.Create("hygiene-no-package-management");
        workspace.Write("src/Fixture.cs", "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 1; }\n");
        await workspace.PrepareAcceptedBaselineAsync();
        workspace.Commit("accepted baseline");

        var dotNetInvocations = new List<string[]>();
        HygieneDependencies dependencies = ControlledDependencies.Scripted(workspace.Git) with
        {
            DotNet = (_, arguments) =>
            {
                dotNetInvocations.Add(arguments.ToArray());
                return arguments.Count > 0 && arguments[0] == "format"
                    ? new ExternalCommandResult(0, "", "")
                    : throw new InvalidOperationException("Unexpected dotnet invocation in the autonomous lifecycle: " + string.Join(' ', arguments));
            },
        };

        ProcessResult result = await workspace.RunWith(dependencies, "--output", "json");

        // The ordinary successful branch of the accepted-baseline lifecycle: parsed JSON, the gate lifecycle and no update state.
        await Assert.That(result.ExitCode).IsEqualTo(0);
        using JsonDocument report = JsonDocument.Parse(result.StandardOutput);
        await Assert.That(report.RootElement.GetProperty("lifecycle").GetString()).IsEqualTo("gate");
        await Assert.That(report.RootElement.TryGetProperty("releaseUpdate", out _)).IsFalse();
        await Assert.That(result.StandardOutput + result.StandardError).DoesNotContain("releaseUpdate");
        await Assert.That(dotNetInvocations.Where(arguments => arguments.Length > 0 && arguments[0] == "tool")).IsEmpty();
        await Assert.That(dotNetInvocations.Where(arguments => arguments.Contains("--tool-path") || arguments.Contains("--global") || arguments.Contains("--local"))).IsEmpty();
    }
}
