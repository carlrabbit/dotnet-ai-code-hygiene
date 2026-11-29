using System.CommandLine;

namespace DotNetAiWorkbench.AgentSkills;

/// <summary>Builds the shared <c>skill show</c> and <c>skill sync --target</c> command group for one tool.</summary>
public static class AgentSkillCommand
{
    /// <summary>Creates the <c>skill</c> command group that exposes the given canonical skill.</summary>
    /// <param name="skill">The tool-owned skill.</param>
    /// <returns>The command group, ready to add to the tool's root command.</returns>
    public static Command Create(AgentSkillDefinition skill)
    {
        Command group = new(
            "skill",
            "Show or synchronize this tool's self-contained Agent Skill. These actions do not run the tool's own operations."
        );

        Command show = new(
            "show",
            "Write the complete canonical SKILL.md to stdout. Reads and writes no files."
        );

        show.SetAction(
            _ =>
            {
                Stream stdout = Console.OpenStandardOutput();

                stdout.Write(skill.Content.Span);
                stdout.Flush();
                return 0;
            }
        );

        Option<string> target = new(
            "--target"
        )
        {
            Required = true,
            Description = "Skills root directory. The skill is created at <root>/<skill-name>/SKILL.md; relative paths resolve from the current directory.",
        };
        Option<bool> force = new(
            "--force"
        )
        {
            Description = "Replace conflicting SKILL.md and ownership metadata inside this skill's own directory only. Sibling skills and unrelated files are preserved.",
        };
        Command sync = new("sync", "Create or safely update this skill under an explicit skills root.");

        sync.Options.Add(target);
        sync.Options.Add(force);
        sync.SetAction(
            parse => Run(
                () =>
                {
                    AgentSkillSyncResult result = AgentSkillSync.Sync(
                        skill,
                        parse.GetValue(target) ?? "",
                        parse.GetValue(force)
                    );

                    Console.WriteLine($"{result.Status.ToString().ToLowerInvariant()} {result.SkillFilePath}");
                    return 0;
                }
            )
        );

        group.Subcommands.Add(show);
        group.Subcommands.Add(sync);
        return group;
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
