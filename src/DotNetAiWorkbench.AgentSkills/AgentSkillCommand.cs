using System.CommandLine;
using DotNetAiWorkbench.ExecutionMetrics;
using DotNetAiWorkbench.ExecutionMetrics.CommandLine;

namespace DotNetAiWorkbench.AgentSkills;

/// <summary>The <c>skill</c> command group and its known <c>--target</c> option.</summary>
public sealed record AgentSkillCommandGroup(Command Command, Option<string> TargetOption);

/// <summary>Builds the shared <c>skill show</c> and <c>skill sync --target</c> command group for one tool.</summary>
public static class AgentSkillCommand
{
    /// <summary>Creates the <c>skill</c> command group that exposes the given canonical skill.</summary>
    /// <param name="skill">The tool-owned skill.</param>
    /// <param name="metrics">Optional opt-in metrics wrapper; when null the commands run exactly as before.</param>
    /// <returns>The command group, ready to add to the tool's root command.</returns>
    public static Command Create(AgentSkillDefinition skill, MetricsCommandOptions? metrics = null) => CreateGroup(skill, metrics).Command;

    /// <summary>Creates the group together with its known <c>--target</c> option, so a host can protect the skill root by value.</summary>
    public static AgentSkillCommandGroup CreateGroup(AgentSkillDefinition skill, MetricsCommandOptions? metrics = null)
    {
        var group = new Command("skill", "Show or synchronize this tool's self-contained Agent Skill. These actions do not run the tool's own operations.");

        var show = new Command("show", "Write the complete canonical SKILL.md to stdout. Reads and writes no files.");
        show.SetAction(parse => metrics is null
            ? Show(skill)
            : metrics.Execute(parse, "skill.show", () => [Environment.CurrentDirectory], () => [], _ => Show(skill), Console.Error));

        var target = new Option<string>("--target")
        {
            Required = true,
            Description = "Skills root directory. The skill is created at <root>/<skill-name>/SKILL.md; relative paths resolve from the current directory.",
        };
        var force = new Option<bool>("--force")
        {
            Description = "Replace conflicting SKILL.md and ownership metadata inside this skill's own directory only. Sibling skills and unrelated files are preserved.",
        };
        var sync = new Command("sync", "Create or safely update this skill under an explicit skills root.");
        sync.Options.Add(target);
        sync.Options.Add(force);
        sync.SetAction(parse => metrics is null
            ? Run(() => Sync(skill, parse.GetValue(target) ?? "", parse.GetValue(force)))
            : metrics.Execute(
                parse,
                "skill.sync",
                () => SkillProtectedDirectories(parse.GetValue(target)),
                () => [],
                _ => Run(() => Sync(skill, parse.GetValue(target) ?? "", parse.GetValue(force))),
                Console.Error));

        group.Subcommands.Add(show);
        group.Subcommands.Add(sync);
        return new AgentSkillCommandGroup(group, target);
    }

    /// <summary>The working directory, its actual worktree root when present, and the explicit skill target root.</summary>
    private static string[] SkillProtectedDirectories(string? targetRoot)
    {
        var directories = new List<string> { Environment.CurrentDirectory };
        string? worktree = ExecutionReportDestination.WorktreeRootOf(Environment.CurrentDirectory);
        if (worktree is not null) { directories.Add(worktree); }
        if (!string.IsNullOrWhiteSpace(targetRoot)) { directories.Add(Path.GetFullPath(targetRoot)); }
        return directories.ToArray();
    }

    private static int Show(AgentSkillDefinition skill)
    {
        Stream stdout = Console.OpenStandardOutput();
        stdout.Write(skill.Content.Span);
        stdout.Flush();
        return 0;
    }

    private static int Sync(AgentSkillDefinition skill, string targetRoot, bool force)
    {
        AgentSkillSyncResult result = AgentSkillSync.Sync(skill, targetRoot, force);
        Console.WriteLine($"{result.Status.ToString().ToLowerInvariant()} {result.SkillFilePath}");
        return 0;
    }

    private static int Run(Func<int> action)
    {
        try
        {
            return action();
        }
        catch (AgentSkillException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return exception.ExitCode;
        }
    }
}
