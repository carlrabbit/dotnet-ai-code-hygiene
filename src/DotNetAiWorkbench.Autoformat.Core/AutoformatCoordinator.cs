using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>Controlled seams for the Biome pipeline: toolchain resolution and the native process runner (never used in production).</summary>
internal sealed record BiomeSeams(Func<string, BiomeTool> Resolve, Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> Runner);

/// <summary>
/// One prepared run for the shared lifecycle. The C# and Biome work are prepared before any write; either may be absent. The C# work is
/// present only when it has eligible sources, and the Biome work only when it has targets.
/// </summary>
internal sealed record PreparedRun(string Root, string Command, bool NoRestore, bool RequireCleanCheckpoint, bool ReportEmptyCSharpRules,
    CSharpPipeline CSharp, CSharpPreparation? CSharpWork, BiomePreparation? BiomeWork, IReadOnlyList<string> Notices);

/// <summary>
/// The one Autoformat execution lifecycle. Standalone runs select C# and Biome work together and prepare both before any write; the legacy
/// C#-only engine enters the same lifecycle with the C# pipeline alone. The lifecycle owns the single snapshot, the single clean checkpoint,
/// the restore guard, the boundary proofs after each language, the single finalize, the workload record and the executed phase list.
/// </summary>
public static class AutoformatCoordinator
{
    /// <summary>Runs one standalone format or normalize command against the repository root.</summary>
    public static RewriteResult Run(string root, string command, string[] paths, bool noRestore, ExecutionScope scope) => Run(root, command, paths, noRestore, scope, null, null);

    /// <summary>Controlled seam: the Biome toolchain resolution and native runner are supplied by the caller. Production passes null.</summary>
    internal static RewriteResult Run(string root, string command, string[] paths, bool noRestore, ExecutionScope scope, BiomeSeams? seams) => Run(root, command, paths, noRestore, scope, seams, null);

    /// <summary>Controlled seams for both languages. Production passes null for both.</summary>
    internal static RewriteResult Run(string root, string command, string[] paths, bool noRestore, ExecutionScope scope, BiomeSeams? seams, CSharpSeams? csharpSeams)
    {
        ValidateCommand(command);
        using ExecutionScope span = scope.Child("rewrite." + command);
        // The span finishes explicitly: Complete only after the product result exists, Failed on any exception.
        try
        {
            using var session = new RepositorySession(root, span, standalone: true);
            RewriteResult result = PrepareStandalone(root, command, paths, noRestore, session, span, seams, csharpSeams);
            span.Finish(ExecutionOutcome.Complete);
            return result;
        }
        catch (Exception)
        {
            span.Finish(ExecutionOutcome.Failed);
            throw;
        }
    }

    /// <summary>
    /// The legacy C#-only entry used by <see cref="RewriteEngine"/>: the same discovery, preparation and lifecycle with the C# pipeline alone.
    /// It never discovers, configures or runs Biome, and keeps the established legacy discovery exclusions.
    /// </summary>
    internal static RewriteResult RunCSharpOnly(string root, string command, string[] paths, bool noRestore, ExecutionScope scope, bool requireCleanCheckpoint, CSharpSeams? csharpSeams)
    {
        ValidateCommand(command);
        ExecutionPlan plan = ExecutionPlan.For(command);
        using ExecutionScope span = scope.Child("rewrite." + command);
        try
        {
            using var session = new RepositorySession(root, span);
            var csharp = new CSharpPipeline(root, csharpSeams);
            string[] targets = csharp.Discover(span, session, paths);
            CSharpPreparation? work = null;
            if (targets.Length > 0)
            {
                CSharpPreparation prepared = csharp.Prepare(span, session, plan, targets, paths, requireCleanCheckpoint, standalone: false);
                if (prepared.Eligible.Length > 0) { work = prepared; }
            }

            RewriteResult result = RunPrepared(span, new PreparedRun(root, command, noRestore, requireCleanCheckpoint, ReportEmptyCSharpRules: true, csharp, work, null, []));
            span.Finish(ExecutionOutcome.Complete);
            return result;
        }
        catch (Exception)
        {
            span.Finish(ExecutionOutcome.Failed);
            throw;
        }
    }

    /// <summary>The rule identifiers reported for the Biome selection: formatting only for non-JS/TS, and only for normalize.</summary>
    internal static IReadOnlyList<string> BiomeRules(string command, IReadOnlyList<string> targets)
    {
        if (command != "normalize" || !targets.Any(BiomePolicy.IsScript)) { return []; }
        return BiomePolicy.OrganizeImportsEnabled ? [.. BiomePolicy.SelectedRuleIds, BiomePolicy.OrganizeImportsRuleId] : [.. BiomePolicy.SelectedRuleIds];
    }

    /// <summary>
    /// Standalone classification and preparation. Explicit paths are classified first (C# sources and folders for the C# pipeline, supported
    /// files and folders for Biome); the Biome adoption decision and every Biome preflight run before any C# project is evaluated.
    /// </summary>
    private static RewriteResult PrepareStandalone(string root, string command, string[] paths, bool noRestore, RepositorySession session, ExecutionScope span,
        BiomeSeams? seams, CSharpSeams? csharpSeams)
    {
        ExecutionPlan plan = ExecutionPlan.For(command);
        var notices = new List<string>();
        var csharpInputs = new List<string>();
        var biomeDirectories = new List<string>();
        var biomeFiles = new List<string>();
        bool implicitRun = paths.Length == 0;
        foreach (string raw in paths)
        {
            string full = Path.GetFullPath(Path.IsPathRooted(raw) ? raw : Path.Combine(root, raw));
            if (!AutoformatGit.IsWithin(root, full)) { throw new ProductException("Target is outside the repository."); }
            // A lexical path inside the root can still reach outside it through a symbolic link or junction; reject before any read.
            if (AutoformatGit.ReachesReparsePoint(root, full)) { throw new ProductException($"Target is or is below a symbolic link or junction and is not followed: {raw}"); }

            string relative = NormalizeRelative(root, full);
            if (Directory.Exists(full))
            {
                // A folder is a C# input (the session keeps only folders with C# sources) and a Biome scope (the tracked inventory decides).
                csharpInputs.Add(raw);
                biomeDirectories.Add(relative);
            }
            else if (File.Exists(full))
            {
                if (full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) { csharpInputs.Add(raw); }
                else if (BiomePolicy.HasSupportedExtension(relative)) { biomeFiles.Add(relative); }
                else { notices.Add($"Skipped unsupported explicit file: {relative}"); }
            }
            else
            {
                throw new ProductException($"Target does not exist: {raw}");
            }
        }

        var csharp = new CSharpPipeline(root, csharpSeams);
        // The C# inputs: none for a whole-repository run (the walk selects everything), otherwise the explicit C# sources and folders.
        string[] csharpArguments = implicitRun ? Array.Empty<string>() : csharpInputs.ToArray();
        // C# discovery is a walk only: no project is evaluated until a C# target needs an owner.
        string[] csharpTargets = implicitRun || csharpInputs.Count > 0 ? csharp.Discover(span, session, csharpArguments) : Array.Empty<string>();

        BiomePreparation? biome = null;
        if (implicitRun || biomeDirectories.Count > 0 || biomeFiles.Count > 0)
        {
            biome = PrepareBiome(root, command, implicitRun, biomeDirectories, biomeFiles, notices, span, seams);
        }

        CSharpPreparation? csharpWork = null;
        if (csharpTargets.Length > 0)
        {
            // Project evaluation happens only now, after the Biome adoption and preflight decisions have passed.
            CSharpPreparation prepared = csharp.Prepare(span, session, plan, csharpTargets, csharpArguments, requireCleanCheckpoint: true, standalone: true);
            if (prepared.Eligible.Length > 0) { csharpWork = prepared; }
        }

        if (csharpWork is null && biome is null && !implicitRun)
        {
            notices.Add("No eligible C# or Biome source in the selection.");
        }

        return RunPrepared(span, new PreparedRun(root, command, noRestore, RequireCleanCheckpoint: true, ReportEmptyCSharpRules: false, csharp, csharpWork, biome, notices));
    }

    /// <summary>
    /// The Biome selection and its preparation: the tracked inventory, reparse decisions, the adoption decision table, the nested configuration
    /// check, the repository-local toolchain and the preflight. Returns null when no Biome target remains.
    /// </summary>
    private static BiomePreparation? PrepareBiome(string root, string command, bool implicitRun, List<string> directories, List<string> files, List<string> notices,
        ExecutionScope span, BiomeSeams? seams)
    {
        BiomeInventory inventory;
        using (ExecutionScope discovery = span.Child("biomeDiscovery"))
        {
            inventory = BiomePipeline.Inventory(discovery, root);
            discovery.Finish(ExecutionOutcome.Complete);
        }

        (IReadOnlyList<string> selected, IReadOnlySet<string> explicitFiles) = BiomePipeline.Select(inventory, implicitRun, directories, files, notices);
        // Reparse reachability is decided before any read: an explicit file fails the request, a folder candidate is excluded with a notice.
        var targets = new List<string>();
        foreach (string relative in selected)
        {
            if (!AutoformatGit.ReachesReparsePoint(root, FullBiomePath(root, relative))) { targets.Add(relative); continue; }
            if (explicitFiles.Contains(relative))
            {
                throw new ProductException($"Target is or is below a symbolic link or junction and is not followed: {relative}");
            }

            notices.Add($"Skipped Biome source below a symbolic link or junction: {relative}");
        }

        if (targets.Count > 0 && BiomePolicy.Classify(root) != BiomePolicy.AdoptionState.Adopted)
        {
            if (!implicitRun) { BiomePolicy.RequireAdopted(root); }
            // An implicit whole-repository run without adoption keeps the C# behavior and reports the skipped Biome candidates.
            notices.Add($"Skipped {targets.Count} Biome candidate(s): Biome is not adopted at the repository root. Run `dotnet autoformat init --biome` to opt in.");
            targets.Clear();
        }

        if (targets.Count == 0) { return null; }
        BiomePolicy.RequireNoNestedConfiguration(root, targets);
        BiomeTool tool = seams is null ? BiomeToolchain.Resolve(root) : seams.Resolve(root);
        var work = new BiomeWork(command, targets, tool, BiomeRules(command, targets), seams?.Runner);
        return BiomePipeline.Prepare(root, work);
    }

    /// <summary>
    /// The shared lifecycle. One snapshot, one checkpoint and one tracked baseline serve every language. The C# phases run first, then the
    /// Biome phase; each language's boundary is proven before the next one starts, and a failure leaves edits inspectable without rollback.
    /// </summary>
    internal static RewriteResult RunPrepared(ExecutionScope span, PreparedRun run)
    {
        ExecutionPlan plan = ExecutionPlan.For(run.Command);
        string root = run.Root;
        CSharpPreparation? cs = run.CSharpWork;
        BiomePreparation? bio = run.BiomeWork;
        string[] csharpAbsolute = cs?.Eligible ?? [];
        string[] csharpRelative = cs is null ? [] : csharpAbsolute.Select(cs.Session.Relative).ToArray();
        string[] biomeRelative = bio is null ? [] : bio.Work.Targets.ToArray();
        IEnumerable<string> csharpRules = cs is not null || run.ReportEmptyCSharpRules ? plan.ReportedRuleIds : Array.Empty<string>();
        string[] selectedRules = csharpRules.Concat(bio?.Work.SelectedRules ?? []).ToArray();
        var notices = new List<string>(run.Notices);

        span.AddCount("eligibleFiles", csharpRelative.Length);
        int selectedCount = csharpRelative.Length + biomeRelative.Length;
        if (selectedCount == 0)
        {
            // Zero targets: no checkpoint, no restore, no process, and no executed phase.
            return new RewriteResult(run.Command, 0, 0, 0, [], [], selectedRules, notices, []);
        }

        // The invocation-level selected-file total is the union, added exactly once for the rewrite.
        span.AddWorkload("selectedFiles", selectedCount);

        // Every source byte is read once before the checkpoint inspection and before any write.
        var csharpBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using (ExecutionScope snapshot = span.Child("sourceSnapshot"))
        {
            foreach (string path in csharpAbsolute) { csharpBytes[path] = AutoformatGit.ReadSource(snapshot, path); }
            snapshot.Finish(ExecutionOutcome.Complete);
        }

        var biomeBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string relative in biomeRelative) { biomeBytes[relative] = AutoformatGit.ReadSource(span, FullBiomePath(root, relative)); }

        string head, index;
        IReadOnlyDictionary<string, string> baseline;
        using (ExecutionScope checkpoint = span.Child("checkpoint"))
        {
            if (run.RequireCleanCheckpoint)
            {
                string status = AutoformatGit.Git(checkpoint, root, "status", "--porcelain", "--untracked-files=all");
                if (status.Length > 0) { throw new ProductException("Mutating Autoformat runs require a clean Git worktree and index. Commit or explicitly restore intended changes, then rerun."); }
            }

            head = AutoformatGit.TryGit(checkpoint, root, "rev-parse", "--verify", "HEAD").Trim();
            if (run.RequireCleanCheckpoint && head.Length == 0) { throw new ProductException("Mutating Autoformat runs require a known Git HEAD checkpoint."); }
            index = head.Length == 0 ? "" : AutoformatGit.Git(checkpoint, root, "diff", "--cached", "--binary");
            baseline = AutoformatGit.TrackedChangeFingerprints(checkpoint, root, requiresCheckpoint: head.Length > 0);
            checkpoint.AddCount("trackedChangesBefore", baseline.Count);
            checkpoint.Finish(ExecutionOutcome.Complete);
        }

        if (cs is not null)
        {
            // Restore touches only the prepared C# roots, before any language executes; it never runs for a Biome-only selection.
            if (!run.NoRestore && plan.RequiresEvaluatedProjects)
            {
                run.CSharp.Restore(span, cs, run.NoRestore);
                VerifyRestore(span, root, csharpAbsolute, csharpBytes, biomeRelative, biomeBytes, baseline, head, index);
            }
        }

        if (cs is not null)
        {
            run.CSharp.Execute(span, cs, csharpBytes, notices);
            VerifyBoundary(span, root, ("C# formatting", "after the C# phases"), baseline, head, index, new HashSet<string>(csharpRelative, StringComparer.Ordinal));
        }

        IReadOnlyDictionary<string, byte[]>? afterCsharp = null;
        if (bio is not null)
        {
            if (cs is not null)
            {
                // The C# output is the Biome phase's input; it is captured here so a later Biome write to it is detected.
                afterCsharp = csharpAbsolute.ToDictionary(path => path, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
            }

            BiomePipeline.Execute(span, root, bio, biomeBytes, notices);
            VerifyBoundary(span, root, ("Biome", "after the Biome phase"), baseline, head, index, new HashSet<string>(csharpRelative.Concat(biomeRelative), StringComparer.Ordinal));
            if (afterCsharp is not null)
            {
                foreach (string path in csharpAbsolute)
                {
                    if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(afterCsharp[path]))
                    {
                        throw new ProductException($"Biome changed the C# source '{Path.GetRelativePath(root, path).Replace('\\', '/')}' that C# formatting had already processed; formatting is incomplete and the worktree is left for inspection.");
                    }
                }
            }
        }

        using (ExecutionScope finish = span.Child("finalize"))
        {
            if (head.Length > 0)
            {
                string afterHead = AutoformatGit.Git(finish, root, "rev-parse", "--verify", "HEAD").Trim();
                string afterIndex = AutoformatGit.Git(finish, root, "diff", "--cached", "--binary");
                if (afterHead != head || afterIndex != index)
                {
                    throw new ProductException("Git HEAD or index changed during formatting. The run is incomplete; inspect the worktree and preserve the current edits before recovery.");
                }
            }

            string[] changed = csharpAbsolute.Where(path => !csharpBytes[path].AsSpan().SequenceEqual(AutoformatGit.ReadSource(finish, path)))
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Concat(biomeRelative.Where(relative => !biomeBytes[relative].AsSpan().SequenceEqual(AutoformatGit.ReadSource(finish, FullBiomePath(root, relative)))))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            finish.AddCount("changedFiles", changed.Length);
            finish.Finish(ExecutionOutcome.Complete);
            span.AddCount("changedFiles", changed.Length);

            string[] selectedPaths = csharpRelative.Concat(biomeRelative).Order(StringComparer.Ordinal).ToArray();
            var executed = new List<string>();
            if (cs is not null) { executed.AddRange(plan.PhaseNames); }
            if (bio is not null) { executed.Add(bio.Work.PhaseName); }
            return new RewriteResult(run.Command, selectedCount, changed.Length, Math.Max(0, selectedCount - changed.Length), selectedPaths, changed, selectedRules, notices, executed);
        }
    }

    /// <summary>
    /// Restore proof: the checkpoint is unchanged, every selected source (C# and Biome) keeps its original bytes, and no tracked file outside
    /// the pre-restore baseline changed. A failure stops before any language executes.
    /// </summary>
    private static void VerifyRestore(ExecutionScope parent, string root, string[] csharpAbsolute, IReadOnlyDictionary<string, byte[]> csharpBytes,
        string[] biomeRelative, IReadOnlyDictionary<string, byte[]> biomeBytes, IReadOnlyDictionary<string, string> baseline, string head, string index)
    {
        using ExecutionScope verify = parent.Child("restoreVerify");
        if (head.Length > 0)
        {
            string currentHead = AutoformatGit.TryGit(verify, root, "rev-parse", "--verify", "HEAD").Trim();
            string currentIndex = AutoformatGit.Git(verify, root, "diff", "--cached", "--binary");
            if (currentHead != head || currentIndex != index)
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException("dotnet restore changed Git HEAD or the index; no formatting was applied. Inspect the worktree and rerun.");
            }
        }

        foreach (string path in csharpAbsolute)
        {
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(csharpBytes[path]))
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException($"dotnet restore changed source file '{Path.GetRelativePath(root, path).Replace('\\', '/')}'; no formatting was applied and the worktree is left for inspection.");
            }
        }

        foreach (string relative in biomeRelative)
        {
            if (!File.ReadAllBytes(FullBiomePath(root, relative)).AsSpan().SequenceEqual(biomeBytes[relative]))
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException($"dotnet restore changed Biome source file '{relative}'; no formatting was applied and the worktree is left for inspection.");
            }
        }

        string[] unexpected = AutoformatGit.UnexpectedChanges(baseline, AutoformatGit.TrackedChangeFingerprints(verify, root, head.Length > 0), new HashSet<string>(StringComparer.Ordinal));
        verify.AddCount("sourcesVerified", csharpAbsolute.Length + biomeRelative.Length);
        if (unexpected.Length > 0)
        {
            verify.Finish(ExecutionOutcome.Failed);
            string list = string.Join(", ", unexpected.Take(10).Select(path => "'" + path + "'"));
            throw new ProductException($"dotnet restore changed tracked files ({list}{(unexpected.Length > 10 ? ", and more" : "")}); no formatting was applied and the worktree is left for inspection.");
        }

        verify.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// The boundary proof after one language: the checkpoint is unchanged, and the tracked changes since the baseline are within that language's
    /// selection (and, after Biome, the union). A failure leaves the worktree inspectable; subsequent languages do not run.
    /// </summary>
    private static void VerifyBoundary(ExecutionScope parent, string root, (string Owner, string Label) label, IReadOnlyDictionary<string, string> baseline, string head, string index, IReadOnlySet<string> allowed)
    {
        using ExecutionScope verify = parent.Child("phaseBoundary");
        if (head.Length > 0)
        {
            string currentHead = AutoformatGit.TryGit(verify, root, "rev-parse", "--verify", "HEAD").Trim();
            string currentIndex = AutoformatGit.Git(verify, root, "diff", "--cached", "--binary");
            if (currentHead != head || currentIndex != index)
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException($"Git HEAD or index changed during formatting ({label.Label}); formatting is incomplete and the worktree is left for inspection. Inspect the worktree and preserve the current edits before recovery.");
            }
        }

        string[] unexpected = AutoformatGit.UnexpectedChanges(baseline, AutoformatGit.TrackedChangeFingerprints(verify, root, head.Length > 0), allowed);
        if (unexpected.Length > 0)
        {
            verify.Finish(ExecutionOutcome.Failed);
            string list = string.Join(", ", unexpected.Take(10).Select(path => "'" + path + "'"));
            throw new ProductException($"{label.Owner} changed tracked files outside the selected set ({list}{(unexpected.Length > 10 ? ", and more" : "")}); formatting is incomplete and the worktree is left for inspection.");
        }

        verify.Finish(ExecutionOutcome.Complete);
    }

    private static void ValidateCommand(string command)
    {
        if (command is not ("format" or "normalize")) { throw new ArgumentException("Unknown rewrite command.", nameof(command)); }
    }

    /// <summary>A repository-relative, forward-slash spelling of a full path (the repository root itself is the empty string).</summary>
    private static string NormalizeRelative(string root, string full)
    {
        string relative = Path.GetRelativePath(root, full).Replace('\\', '/');
        return relative == "." ? string.Empty : relative;
    }

    private static string FullBiomePath(string root, string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
}
