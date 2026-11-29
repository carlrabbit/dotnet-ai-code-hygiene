using System.Diagnostics;
using System.Text;

namespace DotNetAiWorkbench.AgentSkills.Tests;

public sealed class AgentSkillMechanismTests
{
    private static readonly DateTime FixedPastTime = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    [Test]
    public async Task FrontmatterValidationAcceptsOnlyPortableSkillsWithMatchingName()
    {
        byte[] valid = Encoding.UTF8.GetBytes(
            "---\nname: alpha-skill\ndescription: Use when testing the alpha skill.\n---\n\n# Alpha\n"
        );

        await Assert.That(AgentSkillDefinition.Create("tool-a", "alpha-skill", valid).Name).IsEqualTo("alpha-skill");

        await Assert.That(Catch(() => AgentSkillDefinition.Create("tool-a", "beta-skill", valid)) is ArgumentException).IsTrue();
        await Assert.That(Catch(() => AgentSkillDefinition.Create("tool-a", "Alpha-Skill", valid)) is ArgumentException).IsTrue();
        await Assert.That(
            Catch(() => AgentSkillDefinition.Create("tool-a", "alpha--skill", valid)) is ArgumentException
        ).IsTrue();
        await Assert.That(
            Catch(
                () => AgentSkillDefinition.Create(
                    "tool-a",
                    "alpha-skill",
                    Encoding.UTF8.GetBytes("---\nname: alpha-skill\n---\n# no description\n")
                )
            ) is ArgumentException
        ).IsTrue();
        await Assert.That(
            Catch(
                () => AgentSkillDefinition.Create("tool-a", "alpha-skill", Encoding.UTF8.GetBytes("# no frontmatter\n"))
            ) is ArgumentException
        ).IsTrue();
        await Assert.That(
            Catch(() => AgentSkillDefinition.Create("tool-a", "alpha-skill", [0xEF, 0xBB, 0xBF, .. valid])) is ArgumentException
        ).IsTrue();
    }

    [Test]
    public async Task SyncCreatesIdempotentlyAndUpdatesOwnedContentWithoutTouchingSiblings()
    {
        using TempArea area = new();
        AgentSkillDefinition alphaV1 = Skill("alpha-skill", "Version one body.");
        AgentSkillDefinition beta = Skill("beta-skill", "Sibling body.");

        AgentSkillSyncResult created = AgentSkillSync.Sync(alphaV1, area.Path, force: false);

        await Assert.That(created.Status).IsEqualTo(AgentSkillSyncStatus.Created);
        await Assert.That(ReadBase64(created.SkillFilePath)).IsEqualTo(
            Convert.ToBase64String(alphaV1.Content.ToArray())
        );
        AgentSkillSync.Sync(beta, area.Path, force: false);

        string alphaSkill = Path.Combine(area.Path, "alpha-skill", "SKILL.md");

        File.SetLastWriteTimeUtc(alphaSkill, FixedPastTime);

        AgentSkillSyncResult unchanged = AgentSkillSync.Sync(alphaV1, area.Path, force: false);

        await Assert.That(unchanged.Status).IsEqualTo(AgentSkillSyncStatus.Unchanged);
        await Assert.That(File.GetLastWriteTimeUtc(alphaSkill)).IsEqualTo(FixedPastTime);

        AgentSkillDefinition alphaV2 = Skill("alpha-skill", "Version two body, changed by a new release.");
        AgentSkillSyncResult updated = AgentSkillSync.Sync(alphaV2, area.Path, force: false);

        await Assert.That(updated.Status).IsEqualTo(AgentSkillSyncStatus.Updated);
        await Assert.That(ReadBase64(alphaSkill)).IsEqualTo(Convert.ToBase64String(alphaV2.Content.ToArray()));
        await Assert.That(ReadBase64(Path.Combine(area.Path, "beta-skill", "SKILL.md"))).IsEqualTo(
            Convert.ToBase64String(beta.Content.ToArray())
        );
    }

    [Test]
    public async Task ByteIdenticalUnownedSkillIsAdoptedWithoutRewritingItsContent()
    {
        using TempArea area = new();
        AgentSkillDefinition skill = Skill("alpha-skill", "Adopted body.");
        string directory = Directory.CreateDirectory(Path.Combine(area.Path, "alpha-skill")).FullName;

        File.WriteAllBytes(Path.Combine(directory, "SKILL.md"), skill.Content.ToArray());
        File.SetLastWriteTimeUtc(Path.Combine(directory, "SKILL.md"), FixedPastTime);

        AgentSkillSyncResult adopted = AgentSkillSync.Sync(skill, area.Path, force: false);

        await Assert.That(adopted.Status).IsEqualTo(AgentSkillSyncStatus.Adopted);
        await Assert.That(File.GetLastWriteTimeUtc(Path.Combine(directory, "SKILL.md"))).IsEqualTo(FixedPastTime);
        await Assert.That(File.Exists(Path.Combine(directory, ".workbench-skill.json"))).IsTrue();
        await Assert.That(AgentSkillSync.Sync(skill, area.Path, force: false).Status).IsEqualTo(
            AgentSkillSyncStatus.Unchanged
        );
    }

    [Test]
    public async Task ModifiedOrUnownedContentConflictsAndForceReplacesOnlyTheNamedSkillFiles()
    {
        using TempArea area = new();
        AgentSkillDefinition alpha = Skill("alpha-skill", "Managed body.");
        AgentSkillDefinition beta = Skill("beta-skill", "Sibling body.");

        AgentSkillSync.Sync(alpha, area.Path, force: false);
        AgentSkillSync.Sync(beta, area.Path, force: false);

        string alphaSkill = Path.Combine(area.Path, "alpha-skill", "SKILL.md");
        string betaSkill = Path.Combine(area.Path, "beta-skill", "SKILL.md");
        string betaBefore = File.ReadAllText(betaSkill);

        File.AppendAllText(alphaSkill, "A local edit that must survive a refused sync.\n");

        string edited = File.ReadAllText(alphaSkill);
        AgentSkillException refused = ExpectSkillFailure(() => AgentSkillSync.Sync(alpha, area.Path, force: false));

        await Assert.That(refused.ExitCode).IsEqualTo(AgentSkillExitCodes.Conflict);
        await Assert.That(File.ReadAllText(alphaSkill)).IsEqualTo(edited);

        AgentSkillSyncResult replaced = AgentSkillSync.Sync(alpha, area.Path, force: true);

        await Assert.That(replaced.Status).IsEqualTo(AgentSkillSyncStatus.Replaced);
        await Assert.That(ReadBase64(alphaSkill)).IsEqualTo(Convert.ToBase64String(alpha.Content.ToArray()));
        await Assert.That(File.ReadAllText(betaSkill)).IsEqualTo(betaBefore);

        using TempArea unownedArea = new();
        string unowned = Path.Combine(unownedArea.Path, "alpha-skill");

        Directory.CreateDirectory(unowned);
        File.WriteAllText(Path.Combine(unowned, "notes.txt"), "Someone else's notes.");

        AgentSkillException unownedRefusal = ExpectSkillFailure(
            () => AgentSkillSync.Sync(alpha, unownedArea.Path, force: false)
        );

        await Assert.That(unownedRefusal.ExitCode).IsEqualTo(AgentSkillExitCodes.Conflict);
        await Assert.That(File.Exists(Path.Combine(unowned, "SKILL.md"))).IsFalse();

        AgentSkillSync.Sync(alpha, unownedArea.Path, force: true);
        await Assert.That(File.ReadAllText(Path.Combine(unowned, "notes.txt"))).IsEqualTo("Someone else's notes.");

        File.WriteAllText(
            Path.Combine(unowned, ".workbench-skill.json"),
            "{\"schemaVersion\": 1, \"owner\": \"other-tool\", \"skill\": \"alpha-skill\", \"skillSha256\": \"" + new string(
                '0',
                64
            ) + "\"}\n"
        );

        AgentSkillException foreignOwner = ExpectSkillFailure(
            () => AgentSkillSync.Sync(alpha, unownedArea.Path, force: false)
        );

        await Assert.That(foreignOwner.ExitCode).IsEqualTo(AgentSkillExitCodes.Conflict);
    }

    [Test]
    public async Task InvalidAndCollidingTargetsFailWithoutChangingAnything()
    {
        using TempArea area = new();
        AgentSkillDefinition skill = Skill("alpha-skill", "Body.");
        string fileRoot = Path.Combine(area.Path, "not-a-directory");

        File.WriteAllText(fileRoot, "occupied");

        AgentSkillException fileTarget = ExpectSkillFailure(() => AgentSkillSync.Sync(skill, fileRoot, force: false));

        await Assert.That(fileTarget.ExitCode).IsEqualTo(AgentSkillExitCodes.InvalidTarget);
        await Assert.That(File.ReadAllText(fileRoot)).IsEqualTo("occupied");

        string collidingRoot = Path.Combine(area.Path, "skills");

        Directory.CreateDirectory(collidingRoot);
        File.WriteAllText(Path.Combine(collidingRoot, "alpha-skill"), "a file where the skill directory belongs");

        AgentSkillException collision = ExpectSkillFailure(() => AgentSkillSync.Sync(skill, collidingRoot, force: true));

        await Assert.That(collision.ExitCode).IsEqualTo(AgentSkillExitCodes.InvalidTarget);
        await Assert.That(File.ReadAllText(Path.Combine(collidingRoot, "alpha-skill"))).IsEqualTo(
            "a file where the skill directory belongs"
        );

        AgentSkillException empty = ExpectSkillFailure(() => AgentSkillSync.Sync(skill, "   ", force: false));

        await Assert.That(empty.ExitCode).IsEqualTo(AgentSkillExitCodes.InvalidTarget);
    }

    [Test]
    public async Task RedirectedSkillDirectoryIsRejectedWithoutWritingThroughTheLink()
    {
        using TempArea area = new();
        using TempArea outside = new();
        AgentSkillDefinition skill = Skill("alpha-skill", "Body.");
        string outsideSkill = Path.Combine(outside.Path, "SKILL.md");

        File.WriteAllText(outsideSkill, "outside content");

        string root = Path.Combine(area.Path, "skills");

        Directory.CreateDirectory(root);

        string junction = Path.Combine(root, "alpha-skill");

        CreateJunction(junction, outside.Path);

        try
        {
            AgentSkillException refused = ExpectSkillFailure(() => AgentSkillSync.Sync(skill, root, force: true));

            await Assert.That(refused.ExitCode).IsEqualTo(AgentSkillExitCodes.Conflict);
            await Assert.That(File.ReadAllText(outsideSkill)).IsEqualTo("outside content");
            await Assert.That(Directory.EnumerateFileSystemEntries(outside.Path).Count()).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(junction);
        }
    }

    [Test]
    public async Task RedirectedSkillFileIsRejectedWithoutWritingThroughTheLink()
    {
        using TempArea area = new();
        using TempArea outside = new();
        AgentSkillDefinition skill = Skill("alpha-skill", "Body.");
        string outsideFile = Path.Combine(outside.Path, "target.md");

        File.WriteAllText(outsideFile, "outside content");

        string directory = Path.Combine(area.Path, "alpha-skill");

        Directory.CreateDirectory(directory);

        string link = Path.Combine(directory, "SKILL.md");

        File.CreateSymbolicLink(link, outsideFile);

        AgentSkillException refused = ExpectSkillFailure(() => AgentSkillSync.Sync(skill, area.Path, force: true));

        await Assert.That(refused.ExitCode).IsEqualTo(AgentSkillExitCodes.Conflict);
        await Assert.That(File.ReadAllText(outsideFile)).IsEqualTo("outside content");
    }

    [Test]
    public async Task InterruptedStagingLeftoversAreRecoveredOnlyForTheToolsOwnNames()
    {
        using TempArea area = new();
        AgentSkillDefinition skill = Skill("alpha-skill", "Body.");
        string directory = Path.Combine(area.Path, "alpha-skill");

        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, ".SKILL.md.workbench-staging"), "half-written");

        AgentSkillSyncResult result = AgentSkillSync.Sync(skill, area.Path, force: false);

        await Assert.That(result.Status).IsEqualTo(AgentSkillSyncStatus.Created);
        await Assert.That(File.Exists(Path.Combine(directory, ".SKILL.md.workbench-staging"))).IsFalse();
        await Assert.That(ReadBase64(result.SkillFilePath)).IsEqualTo(Convert.ToBase64String(skill.Content.ToArray()));
    }

    [Test]
    public async Task CrlfEncodedSkillsValidateAndInstallTheirExactBytes()
    {
        using TempArea area = new();
        string lfText = "---\nname: alpha-skill\ndescription: Use when testing the alpha skill.\n---\n\n# Alpha\n";
        byte[] crlf = Encoding.UTF8.GetBytes(lfText.Replace("\n", "\r\n", StringComparison.Ordinal));
        AgentSkillDefinition skill = AgentSkillDefinition.Create("tool-a", "alpha-skill", crlf);

        await Assert.That(Convert.ToBase64String(skill.Content.ToArray())).IsEqualTo(Convert.ToBase64String(crlf));

        AgentSkillSyncResult created = AgentSkillSync.Sync(skill, area.Path, force: false);

        await Assert.That(created.Status).IsEqualTo(AgentSkillSyncStatus.Created);
        await Assert.That(ReadBase64(created.SkillFilePath)).IsEqualTo(Convert.ToBase64String(crlf));
        await Assert.That(AgentSkillSync.Sync(skill, area.Path, force: false).Status).IsEqualTo(
            AgentSkillSyncStatus.Unchanged
        );
    }

    [Test]
    public async Task EveryCanonicalSkillLoadsWithCrlfCheckoutLineEndings()
    {
        // The executables validate their embedded skill at startup, so this exercises the same check with CRLF bytes.
        foreach (ToolUnderTest tool in ToolUnderTest.All)
        {
            string lf = (await File.ReadAllTextAsync(tool.CanonicalSkillPath)).Replace(
                "\r\n",
                "\n",
                StringComparison.Ordinal
            );
            byte[] crlf = Encoding.UTF8.GetBytes(lf.Replace("\n", "\r\n", StringComparison.Ordinal));
            AgentSkillDefinition skill = AgentSkillDefinition.Create(tool.SkillName, tool.SkillName, crlf);

            await Assert.That(Convert.ToBase64String(skill.Content.ToArray())).IsEqualTo(Convert.ToBase64String(crlf));
        }
    }

    [Test]
    public async Task UnreadableManagedFilesFailAsConflictsWithoutChangingAnything()
    {
        using TempArea area = new();
        AgentSkillDefinition skill = Skill("alpha-skill", "Managed body.");

        AgentSkillSync.Sync(skill, area.Path, force: false);

        string directory = Path.Combine(area.Path, "alpha-skill");
        string skillFile = Path.Combine(directory, "SKILL.md");
        string manifestFile = Path.Combine(directory, ".workbench-skill.json");
        string edited = File.ReadAllText(skillFile) + "Local edit kept during a refused sync.\n";

        File.WriteAllText(skillFile, edited);

        string manifestBefore = File.ReadAllText(manifestFile);

        using (new FileStream(skillFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            AgentSkillException lockedSkill = ExpectSkillFailure(
                () => AgentSkillSync.Sync(skill, area.Path, force: true)
            );

            await Assert.That(lockedSkill.ExitCode).IsEqualTo(AgentSkillExitCodes.Conflict);
        }

        using (new FileStream(manifestFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            AgentSkillException lockedManifest = ExpectSkillFailure(
                () => AgentSkillSync.Sync(skill, area.Path, force: true)
            );

            await Assert.That(lockedManifest.ExitCode).IsEqualTo(AgentSkillExitCodes.Conflict);
        }

        await Assert.That(File.ReadAllText(skillFile)).IsEqualTo(edited);
        await Assert.That(File.ReadAllText(manifestFile)).IsEqualTo(manifestBefore);
    }

    private static AgentSkillDefinition Skill(
        string name,
        string body,
        string owner = "tool-a"
    ) =>
        AgentSkillDefinition.Create(
            owner,
            name,
            Encoding.UTF8.GetBytes(
                $"---\nname: {name}\ndescription: Use when testing the {name} skill.\n---\n\n{body}\n"
            )
        );

    private static string ReadBase64(string path) => Convert.ToBase64String(File.ReadAllBytes(path));

    private static Exception? Catch(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static AgentSkillException ExpectSkillFailure(Action action) =>
        Catch(action) as AgentSkillException ?? throw new InvalidOperationException("Expected an AgentSkillException.");

    private static void CreateJunction(string link, string target)
    {
        using Process process = Process.Start(
            new ProcessStartInfo(
                "cmd.exe"
            )
            {
                ArgumentList = { "/d", "/c", "mklink", "/J", link, target },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        )
            ?? throw new InvalidOperationException("Could not start mklink.");

        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("mklink /J failed: " + process.StandardError.ReadToEnd());
        }
    }
}

/// <summary>A disposable temporary directory that tests may freely mutate.</summary>
internal sealed class TempArea : IDisposable
{
    public string Path
    {
        get;
    } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(),
        "agentskills-tests-" + Guid.NewGuid().ToString("N")
    );

    public TempArea() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        // Temporary files are best effort cleanup.
        }
        catch (UnauthorizedAccessException)
        {
        // Temporary files are best effort cleanup.
        }
    }
}
