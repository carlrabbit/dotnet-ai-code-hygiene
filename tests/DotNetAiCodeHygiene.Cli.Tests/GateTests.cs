using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using DotNetAiCodeHygiene.Core.Tests;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// The composed source path: the built CLI runs as a real process against one disposable committed SDK repository that has no
/// Hygiene profile, a stale pre-redesign <c>.hygiene</c> state and a deliberate edit. Real Git and real project acquisition serve
/// the process. The expectations are stated independently: the one edited member is the only candidate, nothing in the repository
/// changes besides the edit, and failures and incomplete analyses are never read as clean.
/// </summary>
[Category("Gate")]
public sealed class GateTests
{
    private static readonly string CliAssemblyPath = typeof(GateTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(
            attribute => attribute.Key == "CliAssemblyPath"
        ).Value!;

    private sealed record Outcome(
        int ExitCode,
        string Output,
        string Error
    );

    private static async Task<Outcome> Cli(string workingDirectory, params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet") {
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

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();
        return new Outcome(process.ExitCode, await output, await error);
    }

    private static async Task<string> Git(string root, params string[] arguments)
    {
        ProcessStartInfo start = new("git") {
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
        Task<string> output = process.StandardOutput.ReadToEndAsync();

        await process.WaitForExitAsync();
        return (await output).Trim();
    }

    [Test]
    public async Task BuiltCliScansTheExactCommitDeltaReadOnlyAndNeverTreatsFailuresOrIncompleteAnalysisAsClean()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-gate-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));
        Directory.CreateDirectory(Path.Combine(repo, ".hygiene", ".state"));

        try
        {
            await Git(repo, "init", "-q", "-b", "main");
            await Git(repo, "config", "user.email", "gate@example.invalid");
            await Git(repo, "config", "user.name", "Gate Fixture");
            await Git(repo, "config", "core.autocrlf", "false");
            await File.WriteAllTextAsync(Path.Combine(repo, ".gitignore"), "bin/\nobj/\n");

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            const string original = "public class Svc\n{\n    public int Helper(int v) { return v + 1; }\n    public int Other(int v) { return v + 2; }\n}\n";

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Svc.cs"), original);

            // Pre-redesign state is committed as consumer data and must be neither read nor rewritten.
            await File.WriteAllTextAsync(
                Path.Combine(repo, ".hygiene", "profile.json"),
                "{\"profile\":\"dotnet-11\",\"version\":3}"
            );

            await File.WriteAllTextAsync(Path.Combine(repo, ".hygiene", ".state", "baseline.json"), "{}");
            await Git(repo, "add", "-A");
            await Git(repo, "add", "-f", ".hygiene/.state/baseline.json");
            await Git(repo, "commit", "-q", "-m", "fixture");

            string head = await Git(repo, "rev-parse", "HEAD");

            // A clean delta needs no project load and reports nothing.
            Outcome clean = await Cli(repo, "check", "--base", "HEAD", "--output", "json");

            await Assert.That(clean.ExitCode).IsEqualTo(0);

            using (JsonDocument cleanJson = JsonDocument.Parse(clean.Output))
            {
                await Assert.That(cleanJson.RootElement.GetProperty("candidates").GetArrayLength()).IsEqualTo(0);
                await Assert.That(cleanJson.RootElement.GetProperty("findings").GetArrayLength()).IsEqualTo(0);
            }

            // The one deliberate edit: only the edited member is a test-contract candidate, in this one scan.
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Svc.cs"), original.Replace("v + 1", "v + 10"));

            string statusBefore = await Git(repo, "status", "--porcelain");

            Outcome edited = await Cli(
                repo,
                "check",
                "--base",
                "HEAD",
                "--rule",
                "tests.change-contract.coverage",
                "--output",
                "json"
            );

            await Assert.That(edited.ExitCode).IsEqualTo(0);
            await Assert.That(edited.Error).IsEmpty();

            using (JsonDocument json = JsonDocument.Parse(edited.Output))
            {
                await Assert.That(json.RootElement.GetProperty("baseCommit").GetString()).IsEqualTo(head);
                await Assert.That(json.RootElement.GetProperty("complete").GetBoolean()).IsTrue();

                JsonElement candidate = json.RootElement.GetProperty("candidates").EnumerateArray().Single().GetProperty(
                    "item"
                );

                await Assert.That(candidate.GetProperty("symbol").GetString()).Contains("Helper");
                await Assert.That(candidate.GetProperty("line").GetInt32()).IsEqualTo(3);
            }

            await Assert.That(await Git(repo, "status", "--porcelain")).IsEqualTo(statusBefore);
            await Assert.That(await Git(repo, "rev-parse", "HEAD")).IsEqualTo(head);

            await Assert.That(await File.ReadAllTextAsync(Path.Combine(repo, ".hygiene", "profile.json"))).IsEqualTo(
                "{\"profile\":\"dotnet-11\",\"version\":3}"
            );

            // A changed C# file that no project includes cannot be analyzed: the result is incomplete (exit 5), not clean.
            await File.WriteAllTextAsync(Path.Combine(repo, "Loose.cs"), "public class Loose { }\n");

            Outcome incomplete = await Cli(repo, "check", "--base", "HEAD", "--output", "json");

            await Assert.That(incomplete.ExitCode).IsEqualTo(5);

            // Malformed configuration fails before analysis with a product error.
            await File.WriteAllTextAsync(Path.Combine(repo, ".hygiene", "config.json"), "{ not json");

            Outcome malformed = await Cli(repo, "check");

            await Assert.That(malformed.ExitCode).IsEqualTo(3);
        }
        finally
        {
            ControlledDependencies.DeleteTree(repo);
        }
    }
}
