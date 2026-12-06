using System.Diagnostics;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// Git inspection and source byte helpers shared by the one execution lifecycle and both language pipelines. Every Git call is observed
/// as its own process; a failing inspection throws rather than being read as an empty result.
/// </summary>
internal static class AutoformatGit
{
    /// <summary>Runs a Git subcommand in the working directory and returns standard output; a non-zero exit throws.</summary>
    internal static string Git(ExecutionScope parent, string workingDirectory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        // Metric identifiers allow letters, digits, '.' and '_' only: git subcommands such as rev-parse map '-' to '_'.
        ObservedProcessResult result = ObservedProcess.Run(parent, "git." + arguments[0].Replace('-', '_'), start);
        if (result.ExitCode != 0) { throw new EnvironmentException("Git inspection failed: " + result.StandardError.Trim()); }
        return result.StandardOutput;
    }

    /// <summary>Git inspection where an absent result is meaningful (for example, HEAD in a repository without commits).</summary>
    internal static string TryGit(ExecutionScope parent, string workingDirectory, params string[] arguments)
    {
        try { return Git(parent, workingDirectory, arguments); }
        catch (EnvironmentException) { return ""; }
    }

    /// <summary>
    /// Fingerprints every modified or deleted tracked path (content hash, or a deletion marker), relative to the root. With an established
    /// checkpoint, a failed inspection throws; controlled fixtures without a checkpoint have no tracked state to compare, so they are empty.
    /// </summary>
    internal static Dictionary<string, string> TrackedChangeFingerprints(ExecutionScope parent, string workingDirectory, bool requiresCheckpoint)
    {
        string listing = requiresCheckpoint
            ? Git(parent, workingDirectory, "ls-files", "-z", "-m", "-d")
            : TryGit(parent, workingDirectory, "ls-files", "-z", "-m", "-d");
        var fingerprints = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string relative in listing.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            string full = Path.Combine(workingDirectory, relative);
            fingerprints[relative] = File.Exists(full)
                ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(full)))
                : "<deleted>";
        }

        return fingerprints;
    }

    /// <summary>
    /// The tracked paths whose state differs from the baseline and that are not in the allowed set. A path that was already changed in
    /// the baseline and is still unchanged is not reported, so previously authorized edits are never rejected.
    /// </summary>
    internal static string[] UnexpectedChanges(IReadOnlyDictionary<string, string> baseline, IReadOnlyDictionary<string, string> after, IReadOnlySet<string> allowed)
    {
        // Git's tracked spelling may differ in case from an explicitly named path; Windows treats both as the same file.
        var allowedPaths = new HashSet<string>(allowed, StringComparer.OrdinalIgnoreCase);
        return after
            .Where(entry => !baseline.TryGetValue(entry.Key, out string? previous) || previous != entry.Value)
            .Select(entry => entry.Key)
            .Concat(baseline.Keys.Where(key => !after.ContainsKey(key)))
            .Where(path => !allowedPaths.Contains(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Reads one source file's bytes, recording the read on the span (one read per call).</summary>
    internal static byte[] ReadSource(ExecutionScope span, string fullPath)
    {
        byte[] content = File.ReadAllBytes(fullPath);
        span.AddCount("fileReads", 1);
        span.AddCount("sourceBytesRead", content.Length);
        return content;
    }

    /// <summary>Writes one source file's bytes, recording the write on the span.</summary>
    internal static void WriteSource(ExecutionScope span, string fullPath, byte[] content)
    {
        File.WriteAllBytes(fullPath, content);
        span.AddCount("fileWrites", 1);
        span.AddCount("bytesWritten", content.Length);
    }

    /// <summary>
    /// True when the path, or any existing directory between it and the root, is a symbolic link or junction. Missing entries are skipped
    /// here, because the existence check that follows reports them.
    /// </summary>
    internal static bool ReachesReparsePoint(string root, string full)
    {
        for (string? current = full; current is not null && current.Length > root.Length; current = Path.GetDirectoryName(current))
        {
            if (!File.Exists(current) && !Directory.Exists(current)) { continue; }
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) { return true; }
        }

        return false;
    }

    /// <summary>Whether a full path is the root or below it (case-insensitive, Windows path semantics).</summary>
    internal static bool IsWithin(string root, string full)
    {
        string trimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full.Equals(trimmed, StringComparison.OrdinalIgnoreCase) || full.StartsWith(trimmed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
