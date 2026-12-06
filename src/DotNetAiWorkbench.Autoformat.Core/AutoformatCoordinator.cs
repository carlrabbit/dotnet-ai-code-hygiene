using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>Controlled seams for the Biome pipeline: toolchain resolution and the native process runner (never used in production).</summary>
internal sealed record BiomeSeams(Func<string, BiomeTool> Resolve, Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> Runner);

/// <summary>
/// The standalone dispatch coordinator. It resolves the selection once, applies the Biome adoption decision table and all preflight
/// before any write, then runs the C# pipeline, the Biome pipeline, or both inside one shared clean Git checkpoint. C#-only selections
/// keep the existing pipeline exactly; Biome-only selections never acquire C# project context.
/// </summary>
public static class AutoformatCoordinator
{
    /// <summary>Runs one standalone format or normalize command against the repository root.</summary>
    public static RewriteResult Run(string root, string command, string[] paths, bool noRestore, ExecutionScope scope) => Run(root, command, paths, noRestore, scope, null);

    /// <summary>Controlled seam: the Biome toolchain resolution and native runner are supplied by the caller. Production passes null.</summary>
    internal static RewriteResult Run(string root, string command, string[] paths, bool noRestore, ExecutionScope scope, BiomeSeams? seams)
    {
        if (command is not ("format" or "normalize")) { throw new ArgumentException("Unknown rewrite command.", nameof(command)); }

        var notices = new List<string>();
        var csharpPaths = new List<string>();
        var explicitBiome = new List<string>();
        bool explicitRun = paths.Length > 0;
        // One lazily walked inventory answers every C# question of this run: whether a folder holds C# sources, and whether an implicit run has any.
        using var csharpProbe = new RepositorySession(root, scope);

        foreach (string raw in paths)
        {
            string full = Path.GetFullPath(Path.IsPathRooted(raw) ? raw : Path.Combine(root, raw));
            if (!IsWithin(root, full)) { throw new ProductException("Target is outside the repository."); }
            // A lexical path inside the root can still reach outside it through a symbolic link or junction; reject before any read.
            if (ReachesReparsePoint(root, full)) { throw new ProductException($"Target is or is below a symbolic link or junction and is not followed: {raw}"); }

            string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
            if (Directory.Exists(full))
            {
                // A folder is offered to the C# pipeline only when it holds C# sources, so a Biome-only folder never requires the C# policy.
                if (csharpProbe.ResolveTargets([raw]).Length > 0) { csharpPaths.Add(raw); }
                explicitBiome.Add(relative);
            }
            else if (File.Exists(full))
            {
                if (full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) { csharpPaths.Add(raw); }
                else if (BiomePolicy.HasSupportedExtension(relative)) { explicitBiome.Add(relative); }
                else { notices.Add($"Skipped unsupported explicit file: {relative}"); }
            }
            else
            {
                throw new ProductException($"Target does not exist: {raw}");
            }
        }

        bool implicitRun = !explicitRun;
        IReadOnlyList<string> inventory = implicitRun || explicitBiome.Count > 0
            ? BiomePipeline.Inventory(scope, root)
            : [];
        var biomeTargets = new List<string>();
        if (implicitRun)
        {
            biomeTargets.AddRange(inventory);
        }
        else
        {
            foreach (string relative in explicitBiome.Distinct(StringComparer.Ordinal))
            {
                if (Directory.Exists(Path.Combine(root, relative)))
                {
                    string prefix = relative is "" or "." ? "" : relative + "/";
                    biomeTargets.AddRange(inventory.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)));
                }
                else if (inventory.Contains(relative, StringComparer.Ordinal))
                {
                    biomeTargets.Add(relative);
                }
                else
                {
                    notices.Add($"Skipped explicit file with no eligible Biome source: {relative}");
                }
            }
        }

        biomeTargets = biomeTargets.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        BiomeTool? tool = null;
        if (biomeTargets.Count > 0)
        {
            if (BiomePolicy.Classify(root) != BiomePolicy.AdoptionState.Adopted)
            {
                if (!implicitRun) { BiomePolicy.RequireAdopted(root); }
                // An implicit whole-repository run without adoption keeps the C# behavior and reports the skipped Biome candidates.
                notices.Add($"Skipped {biomeTargets.Count} Biome candidate(s): Biome is not adopted at the repository root. Run `dotnet autoformat init --biome` to opt in.");
                biomeTargets.Clear();
            }
        }

        if (biomeTargets.Count > 0)
        {
            BiomePolicy.RequireNoNestedConfiguration(root, biomeTargets);
            tool = seams is null ? BiomeToolchain.Resolve(root) : seams.Resolve(root);
        }

        bool biomeSelected = tool is not null;
        // An implicit run selects the C# pipeline only when C# sources exist: a repository with neither C# nor Biome targets is a zero-target result.
        bool csharpSelected = explicitRun ? csharpPaths.Count > 0 : csharpProbe.ResolveTargets([]).Length > 0;
        if (!csharpSelected && !biomeSelected)
        {
            return new RewriteResult(command, 0, 0, 0, [], [], [], notices, []);
        }

        if (csharpSelected)
        {
            // Standalone C# commands never migrate the managed block; a historical block gets an explicit init instruction.
            using ExecutionScope policy = scope.Child("policy.managedBlock", measureResources: false);
            AutoformatPolicy.RequireCurrentManagedBlock(root);
            policy.Finish(ExecutionOutcome.Complete);
        }

        BiomeWork? work = biomeSelected ? new BiomeWork(command, biomeTargets, tool!, BiomeRules(command, biomeTargets), seams?.Runner) : null;
        if (!csharpSelected)
        {
            return RunBiomeOnly(root, command, work!, notices, scope);
        }

        RewriteResult result = new RewriteEngine(root, scope).Rewrite(command, explicitRun ? csharpPaths.ToArray() : [], noRestore, work);
        return result with { Notices = [.. notices, .. result.Notices] };
    }

    /// <summary>The rule identifiers reported for the Biome selection: formatting only for non-JS/TS, and only for normalize.</summary>
    internal static IReadOnlyList<string> BiomeRules(string command, IReadOnlyList<string> targets)
    {
        if (command != "normalize" || !targets.Any(BiomePolicy.IsScript)) { return []; }
        return [.. BiomePolicy.SelectedRuleIds, BiomePolicy.OrganizeImportsRuleId];
    }

    /// <summary>Biome-only selection: one shared checkpoint, the Biome batches, the unexpected-change proof and the finalize checks.</summary>
    private static RewriteResult RunBiomeOnly(string root, string command, BiomeWork work, List<string> notices, ExecutionScope scope)
    {
        using ExecutionScope span = scope.Child("rewrite." + command);
        try
        {
            RewriteResult result = BiomeOnlyWithinSpan(root, command, work, notices, span);
            span.Finish(ExecutionOutcome.Complete);
            return result;
        }
        catch (Exception)
        {
            span.Finish(ExecutionOutcome.Failed);
            throw;
        }
    }

    private static RewriteResult BiomeOnlyWithinSpan(string root, string command, BiomeWork work, List<string> notices, ExecutionScope span)
    {
        // Every validation completes before the first byte is written.
        BiomePipeline.Preflight(root, work);
        var snapshot = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string relative in work.Targets)
        {
            snapshot[relative] = File.ReadAllBytes(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        }

        string head, index;
        using (ExecutionScope checkpoint = span.Child("checkpoint"))
        {
            string status = BiomePipeline.RunGit(checkpoint, root, "status", "--porcelain", "--untracked-files=all");
            if (status.Length > 0) { throw new ProductException("Mutating Autoformat runs require a clean Git worktree and index. Commit or explicitly restore intended changes, then rerun."); }
            head = BiomePipeline.TryGit(checkpoint, root, "rev-parse", "--verify", "HEAD").Trim();
            if (head.Length == 0) { throw new ProductException("Mutating Autoformat runs require a known Git HEAD checkpoint."); }
            index = BiomePipeline.RunGit(checkpoint, root, "diff", "--cached", "--binary");
            checkpoint.Finish(ExecutionOutcome.Complete);
        }

        BiomePipeline.RunBatches(span, root, work, snapshot);

        var selected = work.Targets.ToHashSet(StringComparer.Ordinal);
        string[] unexpected;
        using (ExecutionScope verify = span.Child("biomeTrackedVerify"))
        {
            unexpected = RewriteEngine.TrackedChangeFingerprints(verify, root, requiresCheckpoint: true).Keys
                .Where(path => !selected.Contains(path)).Order(StringComparer.Ordinal).ToArray();
            verify.Finish(unexpected.Length == 0 ? ExecutionOutcome.Complete : ExecutionOutcome.Failed);
        }

        if (unexpected.Length > 0)
        {
            throw new ProductException($"Biome changed tracked files outside the selected set ({string.Join(", ", unexpected.Take(10))}); formatting is incomplete and the worktree is left for inspection.");
        }

        using (ExecutionScope finish = span.Child("finalize"))
        {
            string afterHead = BiomePipeline.RunGit(finish, root, "rev-parse", "--verify", "HEAD").Trim();
            string afterIndex = BiomePipeline.RunGit(finish, root, "diff", "--cached", "--binary");
            if (afterHead != head || afterIndex != index)
            {
                throw new ProductException("Git HEAD or index changed during formatting. The run is incomplete; inspect the worktree and preserve the current edits before recovery.");
            }

            string[] changed = work.Targets.Where(relative => !snapshot[relative].AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)))))
                .Order(StringComparer.Ordinal).ToArray();
            finish.AddCount("changedFiles", changed.Length);
            finish.Finish(ExecutionOutcome.Complete);
            span.AddCount("changedFiles", changed.Length);
            return new RewriteResult(command, work.Targets.Count, changed.Length, work.Targets.Count - changed.Length, work.Targets, changed, work.SelectedRules, notices, [work.PhaseName]);
        }
    }

    private static bool IsWithin(string root, string full)
    {
        string trimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full.Equals(trimmed, StringComparison.OrdinalIgnoreCase) || full.StartsWith(trimmed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReachesReparsePoint(string root, string full)
    {
        for (string? current = full; current is not null && current.Length > root.Length; current = Path.GetDirectoryName(current))
        {
            // A missing target is reported by the existence check that follows; only existing entries have attributes to inspect.
            if (!File.Exists(current) && !Directory.Exists(current)) { continue; }
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) { return true; }
        }

        return false;
    }
}
