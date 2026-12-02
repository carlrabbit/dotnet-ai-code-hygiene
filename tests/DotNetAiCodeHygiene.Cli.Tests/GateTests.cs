using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// The one representative composed source path: the built Hygiene CLI runs as a real process, once, against a disposable
/// committed SDK repository. Real Git and project acquisition serve the process; the valid current profile is written in-process
/// with controlled SDK evaluation, so setup runs no CLI lifecycle, normalization or repeated SDK evaluation. The check targets a
/// deliberate eligible source, whose review item the test states independently, and must leave source, HEAD and index unchanged.
/// </summary>
[Category("Gate")]
public sealed class GateTests
{
    private static readonly string CliAssemblyPath = GetCliAssemblyPath();

    [Test]
    public async Task BuiltCliChecksTargetedSourceOnCommittedSdkRepositoryWithoutMutatingSourceOrHistory()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-gate-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await Git(repo, "init", "-q");
            await Git(repo, "config", "user.email", "gate@example.invalid");
            await Git(repo, "config", "user.name", "Gate Fixture");
            await File.WriteAllTextAsync(Path.Combine(repo, ".gitignore"), "**/bin/\n**/obj/\n**/.hygiene/.state/\n");

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string undocumented = Path.Combine(repo, "src", "Undocumented.cs");

            await File.WriteAllTextAsync(undocumented, "public class Undocumented { }\n");

            string api = Path.Combine(repo, "src", "Api.cs");

            await File.WriteAllTextAsync(
                api,
                "/// <summary>Provides a stable API for callers.</summary>\npublic sealed class Api { public int Value => 1; }\n"
            );

            // The profile is a current supported state written in-process with controlled evaluation; no CLI lifecycle runs here.
            _ = new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();
            await Git(repo, "add", "-A");
            await Git(repo, "commit", "-q", "-m", "fixture source and profile");

            string headBefore = await Git(repo, "rev-parse", "HEAD");
            string sourceBefore = await File.ReadAllTextAsync(api);

            // The deliberate, eligible targeted source: the one process invocation of the gate.
            CliOutcome check = await Cli(repo, "check", "src/Api.cs", "--output", "json");

            await Assert.That(check.ExitCode).IsEqualTo(0);
            await Assert.That(check.StandardError).IsEmpty();

            using JsonDocument json = JsonDocument.Parse(check.StandardOutput);

            // Independent oracle: the targeted file declares one documented type, so the review population and sample are that
            // one symbol; the undocumented file is outside the target and must not be reported.
            JsonElement quality = json.RootElement.GetProperty("reviewBatches").EnumerateArray()
                .Single(
                    batch => batch.GetProperty("ruleId").GetString() == "docs.summary.quality.review"
                );

            await Assert.That(quality.GetProperty("sampleCount").GetInt32()).IsEqualTo(1);

            await Assert.That(
                quality.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("symbol").GetString()).ToArray()
            ).IsEquivalentTo(
                new[] { "Api" }
            );

            await Assert.That(
                json.RootElement.GetProperty("findings").EnumerateArray().Any(
                    finding => finding.GetProperty("path").GetString() == "src/Undocumented.cs"
                )
            ).IsFalse();

            await Assert.That(await Git(repo, "rev-parse", "HEAD")).IsEqualTo(headBefore);
            await Assert.That(await Git(repo, "status", "--porcelain")).IsEmpty();
            await Assert.That(await File.ReadAllTextAsync(api)).IsEqualTo(sourceBefore);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    private static async Task<CliOutcome> Cli(string workingDirectory, params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        start.ArgumentList.Add(CliAssemblyPath);

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["DOTNET_HYGIENE_SKIP_UPDATE"] = "1";

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();
        return new CliOutcome(process.ExitCode, await output, await error);
    }

    private static async Task<string> Git(string workingDirectory, params string[] arguments)
    {
        ProcessStartInfo start = new("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("git " + string.Join(' ', arguments) + ": " + await error);
        }

        return (await output).Trim();
    }

    private static string GetCliAssemblyPath()
    {
        string configuredPath = typeof(GateTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(
                attribute => attribute.Key == "CliAssemblyPath"
            )
            .Value!;

        return Path.GetFullPath(configuredPath);
    }

    /// <summary>Git writes read-only object files on Windows; clear the attribute before removing each entry.</summary>
    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, true);
    }

    private sealed record CliOutcome(
        int ExitCode,
        string StandardOutput,
        string StandardError
    );
}
