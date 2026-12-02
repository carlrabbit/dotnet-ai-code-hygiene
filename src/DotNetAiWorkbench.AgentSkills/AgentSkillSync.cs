namespace DotNetAiWorkbench.AgentSkills;

/// <summary>The observable outcome of one <c>skill sync</c> invocation.</summary>
public enum AgentSkillSyncStatus
{
    /// <summary>The skill directory and its managed files were created.</summary>
    Created,

    /// <summary>An unowned byte-identical <c>SKILL.md</c> was adopted by writing ownership metadata only.</summary>
    Adopted,

    /// <summary>An owned, unmodified or already-canonical installation was brought to the current content.</summary>
    Updated,

    /// <summary>A conflicting managed installation was replaced because <c>--force</c> was supplied.</summary>
    Replaced,

    /// <summary>The current managed installation was already byte-for-byte identical and was not rewritten.</summary>
    Unchanged,
}

/// <summary>The result of a successful sync.</summary>
/// <param name="Status">What the sync did.</param>
/// <param name="SkillFilePath">The full path of the installed <c>SKILL.md</c>.</param>
public sealed record AgentSkillSyncResult(AgentSkillSyncStatus Status, string SkillFilePath);

/// <summary>
/// Explicit, ownership-aware materialization of one skill under a caller-chosen skills root. It never writes
/// outside <c>&lt;root&gt;/&lt;skill-name&gt;</c>, never follows reparse points and never deletes unrelated content.
/// </summary>
public static class AgentSkillSync
{
    /// <summary>Creates, updates or leaves unchanged one skill directory beneath an explicit skills root.</summary>
    /// <param name="skill">The canonical skill to install.</param>
    /// <param name="target">The skills root directory, absolute or relative to the current directory.</param>
    /// <param name="force">Whether a conflict may be replaced inside this skill's own directory.</param>
    /// <returns>The sync outcome.</returns>
    /// <exception cref="AgentSkillException">The target is invalid, redirected or conflicts with unowned or modified content.</exception>
    public static AgentSkillSyncResult Sync(
        AgentSkillDefinition skill,
        string target,
        bool force
    )
    {
        string root = ResolveRoot(target);
        string directory = Path.Combine(root, skill.Name);
        string skillPath = Path.Combine(directory, AgentSkillFiles.SkillFileName);
        string manifestPath = Path.Combine(directory, AgentSkillFiles.ManifestFileName);

        AgentSkillFiles.EnsureNotRedirected(directory);

        if (File.Exists(directory))
        {
            throw new AgentSkillException(
                $"'{directory}' is a file; the skill directory '{skill.Name}' is required there.",
                AgentSkillExitCodes.InvalidTarget
            );
        }

        bool directoryExists = Directory.Exists(directory);
        byte[] canonical = skill.Content.ToArray();
        string canonicalSha = AgentSkillManifest.Sha256(canonical);
        byte[]? installed = AgentSkillFiles.ReadFileIfPresent(skillPath);
        string? installedSha = installed is null ? null : AgentSkillManifest.Sha256(installed);
        AgentSkillManifest.State manifest = AgentSkillManifest.Read(skill, manifestPath);

        Plan plan = Decide(directory, directoryExists, installedSha, canonicalSha, manifest);

        if (plan.Conflict is not null)
        {
            if (!force)
            {
                throw new AgentSkillException(
                    $"{plan.Conflict} Nothing was changed in '{directory}'. Inspect it, or rerun with --force to replace only {AgentSkillFiles.SkillFileName} and {AgentSkillFiles.ManifestFileName} in that skill directory.",
                    AgentSkillExitCodes.Conflict
                );
            }

            plan = Plan.Replace();
        }

        if (plan.Status == AgentSkillSyncStatus.Unchanged)
        {
            return new AgentSkillSyncResult(plan.Status, skillPath);
        }

        AgentSkillFiles.CreateDirectory(directory);

        if (plan.WriteSkill)
        {
            AgentSkillFiles.WriteAtomically(directory, AgentSkillFiles.SkillFileName, canonical);
        }

        if (plan.WriteManifest)
        {
            AgentSkillFiles.WriteAtomically(
                directory,
                AgentSkillFiles.ManifestFileName,
                AgentSkillManifest.Create(skill, canonicalSha)
            );
        }

        return new AgentSkillSyncResult(plan.Status, skillPath);
    }

    private static string ResolveRoot(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new AgentSkillException(
                "--target must name a skills root directory.",
                AgentSkillExitCodes.InvalidTarget
            );
        }

        string root;

        try
        {
            root = Path.GetFullPath(target);
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or NotSupportedException
                or PathTooLongException
        )
        {
            throw new AgentSkillException(
                $"--target '{target}' is not a valid directory path: {exception.Message}",
                AgentSkillExitCodes.InvalidTarget
            );
        }

        if (File.Exists(root))
        {
            throw new AgentSkillException(
                $"--target '{root}' is a file; supply a skills root directory.",
                AgentSkillExitCodes.InvalidTarget
            );
        }

        return root;
    }

    private static Plan Decide(
        string directory,
        bool directoryExists,
        string? installedSha,
        string canonicalSha,
        AgentSkillManifest.State manifest
    )
    {
        if (installedSha is null)
        {
            if (manifest.Status != AgentSkillManifest.Kind.Absent)
            {
                return Plan.Conflicting("Ownership metadata exists without SKILL.md.");
            }

            if (!directoryExists || AgentSkillFiles.HasNoUserContent(directory))
            {
                return new Plan(AgentSkillSyncStatus.Created, WriteSkill: true, WriteManifest: true, Conflict: null);
            }

            return Plan.Conflicting("The skill directory contains unowned content and no SKILL.md.");
        }

        if (installedSha == canonicalSha)
        {
            if (manifest.Status == AgentSkillManifest.Kind.Owned)
            {
                return manifest.SkillSha256 == canonicalSha
                    ? new Plan(AgentSkillSyncStatus.Unchanged, WriteSkill: false, WriteManifest: false, Conflict: null)
                    : new Plan(AgentSkillSyncStatus.Updated, WriteSkill: false, WriteManifest: true, Conflict: null);
            }

            if (manifest.Status == AgentSkillManifest.Kind.Absent)
            {
                return new Plan(AgentSkillSyncStatus.Adopted, WriteSkill: false, WriteManifest: true, Conflict: null);
            }

            return Plan.Conflicting(
                "SKILL.md matches the canonical content, but its ownership metadata is unrecognized."
            );
        }

        if (manifest.Status == AgentSkillManifest.Kind.Owned)
        {
            return manifest.SkillSha256 == installedSha
                ? new Plan(AgentSkillSyncStatus.Updated, WriteSkill: true, WriteManifest: true, Conflict: null)
                : Plan.Conflicting("SKILL.md was changed locally after its last managed sync.");
        }

        return manifest.Status == AgentSkillManifest.Kind.Absent
            ? Plan.Conflicting("SKILL.md exists without tool ownership metadata.")
            : Plan.Conflicting("Ownership metadata is unrecognized.");
    }

    private sealed record Plan(
        AgentSkillSyncStatus Status,
        bool WriteSkill,
        bool WriteManifest,
        string? Conflict
    )
    {
        public static Plan Conflicting(string reason) => new(
            AgentSkillSyncStatus.Replaced,
            WriteSkill: false,
            WriteManifest: false,
            Conflict: reason
        );

        public static Plan Replace() => new(
            AgentSkillSyncStatus.Replaced,
            WriteSkill: true,
            WriteManifest: true,
            Conflict: null
        );
    }
}
