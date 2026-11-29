namespace DotNetAiWorkbench.AgentSkills;

/// <summary>Stable process exit codes shared by every workbench <c>skill</c> command.</summary>
public static class AgentSkillExitCodes
{
    /// <summary>The requested target or skill path is invalid for the operation.</summary>
    public const int InvalidTarget = 2;

    /// <summary>Existing content is unowned, locally modified, redirected or unsafe to replace.</summary>
    public const int Conflict = 3;
}

/// <summary>An expected skill-command failure. Nothing is written when it is raised before the write phase.</summary>
public sealed class AgentSkillException(string message, int exitCode) : Exception(message)
{
    /// <summary>Gets the process exit code that the command returns.</summary>
    public int ExitCode { get; } = exitCode;
}
