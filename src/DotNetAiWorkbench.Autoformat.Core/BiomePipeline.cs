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
/// The tracked Biome candidates of the repository: the eligible tracked regular paths (after the fixed and consumer exclusions), the case-colliding
/// names among them, and the supported tracked files the consumer's root configuration excludes.
/// </summary>
internal sealed record BiomeInventory(IReadOnlyList<string> Paths, IReadOnlySet<string> Ambiguous, IReadOnlyList<string>? Excluded = null)
{
    /// <summary>The supported tracked files excluded by the consumer's root configuration (empty when no exclusion applies).</summary>
    public IReadOnlyList<string> ConsumerExcluded { get; } = Excluded ?? [];
}

/// <summary>
/// The Biome selection of one invocation: the eligible targets, the explicitly named files that were selected, and the consumer-excluded supported
/// files within the requested scope (the read-only context guarded against Git-hidden mutation).
/// </summary>
internal sealed record BiomeSelection(IReadOnlyList<string> Targets, IReadOnlySet<string> ExplicitFiles, IReadOnlyList<string> ExcludedInScope);

/// <summary>
/// The prepared Biome work: validated targets, planned native argument batches and the consumer-excluded context files. Nothing has been written.
/// </summary>
internal sealed record BiomePreparation(BiomeWork Work, IReadOnlyList<string[]> Batches, IReadOnlyList<string> ExcludedContext);

/// <summary>
/// The concrete Biome pipeline: tracked-candidate inventory and selection, preparation (preflight and bounded argument batches), native
/// invocation and truthful output verification. It owns no checkpoint and no Git finalization; the shared lifecycle provides both.
/// </summary>
internal static class BiomePipeline
{
    /// <summary>The conservative UTF-16 code-unit bound for one native invocation's command line (executable and arguments included).</summary>
    internal const int CommandLineBound = 24000;

    private static readonly Regex ProcessedCount = new(@"\b(?:Formatted|Checked) (\d+) files?\b", RegexOptions.CultureInvariant);
    private static readonly Regex AnsiStyling = new("\u001b\\[[0-9;?]*[ -/]*[@-~]", RegexOptions.CultureInvariant);
    private static readonly Regex RecognizedSummary = new(@"^(?:(?:Checked|Formatted) \d+ files? in\b.*|Fixed \d+ files?\.?|No fixes applied\.?)$", RegexOptions.CultureInvariant);
    private static readonly Regex Separator = new(@"^[\s━─═\-]+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Tracked regular entries only, from one `git ls-files -s -z` inventory: symbolic links, submodule gitlinks and other modes are never
    /// selected. The fixed Workbench exclusions and then the consumer's root exclusions decide eligibility here, before any size, ownership or
    /// native work. Eligible candidates are sorted ordinally; case-colliding names that cannot be distinct Windows files are reported.
    /// </summary>
    internal static BiomeInventory Inventory(ExecutionScope scope, IReadOnlyList<string> tracked, BiomeExclusions exclusions)
    {
        var candidates = new List<string>();
        var consumerExcluded = new List<string>();
        foreach (string relative in tracked)
        {
            if (!BiomePolicy.HasSupportedExtension(relative) || BiomePolicy.IsExcluded(relative)) { continue; }
            if (exclusions.IsExcluded(relative))
            {
                consumerExcluded.Add(relative);
                continue;
            }

            candidates.Add(relative);
        }

        candidates.Sort(StringComparer.Ordinal);
        consumerExcluded.Sort(StringComparer.Ordinal);
        // Names differing only by letter case are one Windows file; any selection containing one of them is refused rather than guessed.
        var ambiguous = candidates.GroupBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Distinct(StringComparer.Ordinal).Count() > 1)
            .SelectMany(group => group)
            .ToHashSet(StringComparer.Ordinal);
        scope.AddCount("biomeCandidates", candidates.Count);
        scope.AddCount("biomeExcluded", consumerExcluded.Count);
        return new BiomeInventory(candidates, ambiguous, consumerExcluded);
    }

    /// <summary>
    /// Selects the Biome targets: every eligible candidate for an implicit run, otherwise the candidates matching the explicit directories
    /// (path-segment prefix, case-insensitive) and explicit files, in canonical Git spelling. Selections are deduplicated by exact spelling
    /// and refused when they include a case-colliding name.
    /// </summary>
    internal static BiomeSelection Select(BiomeInventory inventory, bool implicitRun, IReadOnlyList<string> directories, IReadOnlyList<string> files,
        List<string> notices)
    {
        var targets = new List<string>();
        var explicitFiles = new HashSet<string>(StringComparer.Ordinal);
        // Consumer-excluded supported files in the requested scope: directory and implicit scopes are counted, explicit files are reported one by one.
        var scopeExcluded = new SortedSet<string>(StringComparer.Ordinal);
        var explicitExcluded = new SortedSet<string>(StringComparer.Ordinal);
        if (implicitRun)
        {
            targets.AddRange(inventory.Paths);
            scopeExcluded.UnionWith(inventory.ConsumerExcluded);
        }
        else
        {
            foreach (string directory in directories)
            {
                string prefix = directory.Length == 0 ? string.Empty : directory + "/";
                targets.AddRange(inventory.Paths.Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
                scopeExcluded.UnionWith(inventory.ConsumerExcluded.Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
            }

            foreach (string file in files)
            {
                string[] matches = inventory.Paths.Where(path => path.Equals(file, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length == 0)
                {
                    string[] excluded = inventory.ConsumerExcluded.Where(path => path.Equals(file, StringComparison.OrdinalIgnoreCase)).ToArray();
                    foreach (string path in excluded)
                    {
                        explicitExcluded.Add(path);
                        notices.Add($"Skipped explicit Biome source excluded by the project's Biome configuration: {path}");
                    }

                    if (excluded.Length == 0) { notices.Add($"Skipped explicit file with no eligible Biome source: {file}"); }
                    continue;
                }

                targets.AddRange(matches);
                foreach (string match in matches) { explicitFiles.Add(match); }
            }
        }

        int aggregate = scopeExcluded.Except(explicitExcluded).Count();
        if (aggregate > 0)
        {
            notices.Add($"Skipped {aggregate} Biome source(s) excluded by the project's Biome configuration.");
        }

        string[] selected = targets.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] ambiguous = selected.Where(inventory.Ambiguous.Contains).ToArray();
        if (ambiguous.Length > 0)
        {
            throw new ProductException($"Tracked Biome paths differ only by letter case and cannot be distinct Windows files: {string.Join(", ", ambiguous.Take(10))}. The selection is refused before any change; rename one of them in Git and rerun.");
        }

        string[] excludedInScope = scopeExcluded.Concat(explicitExcluded).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return new BiomeSelection(selected, explicitFiles, excludedInScope);
    }

    /// <summary>
    /// Preparation before any mutation: every selected target is an existing regular file within the native size bound, and the batches of
    /// the fixed invocation are planned (a single path that cannot fit is rejected here, not in a native call).
    /// </summary>
    internal static BiomePreparation Prepare(string root, BiomeWork work, IReadOnlyList<string> excludedContext)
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

        return new BiomePreparation(work, Batches(work, Path.Combine(root, BiomePolicy.ConfigFileName)), excludedContext);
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
    /// Runs every prepared batch in order, failing on the first failing or incompletely processed batch. Partial edits remain inspectable;
    /// nothing is rolled back. Native diagnostics that remain after the recognized summary become notices, in batch order.
    /// </summary>
    internal static void Execute(ExecutionScope parent, string root, BiomePreparation prep, IReadOnlyDictionary<string, byte[]> snapshot, List<string> notices)
    {
        BiomeWork work = prep.Work;
        if (work.Targets.Count == 0) { return; }
        using ExecutionScope phase = parent.Child("biome." + (work.Command == "format" ? "format" : "check"));
        phase.AddCount("batchFiles", work.Targets.Count);
        phase.AddCount("batches", prep.Batches.Count);
        for (int batch = 0; batch < prep.Batches.Count; batch++)
        {
            string[] arguments = prep.Batches[batch];
            int expected = arguments.Count(argument => argument.StartsWith("./", StringComparison.Ordinal));
            (int exit, string output) = work.Runner is null
                ? Invoke(phase, root, work.Tool.Executable, arguments)
                : work.Runner(work.Tool.Executable, arguments);
            string? failure = Verify(exit, output, expected);
            if (failure is not null)
            {
                phase.Finish(ExecutionOutcome.Failed, exit);
                string[] partial = snapshot.Where(entry => File.Exists(Path.Combine(root, entry.Key.Replace('/', Path.DirectorySeparatorChar))) && !entry.Value.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(root, entry.Key.Replace('/', Path.DirectorySeparatorChar)))))
                    .Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray();
                throw new ProductException($"Biome {work.Command} failed: {failure} Formatting is incomplete and edits remain inspectable. Inspect or recover these paths explicitly: {string.Join(", ", partial)}. {output.Trim()}");
            }

            foreach (string line in Diagnostics(output))
            {
                notices.Add($"{work.PhaseName} batch {batch + 1}: {line}");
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

    /// <summary>
    /// The native output lines that remain after the recognized summary is removed: styling is stripped, blank lines and separator rules are
    /// dropped, and every other line is retained in order (for example a warning). Nothing is parsed semantically.
    /// </summary>
    internal static IReadOnlyList<string> Diagnostics(string output)
    {
        var lines = new List<string>();
        foreach (string raw in AnsiStyling.Replace(output, string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || RecognizedSummary.IsMatch(line) || Separator.IsMatch(line)) { continue; }
            lines.Add(line);
        }

        return lines;
    }

    private static (int ExitCode, string Output) Invoke(ExecutionScope parent, string root, string executable, string[] arguments)
    {
        // Direct absolute executable, no shell and no PATH lookup; the metric label is fixed and never a repository path.
        var start = new ProcessStartInfo(executable) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        ObservedProcessResult result = ObservedProcess.Run(parent, "biome." + (arguments[0] == "format" ? "format" : "check"), start);
        return (result.ExitCode, result.StandardOutput + result.StandardError);
    }

    /// <summary>The worst-case Windows quoting estimate: twice the length plus a fixed allowance per argument.</summary>
    private static int Cost(string argument) => 2 * argument.Length + 3;
}
