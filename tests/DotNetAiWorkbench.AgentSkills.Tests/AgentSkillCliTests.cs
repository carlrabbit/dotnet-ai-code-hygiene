using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace DotNetAiWorkbench.AgentSkills.Tests;

public sealed class AgentSkillCliTests
{
    [Test]
    public async Task ShowWritesExactCanonicalBytesFromADirectoryOutsideAnyRepository()
    {
        foreach (ToolUnderTest tool in ToolUnderTest.All)
        {
            using TempArea area = new();
            ProcessOutcome show = await RunToolAsync(tool.CliAssemblyPath, area.Path, "skill", "show");

            await Assert.That(show.ExitCode).IsEqualTo(0);
            await Assert.That(show.Stderr).IsEmpty();

            await Assert.That(Convert.ToBase64String(show.Stdout)).IsEqualTo(
                Convert.ToBase64String(await File.ReadAllBytesAsync(tool.CanonicalSkillPath))
            );

            await Assert.That(Directory.EnumerateFileSystemEntries(area.Path).Any()).IsFalse();
        }
    }

    [Test]
    public async Task SyncFromRelativeRootInstallsAllThreeSkillsIdempotentlyWithExactParity()
    {
        using TempArea area = new();

        foreach (ToolUnderTest tool in ToolUnderTest.All)
        {
            ProcessOutcome first = await RunToolAsync(
                tool.CliAssemblyPath,
                area.Path,
                "skill",
                "sync",
                "--target",
                Path.Combine(".agents", "skills")
            );

            await Assert.That(first.ExitCode).IsEqualTo(0);
            await Assert.That(Encoding.UTF8.GetString(first.Stdout)).StartsWith("created ");

            string installed = Path.Combine(area.Path, ".agents", "skills", tool.SkillName, "SKILL.md");

            await Assert.That(Convert.ToBase64String(await File.ReadAllBytesAsync(installed))).IsEqualTo(
                Convert.ToBase64String(await File.ReadAllBytesAsync(tool.CanonicalSkillPath))
            );

            ProcessOutcome second = await RunToolAsync(
                tool.CliAssemblyPath,
                area.Path,
                "skill",
                "sync",
                "--target",
                Path.Combine(".agents", "skills")
            );

            await Assert.That(second.ExitCode).IsEqualTo(0);
            await Assert.That(Encoding.UTF8.GetString(second.Stdout)).StartsWith("unchanged ");
        }

        string[] installedSkills = Directory.GetDirectories(Path.Combine(area.Path, ".agents", "skills"))
            .Select(
                path => Path.GetFileName(path) ?? ""
            )
            .OrderBy(
                name => name,
                StringComparer.Ordinal
            )
            .ToArray();

        await Assert.That(string.Join(",", installedSkills)).IsEqualTo(
            "dotnet-agenttrace,dotnet-autoformat,dotnet-hygiene"
        );
    }

    [Test]
    public async Task ConflictAndForceAreExplicitAndScopedThroughTheCliProcess()
    {
        using TempArea area = new();
        string root = Path.Combine(area.Path, "skills");
        ToolUnderTest autoformat = ToolUnderTest.All[0], hygiene = ToolUnderTest.All[1];

        await RunToolAsync(autoformat.CliAssemblyPath, area.Path, "skill", "sync", "--target", root);
        await RunToolAsync(hygiene.CliAssemblyPath, area.Path, "skill", "sync", "--target", root);

        string autoformatSkill = Path.Combine(root, autoformat.SkillName, "SKILL.md");
        string edited = File.ReadAllText(autoformatSkill) + "Local note added by a person.\n";

        File.WriteAllText(autoformatSkill, edited);

        ProcessOutcome refused = await RunToolAsync(
            autoformat.CliAssemblyPath,
            area.Path,
            "skill",
            "sync",
            "--target",
            root
        );

        await Assert.That(refused.ExitCode).IsEqualTo(AgentSkillExitCodes.Conflict);
        await Assert.That(refused.Stderr).Contains("--force");
        await Assert.That(File.ReadAllText(autoformatSkill)).IsEqualTo(edited);

        ProcessOutcome sibling = await RunToolAsync(
            hygiene.CliAssemblyPath,
            area.Path,
            "skill",
            "sync",
            "--target",
            root
        );

        await Assert.That(sibling.ExitCode).IsEqualTo(0);
        await Assert.That(Encoding.UTF8.GetString(sibling.Stdout)).StartsWith("unchanged ");

        ProcessOutcome forced = await RunToolAsync(
            autoformat.CliAssemblyPath,
            area.Path,
            "skill",
            "sync",
            "--target",
            root,
            "--force"
        );

        await Assert.That(forced.ExitCode).IsEqualTo(0);
        await Assert.That(Encoding.UTF8.GetString(forced.Stdout)).StartsWith("replaced ");

        await Assert.That(Convert.ToBase64String(await File.ReadAllBytesAsync(autoformatSkill))).IsEqualTo(
            Convert.ToBase64String(await File.ReadAllBytesAsync(autoformat.CanonicalSkillPath))
        );
    }

    [Test]
    public async Task SkillCommandsNeverMutateAGitRepositoryOrCreateProductState()
    {
        using TempArea area = new();

        await RunProcessAsync("git", area.Path, "init", "-q");

        string sample = Path.Combine(area.Path, "Sample.cs");

        await File.WriteAllTextAsync(sample, "class   Sample{}\n");

        ProcessOutcome statusBefore = await RunProcessAsync(
            "git",
            area.Path,
            "status",
            "--porcelain=v1",
            "--untracked-files=all"
        );

        foreach (ToolUnderTest tool in ToolUnderTest.All)
        {
            await Assert.That((await RunToolAsync(tool.CliAssemblyPath, area.Path, "skill", "show")).ExitCode).IsEqualTo(
                0
            );
        }

        ProcessOutcome statusAfterShow = await RunProcessAsync(
            "git",
            area.Path,
            "status",
            "--porcelain=v1",
            "--untracked-files=all"
        );

        await Assert.That(Encoding.UTF8.GetString(statusAfterShow.Stdout)).IsEqualTo(
            Encoding.UTF8.GetString(statusBefore.Stdout)
        );

        foreach (ToolUnderTest tool in ToolUnderTest.All)
        {
            await Assert.That(
                (await RunToolAsync(tool.CliAssemblyPath, area.Path, "skill", "sync", "--target", ".agents/skills")).ExitCode
            ).IsEqualTo(
                0
            );
        }

        // Sync may add files only beneath the explicitly named skills root and must leave the dirty source file alone.
        string[] changedLines = Encoding.UTF8.GetString(
            (await RunProcessAsync("git", area.Path, "status", "--porcelain=v1", "--untracked-files=all")).Stdout
        )
            .Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries
            );

        await Assert.That(changedLines.Contains("?? Sample.cs")).IsTrue();

        await Assert.That(
            changedLines.Where(
                line => !line.StartsWith("?? .agents/skills/", StringComparison.Ordinal) && line != "?? Sample.cs"
            ).Any()
        ).IsFalse();

        await Assert.That(await File.ReadAllTextAsync(sample)).IsEqualTo("class   Sample{}\n");
        await Assert.That(File.Exists(Path.Combine(area.Path, ".editorconfig"))).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(area.Path, ".hygiene"))).IsFalse();
        await Assert.That(Directory.Exists(Path.Combine(area.Path, ".agenttrace"))).IsFalse();
    }

    [Test]
    public async Task EveryToolListsSkillCommandsAndKeepsItsExistingRouting()
    {
        using TempArea area = new();

        foreach (ToolUnderTest tool in ToolUnderTest.All)
        {
            ProcessOutcome help = await RunToolAsync(tool.CliAssemblyPath, area.Path, "--help");

            await Assert.That(help.ExitCode).IsEqualTo(0);
            await Assert.That(Encoding.UTF8.GetString(help.Stdout)).Contains("skill");

            ProcessOutcome skillHelp = await RunToolAsync(tool.CliAssemblyPath, area.Path, "skill", "--help");

            await Assert.That(skillHelp.ExitCode).IsEqualTo(0);
            await Assert.That(Encoding.UTF8.GetString(skillHelp.Stdout)).Contains("show");
            await Assert.That(Encoding.UTF8.GetString(skillHelp.Stdout)).Contains("sync");
        }

        ProcessOutcome version = await RunToolAsync(ToolUnderTest.All[0].CliAssemblyPath, area.Path, "--version");

        string expectedVersion = FileVersionInfo.GetVersionInfo(ToolUnderTest.All[0].CliAssemblyPath).ProductVersion!.Split(
            '+'
        )[0];

        await Assert.That(Encoding.UTF8.GetString(version.Stdout).Trim()).IsEqualTo(expectedVersion);
    }

    private static async Task<ProcessOutcome> RunToolAsync(
        string cliAssemblyPath,
        string workingDirectory,
        params string[] arguments
    )
    {
        string[] full = [cliAssemblyPath, .. arguments];

        return await RunProcessAsync("dotnet", workingDirectory, full);
    }

    private static async Task<ProcessOutcome> RunProcessAsync(
        string fileName,
        string workingDirectory,
        params string[] arguments
    )
    {
        ProcessStartInfo info = new(fileName)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info) ?? throw new InvalidOperationException(
            $"Could not start '{fileName}'."
        );

        using MemoryStream stdout = new();
        Task copy = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        Task<string> stderr = process.StandardError.ReadToEndAsync();

        await process.WaitForExitAsync();
        await copy;
        return new ProcessOutcome(process.ExitCode, stdout.ToArray(), await stderr);
    }
}

/// <summary>The three executables under test, with the canonical source file each embeds.</summary>
internal sealed record ToolUnderTest(
    string SkillName,
    string CliAssemblyPath,
    string CanonicalSkillPath
)
{
    public static IReadOnlyList<ToolUnderTest> All
    {
        get;
    } =
    [
        new("dotnet-autoformat", Metadata("AutoformatCliAssemblyPath"), SkillSource("DotNetAiWorkbench.Autoformat.Cli")),
        new("dotnet-hygiene", Metadata("HygieneCliAssemblyPath"), SkillSource("DotNetAiCodeHygiene.Cli")),
        new("dotnet-agenttrace", Metadata("AgentTraceCliAssemblyPath"), SkillSource("DotNetAiWorkbench.AgentTrace.Cli")),
    ];

    private static string Metadata(string key) =>
        typeof(ToolUnderTest).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(
            attribute => attribute.Key == key
        ).Value
        ?? throw new InvalidOperationException($"Missing test metadata '{key}'.");

    private static string SkillSource(string project) =>
        Path.GetFullPath(Path.Combine(Metadata("WorkbenchRoot"), "src", project, "Skill", "SKILL.md"));
}

/// <summary>The observable result of a child process.</summary>
internal sealed record ProcessOutcome(
    int ExitCode,
    byte[] Stdout,
    string Stderr
);
