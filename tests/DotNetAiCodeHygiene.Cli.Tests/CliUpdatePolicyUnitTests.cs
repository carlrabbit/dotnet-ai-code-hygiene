using System.Reflection;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// External tool-update policy with controlled process effects: the discovery invocations are checked by identity (the
/// package, the isolated stage and the verb), their results are supplied by the test, and no replacement helper starts.
/// The policy decisions (preview no-update, current, unavailable discovery) are the product's; no NuGet source is queried.
/// </summary>
[Category("Unit")]
public sealed class CliUpdatePolicyUnitTests
{
    private const string PackageId = "DotNetAiCodeHygiene.Tool";

    [Test]
    public async Task ReleaseDiscoveryUsesOnlyIsolatedStageInvocationsAndStartsNoReplacement()
    {
        using var workspace = CliWorkspace.Create("hygiene-update-current");

        string running = typeof(HygieneCommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split(
            '+'
        )[0];

        bool preview = ReleaseVersion.TryParse(running, out ReleaseVersion? version) && version.IsPrerelease;
        List<string[]> invocations = new();
        List<string[]> helperStarts = new();

        HygieneDependencies dependencies = ControlledDependencies.Scripted(workspace.Git) with
        {
            DotNet = (
                _,
                _,
                arguments
            ) =>
            {
                invocations.Add(arguments.ToArray());

                string installedList = $"{{\"data\":[{{\"packageId\":\"{PackageId}\",\"version\":\"{running}\"}}]}}";

                return arguments[0] == "tool" && arguments[1] == "list"
                    ? new ExternalCommandResult(0, installedList, "")
                    : new ExternalCommandResult(0, "", "");
            },
            DetachedStart = (_, arguments) => helperStarts.Add(arguments.ToArray()),
        };

        ProcessResult result = await workspace.RunWithReleaseDiscovery(dependencies, "--output", "json");

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(helperStarts).IsEmpty();

        if (preview)
        {
            // A preview installation is never replaced automatically, so discovery is not started at all.
            await Assert.That(invocations).IsEmpty();
            return;
        }

        await Assert.That(invocations.Count).IsEqualTo(2);
        await Assert.That(string.Join(' ', invocations[0].Take(3))).IsEqualTo("tool install " + PackageId);
        await Assert.That(invocations[0]).Contains("--tool-path");
        await Assert.That(string.Join(' ', invocations[1].Take(2))).IsEqualTo("tool list");
    }

    [Test]
    public async Task UnavailableDiscoveryContinuesWithTheInstalledToolWithoutReplacement()
    {
        using var workspace = CliWorkspace.Create("hygiene-update-unavailable");

        string running = typeof(HygieneCommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split(
            '+'
        )[0];

        bool preview = ReleaseVersion.TryParse(running, out ReleaseVersion? version) && version.IsPrerelease;
        List<string[]> invocations = new();
        List<string[]> helperStarts = new();

        HygieneDependencies dependencies = ControlledDependencies.Scripted(workspace.Git) with
        {
            DotNet = (
                _,
                _,
                arguments
            ) =>
            {
                invocations.Add(arguments.ToArray());
                return new ExternalCommandResult(1, "", "error NU1301: the configured package source is unavailable");
            },
            DetachedStart = (_, arguments) => helperStarts.Add(arguments.ToArray()),
        };

        ProcessResult result = await workspace.RunWithReleaseDiscovery(dependencies, "--output", "json");

        // Discovery failure is reported as unavailability, never as a replacement; the lifecycle still runs on the installed tool.
        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(helperStarts).IsEmpty();
        await Assert.That(invocations.Count).IsEqualTo(preview ? 0 : 1);
    }
}
