using System.Diagnostics;
using System.Text.RegularExpressions;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>The Biome work of one run: the mode, the selected repository-relative targets, the verified executable and the reported rules.</summary>
internal sealed record BiomeWork(string Command, IReadOnlyList<string> Targets, BiomeTool Tool, IReadOnlyList<string> SelectedRules,
    Func<string, IReadOnlyList<string>, (int ExitCode, string Output)>? Runner = null)
{
    /// <summary>The user-facing phase identifier: format runs the formatter only, normalize runs the check pass.</summary>
    public string PhaseName => Command == "format" ? "biome-format" : "biome-check";
}

/// <summary>
/// The concrete Biome pipeline: repository-tracked candidate inventory, preflight, bounded deterministic argument batches and the native
/// invocation with truthful output verification. It owns no checkpoint of its own when it runs inside the shared coordinator.
/// </summary>
internal static class BiomePipeline
{
    /// <summary>The conservative UTF-16 code-unit bound for one native invocation's command line (executable and arguments included).</summary>
    internal const int CommandLineBound = 24000;

    private static readonly Regex ProcessedCount = new(@"\b(?:Formatted|Checked) (\d+) files?\b", RegexOptions.CultureInvariant);

    /// <summary>
    /// Tracked regular entries only, from one `git ls-files -s -z` inventory: symbolic links, submodule gitlinks and other modes are never
    /// selected. Entries must be eligible by extension and exclusion and must exist as files.
    /// </summary>
    internal static IReadOnlyList<string> Inventory(ExecutionScope scope, string root)
    {
        string listing = RunGit(scope, root, "ls-files", "-s", "-z");
        var candidates = new List<string>();
        foreach (string record in listing.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = record.IndexOf('\t');
            if (tab < 0) { continue; }
            string mode = record[..record.IndexOf(' ')];
            string relative = record[(tab + 1)..];
            if (mode is not ("100644" or "100755")) { continue; }
            if (!BiomePolicy.HasSupportedExtension(relative) || BiomePolicy.IsExcluded(relative)) { continue; }
            candidates.Add(relative);
        }

        candidates.Sort(StringComparer.Ordinal);
        scope.AddCount("biomeCandidates", candidates.Count);
        return candidates;
    }

    /// <summary>
    /// Preflight before any mutation: every selected target is an existing regular file within the native size bound, and the one
    /// invocation's command line of each fixed mode is bounded (a single path that cannot fit is rejected here, not in a native call).
    /// </summary>
    internal static void Preflight(string root, BiomeWork work)
    {
        foreach (string relative in work.Targets)
        {
            string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) { throw new ProductException($"Selected Biome source is missing: {relative}. No changes were made."); }
            long length = new FileInfo(full).Length;
            if (length > BiomePolicy.MaxSourceBytes)
            {
                throw new ProductException($"Selected Biome source exceeds the native {BiomePolicy.MaxSourceBytes}-byte limit ({length} bytes): {relative}. No changes were made.");
            }
        }

        // Batch planning validates the bound; an impossible single argument throws before any write.
        _ = Batches(work, Path.Combine(root, BiomePolicy.ConfigFileName));
    }

    /// <summary>Deterministic argument batches: ordinal relative order, each path as its own argument with a `./` prefix.</summary>
    internal static IReadOnlyList<string[]> Batches(BiomeWork work, string configPath)
    {
        string[] fixedArguments = [work.Command == "format" ? "format" : "check", "--write", "--config-path=" + configPath];
        int fixedCost = Cost(work.Tool.Executable) + fixedArguments.Sum(Cost);
        if (fixedCost >= CommandLineBound) { throw new ProductException("The Biome command line bound is smaller than the fixed invocation. No changes were made."); }

        var batches = new List<string[]>();
        var current = new List<string>();
        int currentCost = fixedCost;
        foreach (string relative in work.Targets)
        {
            string argument = "./" + relative;
            int argumentCost = Cost(argument);
            if (fixedCost + argumentCost >= CommandLineBound)
            {
                throw new ProductException($"A single Biome path is too long for one native invocation: {relative}. No changes were made.");
            }

            if (current.Count > 0 && currentCost + argumentCost > CommandLineBound)
            {
                batches.Add([.. fixedArguments, .. current]);
                current.Clear();
                currentCost = fixedCost;
            }

            current.Add(argument);
            currentCost += argumentCost;
        }

        if (current.Count > 0) { batches.Add([.. fixedArguments, .. current]); }
        return batches;
    }

    /// <summary>
    /// Runs every batch in order against the snapshot, failing on the first failing or incompletely processed batch. Partial edits remain
    /// inspectable; nothing is rolled back.
    /// </summary>
    internal static void RunBatches(ExecutionScope parent, string root, BiomeWork work, IReadOnlyDictionary<string, byte[]> snapshot)
    {
        if (work.Targets.Count == 0) { return; }
        string configPath = Path.Combine(root, BiomePolicy.ConfigFileName);
        using ExecutionScope phase = parent.Child("biome." + (work.Command == "format" ? "format" : "check"));
        phase.AddCount("batchFiles", work.Targets.Count);
        IReadOnlyList<string[]> batches = Batches(work, configPath);
        phase.AddCount("batches", batches.Count);
        foreach (string[] arguments in batches)
        {
            string[] files = arguments.Where(argument => argument.StartsWith("./", StringComparison.Ordinal)).ToArray();
            (int exit, string output) = work.Runner is null
                ? Invoke(phase, root, work.Tool.Executable, arguments)
                : work.Runner(work.Tool.Executable, arguments);
            string? failure = Verify(exit, output, files.Length);
            if (failure is not null)
            {
                phase.Finish(ExecutionOutcome.Failed, exit);
                string[] partial = snapshot.Where(entry => File.Exists(Path.Combine(root, entry.Key.Replace('/', Path.DirectorySeparatorChar))) && !entry.Value.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(root, entry.Key.Replace('/', Path.DirectorySeparatorChar)))))
                    .Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray();
                throw new ProductException($"Biome {work.Command} failed: {failure} Formatting is incomplete and edits remain inspectable. Inspect or recover these paths explicitly: {string.Join(", ", partial)}. {output.Trim()}");
            }
        }

        phase.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// A batch is complete only when the native process exited zero, its summary reports exactly the batch's file count, and no selected
    /// path was reported as ignored or unmatched. An exit code alone is never sufficient: native may silently skip an ignored explicit path.
    /// </summary>
    internal static string? Verify(int exitCode, string output, int expectedFiles)
    {
        if (exitCode != 0) { return $"the native process exited with code {exitCode}."; }
        if (output.Contains("provided but ignored", StringComparison.OrdinalIgnoreCase) || output.Contains("No files were processed", StringComparison.OrdinalIgnoreCase))
        {
            return "native Biome reported selected paths as ignored or unprocessed.";
        }

        Match match = ProcessedCount.Match(output);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int processed))
        {
            return "native Biome did not report a processed-file count.";
        }

        return processed == expectedFiles ? null : $"native Biome processed {processed} of {expectedFiles} selected files.";
    }

    private static (int ExitCode, string Output) Invoke(ExecutionScope parent, string root, string executable, string[] arguments)
    {
        // Direct absolute executable, no shell and no PATH lookup; the metric label is fixed and never a repository path.
        var start = new ProcessStartInfo(executable) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        ObservedProcessResult result = ObservedProcess.Run(parent, "biome." + (arguments[0] == "format" ? "format" : "check"), start);
        return (result.ExitCode, result.StandardOutput + result.StandardError);
    }

    /// <summary>Git inspection for the checkpoint; a failing inspection throws, so it is never read as an empty result.</summary>
    internal static string RunGit(ExecutionScope parent, string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        ObservedProcessResult result = ObservedProcess.Run(parent, "git." + arguments[0].Replace('-', '_'), start);
        if (result.ExitCode != 0) { throw new EnvironmentException("Git inventory failed: " + result.StandardError.Trim()); }
        return result.StandardOutput;
    }

    /// <summary>Git inspection where an absent result is meaningful (for example, HEAD in a repository without commits).</summary>
    internal static string TryGit(ExecutionScope parent, string root, params string[] arguments)
    {
        try { return RunGit(parent, root, arguments); }
        catch (EnvironmentException) { return ""; }
    }

    /// <summary>The worst-case Windows quoting estimate: twice the length plus a fixed allowance per argument.</summary>
    private static int Cost(string argument) => 2 * argument.Length + 3;
}
