using System.Diagnostics;
using System.Text.RegularExpressions;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>The Biome work of one run: the mode, the submitted repository-relative candidates, the verified executable and the optional runner seam.</summary>
internal sealed record BiomeWork(string Command, IReadOnlyList<string> Targets, BiomeTool Tool,
    Func<string, IReadOnlyList<string>, (int ExitCode, string Output)>? Runner = null)
{
    /// <summary>The user-facing phase identifier: format runs the formatter only, normalize runs the check pass.</summary>
    public string PhaseName => Command == "format" ? "biome-format" : "biome-check";
}

/// <summary>
/// The tracked Biome candidates of the repository: the eligible tracked regular paths after the fixed Workbench exclusions, and the case-colliding
/// names among them. Project configuration never narrows this set here; the native executable decides eligibility.
/// </summary>
internal sealed record BiomeInventory(IReadOnlyList<string> Paths, IReadOnlySet<string> Ambiguous);

/// <summary>The Biome selection of one invocation: the submitted candidates and the explicitly named files that were selected.</summary>
internal sealed record BiomeSelection(IReadOnlyList<string> Targets, IReadOnlySet<string> ExplicitFiles);

/// <summary>The prepared Biome work: validated candidates and the planned native argument batches. Nothing has been written.</summary>
internal sealed record BiomePreparation(BiomeWork Work, IReadOnlyList<string[]> Batches);

/// <summary>
/// The concrete Biome pipeline: tracked-candidate inventory and selection, preparation (existence and bounded argument batches), native invocation
/// and its exit semantics. Native configuration is project-owned: the native process runs from the repository root with ordinary configuration
/// discovery, so nested and inherited native semantics apply. The pipeline owns no checkpoint and no Git finalization.
/// </summary>
internal static class BiomePipeline
{
    /// <summary>The conservative UTF-16 code-unit bound for one native invocation's command line (executable and arguments included).</summary>
    internal const int CommandLineBound = 24000;

    /// <summary>The verified native switch: an invocation whose paths are all ignored by project configuration succeeds with no change (verified on Biome 2.6.10).</summary>
    internal const string NoErrorsOnUnmatched = "--no-errors-on-unmatched";

    private static readonly Regex AnsiStyling = new("\u001b\\[[0-9;?]*[ -/]*[@-~]", RegexOptions.CultureInvariant);
    private static readonly Regex RecognizedSummary = new(@"^(?:(?:Checked|Formatted) \d+ files? in\b.*|Fixed \d+ files?\.?|No fixes applied\.?)$", RegexOptions.CultureInvariant);
    private static readonly Regex Separator = new(@"^[\s━─═\-]+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Tracked regular entries only, from one `git ls-files -s -z` inventory: symbolic links, submodule gitlinks and other modes are never selected.
    /// The fixed Workbench exclusions decide eligibility here, before any ownership or native work. Eligible candidates are sorted ordinally;
    /// case-colliding names that cannot be distinct Windows files are reported.
    /// </summary>
    internal static BiomeInventory Inventory(ExecutionScope scope, IReadOnlyList<string> tracked)
    {
        var candidates = new List<string>();
        foreach (string relative in tracked)
        {
            if (!BiomePolicy.HasSupportedExtension(relative) || BiomePolicy.IsExcluded(relative)) { continue; }
            candidates.Add(relative);
        }

        candidates.Sort(StringComparer.Ordinal);
        // Names differing only by letter case are one Windows file; any selection containing one of them is refused rather than guessed.
        var ambiguous = candidates.GroupBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Distinct(StringComparer.Ordinal).Count() > 1)
            .SelectMany(group => group)
            .ToHashSet(StringComparer.Ordinal);
        scope.AddCount("biomeCandidates", candidates.Count);
        return new BiomeInventory(candidates, ambiguous);
    }

    /// <summary>
    /// Selects the Biome candidates: every eligible candidate for an implicit run, otherwise the candidates matching the explicit directories
    /// (path-segment prefix, case-insensitive) and explicit files, in canonical Git spelling. Selections are deduplicated by exact spelling and
    /// refused when they include a case-colliding name. Native ignore decisions happen later, in the native process.
    /// </summary>
    internal static BiomeSelection Select(BiomeInventory inventory, bool implicitRun, IReadOnlyList<string> directories, IReadOnlyList<string> files, List<string> notices)
    {
        var targets = new List<string>();
        var explicitFiles = new HashSet<string>(StringComparer.Ordinal);
        if (implicitRun)
        {
            targets.AddRange(inventory.Paths);
        }
        else
        {
            foreach (string directory in directories)
            {
                string prefix = directory.Length == 0 ? string.Empty : directory + "/";
                targets.AddRange(inventory.Paths.Where(path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
            }

            foreach (string file in files)
            {
                string[] matches = inventory.Paths.Where(path => path.Equals(file, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length == 0)
                {
                    // Fixed exclusions (generated, minified, lockfile or pruned locations) are not candidates; the explicit request is reported, not guessed.
                    notices.Add($"Skipped explicit file with no eligible Biome source: {file}");
                    continue;
                }

                targets.AddRange(matches);
                foreach (string match in matches) { explicitFiles.Add(match); }
            }
        }

        string[] selected = targets.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string[] ambiguous = selected.Where(inventory.Ambiguous.Contains).ToArray();
        if (ambiguous.Length > 0)
        {
            throw new ProductException($"Tracked Biome paths differ only by letter case and cannot be distinct Windows files: {string.Join(", ", ambiguous.Take(10))}. The selection is refused before any change; rename one of them in Git and rerun.");
        }

        return new BiomeSelection(selected, explicitFiles);
    }

    /// <summary>
    /// Preparation before any mutation: every submitted candidate must still be an existing regular file, and the batches of the fixed invocation are
    /// planned (a single path that cannot fit is rejected here, not in a native call). No size, eligibility or ignore decision is made here.
    /// </summary>
    internal static BiomePreparation Prepare(string root, BiomeWork work)
    {
        foreach (string relative in work.Targets)
        {
            string full = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) { throw new ProductException($"Selected Biome source is missing: {relative}. No changes were made."); }
        }

        return new BiomePreparation(work, Batches(work));
    }

    /// <summary>
    /// Deterministic argument batches: ordinal relative order, each path as its own argument with a `./` prefix. Every batch carries the verified
    /// no-unmatched switch and no configuration path, so native configuration discovery runs from the repository root.
    /// </summary>
    internal static IReadOnlyList<string[]> Batches(BiomeWork work)
    {
        string[] fixedArguments = [work.Command == "format" ? "format" : "check", "--write", NoErrorsOnUnmatched];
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
    /// Runs every prepared batch in order, failing on the first nonzero native exit. Partial edits remain inspectable; nothing is rolled back. Native
    /// output that remains after the recognized summary becomes notices, in batch order; no output is parsed to decide success.
    /// </summary>
    internal static void Execute(ExecutionScope parent, string root, BiomePreparation prep, IReadOnlyDictionary<string, byte[]> snapshot, List<string> notices)
    {
        BiomeWork work = prep.Work;
        if (work.Targets.Count == 0) { return; }
        using ExecutionScope phase = parent.Child("biome." + (work.Command == "format" ? "format" : "check"));
        phase.AddCount("candidateFiles", work.Targets.Count);
        phase.AddCount("batches", prep.Batches.Count);
        for (int batch = 0; batch < prep.Batches.Count; batch++)
        {
            string[] arguments = prep.Batches[batch];
            (int exit, string output) = work.Runner is null
                ? Invoke(phase, root, work.Tool.Executable, arguments)
                : work.Runner(work.Tool.Executable, arguments);
            if (exit != 0)
            {
                phase.Finish(ExecutionOutcome.Failed, exit);
                string[] partial = snapshot.Where(entry => File.Exists(Path.Combine(root, entry.Key.Replace('/', Path.DirectorySeparatorChar))) && !entry.Value.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(root, entry.Key.Replace('/', Path.DirectorySeparatorChar)))))
                    .Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray();
                throw new ProductException($"Biome {work.Command} failed with exit code {exit}: formatting is incomplete and edits remain inspectable. Inspect or recover these paths explicitly: {string.Join(", ", partial)}. {output.Trim()}");
            }

            foreach (string line in Diagnostics(output))
            {
                notices.Add($"{work.PhaseName} batch {batch + 1}: {line}");
            }
        }

        phase.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// The native output lines that remain after the recognized summary is removed: styling is stripped, blank lines and separator rules are dropped,
    /// and every other line is retained in order (for example a warning). Nothing is parsed semantically.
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
