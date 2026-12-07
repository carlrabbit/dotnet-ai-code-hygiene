using DotNetAiWorkbench.Autoformat.Core.Razor;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>Controlled seams for the Biome pipeline: toolchain resolution and the native process runner (never used in production).</summary>
internal sealed record BiomeSeams(Func<string, BiomeTool> Resolve, Func<string, IReadOnlyList<string>, (int ExitCode, string Output)> Runner);

/// <summary>
/// One prepared run for the shared lifecycle. The C#, Razor and Biome work are prepared before any write; each may be absent. The Razor work
/// is present whenever Razor candidates were prepared, so its skipped and context files stay guarded; its eligible sources decide the phase.
/// ExcludedContext lists the consumer-excluded Biome files in the requested scope: read-only context, guarded whenever any language executes,
/// independently of whether native Biome work exists.
/// </summary>
internal sealed record PreparedRun(string Root, string Command, bool NoRestore, bool RequireCleanCheckpoint, CSharpPipeline CSharp, CSharpPreparation? CSharpWork,
    BiomePreparation? BiomeWork, RazorPreparation? RazorWork, IReadOnlyList<string> Notices, IReadOnlyList<string> ExcludedContext);

/// <summary>
/// The one Autoformat execution lifecycle. Standalone runs select C#, Razor and Biome work together and prepare all of it before any write;
/// Hygiene's C#-only delegation (<see cref="RunCSharpForHygiene"/>) enters the same lifecycle with the C# pipeline alone and no clean checkpoint.
/// The lifecycle owns the single snapshot ledger, the single clean checkpoint, the restore guard, the boundary proofs after each language, the
/// single finalize, the workload record and the executed phase list. Phases run in the order C# → Razor → Biome.
/// </summary>
public static class AutoformatCoordinator
{
    /// <summary>Runs one standalone format or normalize command against the repository root.</summary>
    public static RewriteResult Run(string root, string command, string[] paths, bool noRestore, ExecutionScope scope) => Run(root, command, paths, noRestore, scope, null, null, null);

    /// <summary>Controlled seam: the Biome toolchain resolution and native runner are supplied by the caller. Production passes null.</summary>
    internal static RewriteResult Run(string root, string command, string[] paths, bool noRestore, ExecutionScope scope, BiomeSeams? seams) => Run(root, command, paths, noRestore, scope, seams, null, null);

    /// <summary>Controlled seams for the languages. Production passes null for every seam.</summary>
    internal static RewriteResult Run(string root, string command, string[] paths, bool noRestore, ExecutionScope scope, BiomeSeams? seams, CSharpSeams? csharpSeams,
        RazorSeams? razorSeams = null)
    {
        ValidateCommand(command);
        using ExecutionScope span = scope.Child("rewrite." + command);
        // The span finishes explicitly: Complete only after the product result exists, Failed on any exception.
        try
        {
            using var session = new RepositorySession(root, span);
            using var razor = new RazorHostProvider(root, span, razorSeams);
            RewriteResult result = PrepareStandalone(root, command, paths, noRestore, session, span, seams, csharpSeams, razor);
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
    /// Hygiene's C# delegation: the same discovery, preparation and lifecycle with the C# pipeline alone, the normal SDK restore, and no
    /// mandatory clean checkpoint, so a pre-existing dirty worktree is permitted. It never discovers, configures or runs Biome or Razor. The
    /// root is resolved from the cwd with the standard repository search.
    /// </summary>
    public static RewriteResult RunCSharpForHygiene(string? cwd, string command, string[] paths, ExecutionScope scope) =>
        RunCSharp(RepositorySession.FindRoot(cwd), command, paths, noRestore: false, scope, requireCleanCheckpoint: false, csharpSeams: null);

    /// <summary>
    /// The C#-only lifecycle. Production delegation passes no seams and no mandatory checkpoint (see <see cref="RunCSharpForHygiene"/>); tests
    /// use the seams to observe or replace the SDK and restore processes, and choose the checkpoint explicitly for their fixture.
    /// </summary>
    internal static RewriteResult RunCSharp(string root, string command, string[] paths, bool noRestore, ExecutionScope scope, bool requireCleanCheckpoint, CSharpSeams? csharpSeams)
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

            RewriteResult result = RunPrepared(span, new PreparedRun(root, command, noRestore, requireCleanCheckpoint, csharp, work, null, null, [], []));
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
    /// files and folders for Biome, Razor files and folders for the Razor layout); Razor and Biome preflight run before any C# project is
    /// evaluated, and nothing is written until every preparation has passed.
    /// </summary>
    private static RewriteResult PrepareStandalone(string root, string command, string[] paths, bool noRestore, RepositorySession session, ExecutionScope span,
        BiomeSeams? seams, CSharpSeams? csharpSeams, RazorHostProvider razor)
    {
        ExecutionPlan plan = ExecutionPlan.For(command);
        var notices = new List<string>();
        var csharpInputs = new List<string>();
        var biomeDirectories = new List<string>();
        var biomeFiles = new List<string>();
        var razorDirectories = new List<string>();
        var razorFiles = new List<string>();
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
                // A folder is a C# input (the session keeps only folders with C# sources), a Biome scope and a Razor scope (the tracked inventory decides).
                csharpInputs.Add(raw);
                biomeDirectories.Add(relative);
                razorDirectories.Add(relative);
            }
            else if (File.Exists(full))
            {
                if (full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) { csharpInputs.Add(raw); }
                else if (RazorSelection.IsRazorPath(relative)) { razorFiles.Add(relative); }
                else if (BiomePolicy.HasSupportedExtension(relative)) { biomeFiles.Add(relative); }
                else { notices.Add($"Skipped unsupported explicit file: {relative}"); }
            }
            else
            {
                throw new ProductException($"Target does not exist: {raw}");
            }
        }

        // The tracked inventory is listed at most once per invocation, and only when a tracked language needs it.
        IReadOnlyList<string>? tracked = null;
        IReadOnlyList<string> Tracked()
        {
            if (tracked is null)
            {
                using ExecutionScope inventory = span.Child("trackedInventory");
                tracked = TrackedFiles.Regular(inventory, root);
                inventory.Finish(ExecutionOutcome.Complete);
            }

            return tracked;
        }

        RazorPreparation? razorWork = null;
        if (implicitRun || razorDirectories.Count > 0 || razorFiles.Count > 0)
        {
            IReadOnlyList<RazorCandidate> candidates = RazorSelection.Select(Tracked(), implicitRun, razorDirectories, razorFiles, notices);
            if (candidates.Count > 0) { razorWork = RazorWorkflow.Prepare(span, root, candidates, razor, notices); }
        }

        var csharp = new CSharpPipeline(root, csharpSeams);
        // The C# inputs: none for a whole-repository run (the walk selects everything), otherwise the explicit C# sources and folders.
        string[] csharpArguments = implicitRun ? Array.Empty<string>() : csharpInputs.ToArray();
        // C# discovery is a walk only: no project is evaluated until a C# target needs an owner.
        string[] csharpTargets = implicitRun || csharpInputs.Count > 0 ? csharp.Discover(span, session, csharpArguments) : Array.Empty<string>();

        BiomePreparation? biome = null;
        IReadOnlyList<string> biomeExcluded = [];
        if (implicitRun || biomeDirectories.Count > 0 || biomeFiles.Count > 0)
        {
            (biome, biomeExcluded) = PrepareBiome(root, command, implicitRun, biomeDirectories, biomeFiles, notices, span, seams, Tracked());
        }

        CSharpPreparation? csharpWork = null;
        if (csharpTargets.Length > 0)
        {
            // Project evaluation happens only now, after the Razor and Biome decisions have passed.
            CSharpPreparation prepared = csharp.Prepare(span, session, plan, csharpTargets, csharpArguments, requireCleanCheckpoint: true, standalone: true);
            if (prepared.Eligible.Length > 0) { csharpWork = prepared; }
        }

        if (csharpWork is null && biome is null && razorWork?.Eligible.Count is not > 0 && !implicitRun)
        {
            notices.Add("No eligible C#, Razor or Biome source in the selection.");
        }

        return RunPrepared(span, new PreparedRun(root, command, noRestore, RequireCleanCheckpoint: true, csharp, csharpWork, biome, razorWork, notices, biomeExcluded));
    }

    /// <summary>
    /// The Biome selection and its preparation: the tracked inventory, reparse decisions, the adoption decision table, the nested configuration
    /// check, the repository-local toolchain and the preflight. The native preparation is null when no Biome target remains; the consumer-excluded
    /// files in the requested scope are returned independently, because they are guarded as read-only context whenever another language executes.
    /// </summary>
    private static (BiomePreparation? Work, IReadOnlyList<string> ExcludedContext) PrepareBiome(string root, string command, bool implicitRun, List<string> directories,
        List<string> files, List<string> notices, ExecutionScope span, BiomeSeams? seams, IReadOnlyList<string> tracked)
    {
        // The root configuration is read once per invocation: its consumer exclusions are compiled into one immutable value before any candidate is decided.
        BiomePolicy.BiomeRootPolicy policy = BiomePolicy.BiomeRootPolicy.Load(root);
        BiomeExclusions exclusions = policy.State == BiomePolicy.AdoptionState.Adopted ? policy.Exclusions : BiomeExclusions.None;
        BiomeInventory inventory;
        using (ExecutionScope discovery = span.Child("biomeDiscovery"))
        {
            inventory = BiomePipeline.Inventory(discovery, tracked, exclusions);
            discovery.Finish(ExecutionOutcome.Complete);
        }

        BiomeSelection selection = BiomePipeline.Select(inventory, implicitRun, directories, files, notices);
        IReadOnlySet<string> explicitFiles = selection.ExplicitFiles;
        // Reparse reachability is decided before any read: an explicit file fails the request, a folder candidate is excluded with a notice.
        var targets = new List<string>();
        foreach (string relative in selection.Targets)
        {
            if (!AutoformatGit.ReachesReparsePoint(root, FullBiomePath(root, relative))) { targets.Add(relative); continue; }
            if (explicitFiles.Contains(relative))
            {
                throw new ProductException($"Target is or is below a symbolic link or junction and is not followed: {relative}");
            }

            notices.Add($"Skipped Biome source below a symbolic link or junction: {relative}");
        }

        if (targets.Count > 0 && policy.State != BiomePolicy.AdoptionState.Adopted)
        {
            if (!implicitRun) { policy.RequireAdopted("a Biome target selection"); }
            // An implicit whole-repository run without adoption keeps the C# behavior and reports the skipped Biome candidates.
            notices.Add($"Skipped {targets.Count} Biome candidate(s): Biome is not adopted at the repository root. Run `dotnet autoformat init --biome` to opt in.");
            targets.Clear();
        }

        // The consumer-excluded supported files in the requested scope are read-only context, so a Git-hidden mutation of one is still caught.
        if (targets.Count == 0) { return (null, selection.ExcludedInScope); }
        BiomePolicy.RequireNoNestedConfiguration(root, targets);
        BiomeTool tool = seams is null ? BiomeToolchain.Resolve(root) : seams.Resolve(root);
        var work = new BiomeWork(command, targets, tool, BiomeRules(command, targets), seams?.Runner);
        return (BiomePipeline.Prepare(root, work), selection.ExcludedInScope);
    }

    /// <summary>
    /// The shared lifecycle. One snapshot ledger, one checkpoint and one tracked baseline serve every language. The C# phase runs first, then the
    /// Razor layout, then Biome; each language's boundary is proven, and every guarded file is compared with its expected bytes, before the next
    /// phase starts. A failure leaves edits inspectable without rollback.
    /// </summary>
    internal static RewriteResult RunPrepared(ExecutionScope span, PreparedRun run)
    {
        ExecutionPlan plan = ExecutionPlan.For(run.Command);
        string root = run.Root;
        CSharpPreparation? cs = run.CSharpWork;
        BiomePreparation? bio = run.BiomeWork;
        RazorPreparation? rz = run.RazorWork;
        string[] csharpAbsolute = cs?.Eligible ?? [];
        string[] csharpRelative = cs is null ? [] : csharpAbsolute.Select(cs.Session.Relative).ToArray();
        string[] razorRelative = rz is null ? [] : rz.Eligible.Select(source => source.Relative).ToArray();
        string[] biomeRelative = bio is null ? [] : bio.Work.Targets.ToArray();
        // No eligible C# work means no C# phase and no C# rule claim, in every mode.
        IEnumerable<string> csharpRules = cs is not null ? plan.ReportedRuleIds : Array.Empty<string>();
        string[] selectedRules = csharpRules.Concat(bio?.Work.SelectedRules ?? []).ToArray();
        var notices = new List<string>(run.Notices);

        // The invocation-level selected-file total is the union of eligible sources, each counted once.
        string[] selectedPaths = csharpRelative.Concat(razorRelative).Concat(biomeRelative).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
        int selectedCount = selectedPaths.Length;
        span.AddCount("eligibleFiles", selectedCount);
        if (selectedCount == 0)
        {
            // Zero eligible sources: no checkpoint, no restore, no process, and no executed phase.
            return new RewriteResult(run.Command, 0, 0, 0, [], [], selectedRules, notices, []);
        }

        span.AddWorkload("selectedFiles", selectedCount);

        // Every guarded byte is read once, before the checkpoint inspection and before any write. Skipped and context files are guarded too.
        var ledger = new SourceLedger(root);
        using (ExecutionScope snapshot = span.Child("sourceSnapshot"))
        {
            if (cs is not null)
            {
                foreach (string path in csharpAbsolute) { ledger.Add(cs.Session.Relative(path), path, AutoformatGit.ReadSource(snapshot, path), SourceLedger.CSharpOwner); }
            }

            if (rz is not null)
            {
                foreach (RazorSource source in rz.Eligible) { ledger.Add(source.Relative, source.Full, source.Original, SourceLedger.RazorOwner); }
                foreach (RazorGuarded guarded in rz.Guarded) { ledger.Add(guarded.Relative, guarded.Full, guarded.Bytes, owner: null); }
            }

            foreach (string relative in biomeRelative)
            {
                string full = FullBiomePath(root, relative);
                ledger.Add(relative, full, AutoformatGit.ReadSource(snapshot, full), SourceLedger.BiomeOwner);
            }

            // Consumer-excluded files in the requested scope are never formatted, but a Git-hidden write to one is still caught: each existing regular
            // file outside reparse points is guarded as read-only context, whichever language executes. Excluded files are not owners and never reach a native process.
            foreach (string relative in run.ExcludedContext)
            {
                string full = FullBiomePath(root, relative);
                if (!File.Exists(full) || AutoformatGit.ReachesReparsePoint(root, full)) { continue; }
                ledger.Add(relative, full, AutoformatGit.ReadSource(snapshot, full), owner: null);
            }

            snapshot.Finish(ExecutionOutcome.Complete);
        }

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

        // Pre-mutation boundary: the checkpoint identity and every guarded and owned byte are proven before the first restore or language phase.
        // Each later phase is proven by the restore or boundary check that already precedes it, with no intervening work.
        VerifyPreMutation(span, root, ledger, head, index);

        if (cs is not null && !run.NoRestore && plan.RequiresEvaluatedProjects)
        {
            // Restore touches only the prepared C# roots, before any language executes; it never runs for a Razor-only or Biome-only selection.
            run.CSharp.Restore(span, cs, run.NoRestore);
            VerifyRestore(span, root, ledger, baseline, head, index);
        }

        var executed = new List<string>();
        if (cs is not null)
        {
            run.CSharp.Execute(span, cs, ledger.OriginalByFullPath(SourceLedger.CSharpOwner), notices);
            VerifyBoundary(span, root, ("C# formatting", "after the C# phases"), baseline, head, index, AllowedSet(csharpRelative));
            ledger.CompleteOwner(span, "C# formatting", SourceLedger.CSharpOwner);
            executed.AddRange(plan.PhaseNames);
        }

        if (rz is not null && rz.Eligible.Count > 0)
        {
            RazorWorkflow.Execute(span, rz);
            VerifyBoundary(span, root, ("Razor layout", "after the Razor layout phase"), baseline, head, index, AllowedSet(csharpRelative.Concat(razorRelative)));
            ledger.CompleteOwner(span, "Razor layout", SourceLedger.RazorOwner);
            executed.Add("razor-layout");
        }

        if (bio is not null)
        {
            BiomePipeline.Execute(span, root, bio, ledger.OriginalByRelative(SourceLedger.BiomeOwner), notices);
            VerifyBoundary(span, root, ("Biome", "after the Biome phase"), baseline, head, index, AllowedSet(csharpRelative.Concat(razorRelative).Concat(biomeRelative)));
            ledger.CompleteOwner(span, "Biome", SourceLedger.BiomeOwner);
            executed.Add(bio.Work.PhaseName);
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

            // Every guarded and owned byte is compared once more: owners with their final bytes, read-only files with their original bytes.
            ledger.VerifyBefore(finish, "Autoformat");
            string[] changed = ledger.All.Where(entry => entry.Owner is not null && !entry.Original.AsSpan().SequenceEqual(entry.Expected))
                .Select(entry => entry.Relative).Order(StringComparer.Ordinal).ToArray();
            finish.AddCount("changedFiles", changed.Length);
            finish.Finish(ExecutionOutcome.Complete);
            span.AddCount("changedFiles", changed.Length);
            return new RewriteResult(run.Command, selectedCount, changed.Length, Math.Max(0, selectedCount - changed.Length), selectedPaths, changed, selectedRules, notices, executed);
        }
    }

    /// <summary>
    /// Pre-mutation proof: the checkpoint HEAD and index are unchanged since they were captured, and every guarded and owned byte holds its expected
    /// value. A failure here is a preflight failure: no restore or formatting has begun, so no formatting was applied.
    /// </summary>
    private static void VerifyPreMutation(ExecutionScope parent, string root, SourceLedger ledger, string head, string index)
    {
        using ExecutionScope verify = parent.Child("preMutationVerify");
        if (head.Length > 0)
        {
            string currentHead = AutoformatGit.TryGit(verify, root, "rev-parse", "--verify", "HEAD").Trim();
            string currentIndex = AutoformatGit.Git(verify, root, "diff", "--cached", "--binary");
            if (currentHead != head || currentIndex != index)
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException("Git HEAD or the index changed before formatting began; no formatting was applied. Inspect the worktree and rerun.");
            }
        }

        ledger.VerifyBefore(verify, "Autoformat preflight");
        verify.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// Restore proof: the checkpoint is unchanged, every guarded and owned source keeps its exact expected bytes, and no tracked file outside the
    /// pre-restore baseline changed. A failure stops before any language executes.
    /// </summary>
    private static void VerifyRestore(ExecutionScope parent, string root, SourceLedger ledger, IReadOnlyDictionary<string, string> baseline, string head, string index)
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

        ledger.VerifyBefore(verify, "dotnet restore");
        string[] unexpected = AutoformatGit.UnexpectedChanges(baseline, AutoformatGit.TrackedChangeFingerprints(verify, root, head.Length > 0), new HashSet<string>(StringComparer.Ordinal));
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
    /// cumulative selection. A failure leaves the worktree inspectable; subsequent languages do not run.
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

    /// <summary>
    /// The paths a language may change. Membership uses Windows path semantics: an explicitly named source may differ in case from the
    /// tracked spelling that Git reports, and that is the same file.
    /// </summary>
    private static IReadOnlySet<string> AllowedSet(IEnumerable<string> relatives) => new HashSet<string>(relatives, StringComparer.OrdinalIgnoreCase);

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
