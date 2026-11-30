using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using TUnit.Core;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// The one representative composed source path: the built Hygiene CLI runs as a real process against a disposable committed
/// SDK repository. It proves real command wiring, real Git and SDK acquisition, truthful JSON output and that no source,
/// index or HEAD is changed. Lifecycle branches are covered by the Unit and Interop classes, not repeated here.
/// </summary>
[Category("Gate")]
public sealed class GateTests
{
    private static readonly string CliAssemblyPath = GetCliAssemblyPath();

    [Test]
    public async Task BuiltCliChecksCommittedSdkRepositoryWithoutMutatingSourceOrHistory()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-gate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(repo, "src"));
        try
        {
            await Git(repo, "init", "-q");
            await Git(repo, "config", "user.email", "gate@example.invalid");
            await Git(repo, "config", "user.name", "Gate Fixture");
            await File.WriteAllTextAsync(Path.Combine(repo, ".gitignore"), "**/bin/\n**/obj/\n**/.hygiene/.state/\n");
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string source = Path.Combine(repo, "src", "Undocumented.cs");
            await File.WriteAllTextAsync(source, "public class Undocumented { }\n");
            await Git(repo, "add", "-A");
            await Git(repo, "commit", "-q", "-m", "fixture source");

            CliOutcome bootstrap = await Cli(repo, "bootstrap", "--output", "json");
            await Assert.That(bootstrap.ExitCode).IsEqualTo(0);
            await Git(repo, "add", "-A");
            await Git(repo, "commit", "-q", "-m", "fixture profile");
            string headBefore = await Git(repo, "rev-parse", "HEAD");
            string sourceBefore = await File.ReadAllTextAsync(source);

            CliOutcome check = await Cli(repo, "check", "--output", "json");

            await Assert.That(check.ExitCode).IsEqualTo(0);
            await Assert.That(check.StandardError).IsEmpty();
            using JsonDocument json = JsonDocument.Parse(check.StandardOutput);
            // Independent oracle: the source declares an undocumented public type, so the summary rule must report exactly that symbol.
            string[] reported = json.RootElement.GetProperty("findings").EnumerateArray()
                .Where(finding => finding.GetProperty("ruleId").GetString() == "docs.summary.required")
                .Select(finding => finding.GetProperty("path").GetString() + "|" + finding.GetProperty("symbol").GetString())
                .ToArray();
            await Assert.That(reported.Contains("src/Undocumented.cs|Undocumented")).IsTrue();

            await Assert.That(await Git(repo, "rev-parse", "HEAD")).IsEqualTo(headBefore);
            await Assert.That(await Git(repo, "status", "--porcelain")).IsEmpty();
            await Assert.That(await File.ReadAllTextAsync(source)).IsEqualTo(sourceBefore);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    private static async Task<CliOutcome> Cli(string workingDirectory, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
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
        var start = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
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
            .Single(attribute => attribute.Key == "CliAssemblyPath")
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

    private sealed record CliOutcome(int ExitCode, string StandardOutput, string StandardError);
}
