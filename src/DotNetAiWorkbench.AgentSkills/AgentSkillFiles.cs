namespace DotNetAiWorkbench.AgentSkills;

/// <summary>Filesystem safety boundary for the only files a skill sync may touch.</summary>
internal static class AgentSkillFiles
{
    /// <summary>The canonical skill file name required by the Agent Skills format.</summary>
    public const string SkillFileName = "SKILL.md";

    /// <summary>The per-skill ownership manifest written beside <see cref="SkillFileName"/>.</summary>
    public const string ManifestFileName = ".workbench-skill.json";

    /// <summary>Returns the deterministic staging name used for an atomic replacement of <paramref name="fileName"/>.</summary>
    public static string StagingName(string fileName) => "." + fileName + ".workbench-staging";

    /// <summary>Recognizes a leftover staging file from an interrupted sync of this tool's own managed files.</summary>
    public static bool IsStagingLeftover(string fileName) =>
        fileName == StagingName(SkillFileName) || fileName == StagingName(ManifestFileName);

    /// <summary>Returns whether a path is a symbolic link, junction or other reparse point.</summary>
    /// <param name="path">The path to inspect without following it.</param>
    /// <returns><see langword="true"/> for a redirecting entry; <see langword="false"/> when it is absent or ordinary.</returns>
    public static bool IsRedirected(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Unreadable(path, "inspect", exception);
        }
    }

    /// <summary>Converts an expected filesystem failure on a managed path into a skill error. Sync performs all reads before its first write, so such a failure leaves the target unchanged.</summary>
    /// <param name="path">The managed path that could not be accessed.</param>
    /// <param name="action">The operation that failed, such as read or inspect.</param>
    /// <param name="exception">The underlying filesystem exception.</param>
    /// <returns>A conflict-class skill exception for the caller to throw.</returns>
    public static AgentSkillException Unreadable(
        string path,
        string action,
        Exception exception
    ) =>
        new($"Could not {action} '{path}': {exception.Message} Nothing was changed.", AgentSkillExitCodes.Conflict);

    /// <summary>Reads a managed file, reporting access failures as skill errors.</summary>
    /// <param name="path">The managed file path.</param>
    /// <returns>The complete file bytes.</returns>
    public static byte[] ReadAllBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Unreadable(path, "read", exception);
        }
    }

    /// <summary>Rejects a managed path that is redirected, so sync never writes through a link.</summary>
    /// <param name="path">The managed path to check.</param>
    public static void EnsureNotRedirected(string path)
    {
        if (IsRedirected(path))
        {
            throw new AgentSkillException(
                $"Refusing to use '{path}' because it is a symbolic link or reparse point.",
                AgentSkillExitCodes.Conflict
            );
        }
    }

    /// <summary>Reads a managed file when it exists, refusing redirections and directories.</summary>
    /// <param name="path">The managed file path.</param>
    /// <returns>The file bytes, or <see langword="null"/> when the file is absent.</returns>
    public static byte[]? ReadFileIfPresent(string path)
    {
        EnsureNotRedirected(path);

        if (Directory.Exists(path))
        {
            throw new AgentSkillException(
                $"'{path}' is a directory where a file is expected.",
                AgentSkillExitCodes.Conflict
            );
        }

        return File.Exists(path) ? ReadAllBytes(path) : null;
    }

    /// <summary>Returns whether a directory holds nothing except this tool's own staging leftovers.</summary>
    /// <param name="directory">An existing skill directory.</param>
    /// <returns><see langword="true"/> when no other user content is present.</returns>
    public static bool HasNoUserContent(string directory)
    {
        try
        {
            return !Directory.EnumerateFileSystemEntries(directory).Any(
                entry => !IsStagingLeftover(Path.GetFileName(entry))
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Unreadable(directory, "inspect", exception);
        }
    }

    /// <summary>Writes a managed file by staging it beside the destination and then replacing the destination.</summary>
    /// <param name="directory">The existing skill directory that owns the file.</param>
    /// <param name="fileName">The managed file name.</param>
    /// <param name="content">The complete bytes to publish.</param>
    public static void WriteAtomically(
        string directory,
        string fileName,
        ReadOnlySpan<byte> content
    )
    {
        string destination = Path.Combine(directory, fileName);
        string staging = Path.Combine(directory, StagingName(fileName));

        EnsureNotRedirected(destination);
        EnsureNotRedirected(staging);

        if (Directory.Exists(destination) || Directory.Exists(staging))
        {
            throw new AgentSkillException(
                $"Cannot write '{destination}' because a directory occupies a managed file name.",
                AgentSkillExitCodes.Conflict
            );
        }

        try
        {
            using (var stream = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(staging, destination, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(staging);

            throw new AgentSkillException(
                $"Could not write '{destination}': {exception.Message}",
                AgentSkillExitCodes.Conflict
            );
        }
    }

    /// <summary>Creates a skill directory and its missing parents, reporting filesystem failures as skill errors.</summary>
    /// <param name="directory">The skill directory to create.</param>
    public static void CreateDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new AgentSkillException(
                $"Could not create '{directory}': {exception.Message}",
                AgentSkillExitCodes.Conflict
            );
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        // The original failure is more useful to the caller than a cleanup failure.
        }
        catch (UnauthorizedAccessException)
        {
        // The original failure is more useful to the caller than a cleanup failure.
        }
    }
}
