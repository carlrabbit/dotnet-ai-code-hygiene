using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DotNetAiWorkbench.ExecutionMetrics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DotNetAiWorkbench.Autoformat.Core;

public sealed record RewriteResult(string Command, int TargetCount, int ChangedCount, int UnchangedCount, IReadOnlyList<string> SelectedPaths, IReadOnlyList<string> ChangedPaths, IReadOnlyList<string> SelectedRuleIds, IReadOnlyList<string> Notices, IReadOnlyList<string>? Phases = null)
{
    /// <summary>The phases that actually executed for this run's selection (no native or SDK phase runs for a zero-target result).</summary>
    public IReadOnlyList<string> ExecutedPhases => Phases ?? [];
}

/// <summary>Runs the supported SDK formatter in repository-wide batches and reports its actual source changes.</summary>
public sealed class RewriteEngine
{
    public static IReadOnlyList<string> ApprovedDiagnostics => AutoformatPolicy.ApprovedDiagnostics;
    private readonly string root;
    private readonly bool requireCleanCheckpoint;
    private readonly Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)>? phaseRunner;
    private readonly Func<string, (int ExitCode, string Output)>? restoreRunner;
    private readonly ExecutionScope scope;

    /// <summary>
    /// Controlled seam: the worker count of bounded file-local computation. Null uses the processor count. Per instance, never global.
    /// </summary>
    internal int? ComputeWorkers { get; init; }

    /// <summary>
    /// Controlled seam: invoked at the start of each file-local computation with the phase name and absolute path. A throw here is a
    /// computation failure, so the test can prove the publication boundary without a mocked parser.
    /// </summary>
    internal Action<string, string>? ComputationFault { get; init; }

    public RewriteEngine(string? cwd = null, bool requireCleanCheckpoint = true)
    {
        root = RepositorySession.FindRoot(cwd);
        this.requireCleanCheckpoint = requireCleanCheckpoint;
        scope = ExecutionInvocation.Disabled.Root;
    }

    /// <summary>Command-scoped constructor: all spans and process observations attach under the given parent span.</summary>
    public RewriteEngine(string? cwd, ExecutionScope scope)
        : this(cwd, requireCleanCheckpoint: true, scope)
    {
    }

    /// <summary>Scoped constructor for callers that delegate here (for example the transitional Hygiene adapter).</summary>
    public RewriteEngine(string? cwd, bool requireCleanCheckpoint, ExecutionScope scope)
        : this(cwd, requireCleanCheckpoint)
    {
        ArgumentNullException.ThrowIfNull(scope);
        this.scope = scope;
    }

    /// <summary>Controlled seam: formatter phases are supplied by the caller. No restore runs unless a restore runner is also supplied.</summary>
    public RewriteEngine(string? cwd, Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)> phaseRunner)
        : this(cwd, phaseRunner, null)
    {
    }

    /// <summary>Controlled seam with an explicit restore runner, so restore ordering and failures are observable without a real SDK.</summary>
    public RewriteEngine(string? cwd, Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)> phaseRunner, Func<string, (int ExitCode, string Output)>? restoreRunner)
        : this(cwd, requireCleanCheckpoint: false)
    {
        this.phaseRunner = phaseRunner;
        this.restoreRunner = restoreRunner;
    }

    /// <summary>Controlled seam with a recording scope, so per-phase reads and writes can be asserted from the record.</summary>
    public RewriteEngine(string? cwd, Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)> phaseRunner, Func<string, (int ExitCode, string Output)>? restoreRunner, ExecutionScope scope)
        : this(cwd, phaseRunner, restoreRunner)
    {
        ArgumentNullException.ThrowIfNull(scope);
        this.scope = scope;
    }

    public string Root => root;

    /// <summary>The phase identifiers reported for a command (text, JSON and metrics share these names), from the derived plan.</summary>
    public static IReadOnlyList<string> PhasesFor(string command) => ExecutionPlan.For(command).PhaseNames;

    /// <summary>
    /// Standalone sequence, derived from the command's execution plan: targets and effective facts, effective policy validation of the
    /// selected eligible sources (mutating runs only), clean Git checkpoint, then the plan's phases in order. SDK phases run one process
    /// per batch after an explicit restore of each distinct root (unless noRestore); the final pass reads fresh post-SDK bytes once.
    /// </summary>
    public RewriteResult Rewrite(string command, string[] paths, bool noRestore = false) => Rewrite(command, paths, noRestore, null);

    /// <summary>
    /// The shared pipeline entry used by the coordinator. With a Biome work item, the Biome phase runs after the C# phases inside this
    /// single checkpoint, and the result unions both selections. Without one, behavior is the existing C#-only pipeline.
    /// </summary>
    internal RewriteResult Rewrite(string command, string[] paths, bool noRestore, BiomeWork? biome)
    {
        if (command is not ("format" or "normalize")) { throw new ArgumentException("Unknown rewrite command."); }
        using ExecutionScope rewriteSpan = scope.Child("rewrite." + command);
        // The span finishes explicitly: Complete only after the product result exists (including the zero-target return), Failed on any exception.
        try
        {
            RewriteResult result = RewriteWithinSpan(command, paths, noRestore, rewriteSpan, biome);
            rewriteSpan.Finish(ExecutionOutcome.Complete);
            return result;
        }
        catch (Exception)
        {
            rewriteSpan.Finish(ExecutionOutcome.Failed);
            throw;
        }
    }

    private RewriteResult RewriteWithinSpan(string command, string[] paths, bool noRestore, ExecutionScope rewriteSpan, BiomeWork? biome)
    {
        ExecutionPlan plan = ExecutionPlan.For(command);
        using var session = new RepositorySession(root, rewriteSpan);

        string[] targets;
        using (ExecutionScope discovery = rewriteSpan.Child("discovery"))
        {
            targets = session.ResolveTargets(paths);
            discovery.AddCount("targets", targets.Length);
            discovery.Finish(ExecutionOutcome.Complete);
        }
        Dictionary<string, (Project Project, Document Document)> assigned;
        using (ExecutionScope assignment = rewriteSpan.Child("assignment"))
        {
            assigned = session.AssignTargets(targets, paths);
            assignment.AddCount("assigned", assigned.Count);
            assignment.Finish(ExecutionOutcome.Complete);
        }
        string[] eligible = assigned.Keys.Order(StringComparer.Ordinal).ToArray();
        string[] selectedRules = plan.ReportedRuleIds.ToArray();

        if (requireCleanCheckpoint)
        {
            // Standalone mutation validates the managed effective policy of the selected eligible sources only, before any restore or write.
            using ExecutionScope policy = rewriteSpan.Child("policy.validate");
            AutoformatPolicy.ValidateSelectedMechanicalSettings(session, eligible);
            policy.Finish(ExecutionOutcome.Complete);
        }

        rewriteSpan.AddCount("eligibleFiles", eligible.Length);
        // Invocation-level selected-file total, owned here and added exactly once per rewrite.
        rewriteSpan.AddWorkload("selectedFiles", eligible.Length);
        if (eligible.Length == 0 && biome is null)
        {
            return new(command, 0, 0, 0, [], [], selectedRules, [], []);
        }

        // Biome preflight (selected sources, native size bound and batch planning) completes before the checkpoint and any write.
        if (biome is not null)
        {
            BiomePipeline.Preflight(root, biome);
        }

        // Each eligible file uses its owning project's effective parse options for every custom syntax operation.
        var parseOptions = eligible.ToDictionary(path => path, path => EffectiveParseOptions(assigned[path].Project), StringComparer.OrdinalIgnoreCase);
        var bytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using (ExecutionScope snapshot = rewriteSpan.Child("sourceSnapshot"))
        {
            foreach (string path in eligible)
            {
                bytes[path] = ReadSource(snapshot, path);
            }
            snapshot.Finish(ExecutionOutcome.Complete);
        }

        // Biome sources are snapshotted by repository-relative path, before the checkpoint inspection and any write.
        var biomeBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (biome is not null)
        {
            foreach (string relative in biome.Targets)
            {
                biomeBytes[relative] = ReadSource(rewriteSpan, FullBiomePath(relative));
            }
        }

        string head;
        string index;
        using (ExecutionScope checkpoint = rewriteSpan.Child("checkpoint"))
        {
            if (requireCleanCheckpoint)
            {
                string status = Git(checkpoint, root, "status", "--porcelain", "--untracked-files=all");
                if (status.Length > 0) { throw new ProductException("Mutating Autoformat runs require a clean Git worktree and index. Commit or explicitly restore intended changes, then rerun."); }
            }
            head = TryGit(checkpoint, root, "rev-parse", "--verify", "HEAD").Trim();
            if (requireCleanCheckpoint && head.Length == 0) { throw new ProductException("Mutating Autoformat runs require a known Git HEAD checkpoint."); }
            index = head.Length == 0 ? "" : Git(checkpoint, root, "diff", "--cached", "--binary");
            checkpoint.Finish(ExecutionOutcome.Complete);
        }

        // Project-backed work (batch planning, restore and SDK processes) happens only when the plan requires evaluated projects.
        IReadOnlyList<(string Workspace, string[] Files)> batches = [];
        if (plan.RequiresEvaluatedProjects)
        {
            using ExecutionScope planning = rewriteSpan.Child("batchPlan");
            batches = FindBatches(planning, session, assigned);
            planning.AddCount("batches", batches.Count);
            planning.AddCount("batchFilesTotal", batches.Sum(batch => (long)batch.Files.Length));
            planning.Finish(ExecutionOutcome.Complete);
        }

        if (!noRestore && plan.RequiresEvaluatedProjects)
        {
            IReadOnlyDictionary<string, string> trackedBeforeRestore;
            using (ExecutionScope baseline = rewriteSpan.Child("restoreBaseline"))
            {
                trackedBeforeRestore = TrackedChangeFingerprints(baseline, root, requiresCheckpoint: head.Length > 0);
                baseline.AddCount("trackedChangesBefore", trackedBeforeRestore.Count);
                baseline.Finish(ExecutionOutcome.Complete);
            }

            RestoreRoots(rewriteSpan, batches.Select(batch => batch.Workspace).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), head, index);
            VerifyRestoreLeftSourcesUnchanged(rewriteSpan, eligible, bytes, head, index);
            VerifyRestoreChangedNoUnexpectedTrackedFiles(rewriteSpan, trackedBeforeRestore, requiresCheckpoint: head.Length > 0);
        }

        string reportDirectory = Path.Combine(Path.GetTempPath(), "autoformat-dotnet-format-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reportDirectory);
        int batchIndex = 0;
        var notices = new List<string>();
        var retainedCommentIndentation = new Dictionary<string, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!plan.Has(PhaseKind.CsharpCanonicalization))
            {
                // Without a canonicalization phase, retained comments are captured from the original snapshot before any SDK phase.
                CaptureRetained(rewriteSpan, eligible, bytes, parseOptions, retainedCommentIndentation);
            }

            foreach (PlannedPhase phase in plan.Phases)
            {
                switch (phase.Kind)
                {
                    case PhaseKind.CsharpCanonicalization:
                        RunCanonicalization(rewriteSpan, session, eligible, bytes, parseOptions, retainedCommentIndentation, notices);
                        break;
                    case PhaseKind.SdkCombined:
                    case PhaseKind.SdkWhitespace:
                        // One SDK formatter process per batch: normalize's combined root invocation, or format's whitespace subcommand.
                        foreach ((string workspace, string[] files) in batches)
                        {
                            string phaseReport = CreatePhaseReportDirectory(reportDirectory, phase.Name, batchIndex++);
                            (int exit, string output) = RunPhase(rewriteSpan, workspace, phase, files, noRestore: true, phaseReport);
                            if (exit != 0) { throw Failure(phase.Name, exit, output, eligible, bytes); }
                        }
                        break;
                    case PhaseKind.FinalCsharpLayout:
                        // Executed by the final pass below, which reads the fresh post-SDK bytes once.
                        break;
                }
            }

            RunFinalPass(rewriteSpan, session, plan, eligible, parseOptions, retainedCommentIndentation, notices);

            if (biome is not null)
            {
                // The Biome phase runs after the C# phases inside the same checkpoint, then proves no tracked file outside the union changed.
                BiomePipeline.RunBatches(rewriteSpan, root, biome, biomeBytes);
                VerifyBiomeTrackedChanges(rewriteSpan, eligible, biome.Targets, head);
            }

            using (ExecutionScope finish = rewriteSpan.Child("finalize"))
            {
                string[] changedPaths = eligible.Where(path => !bytes[path].AsSpan().SequenceEqual(ReadSource(finish, path)))
                        .Select(session.Relative)
                        .Concat(biome is null ? Enumerable.Empty<string>() : biome.Targets.Where(relative => !biomeBytes[relative].AsSpan().SequenceEqual(ReadSource(finish, FullBiomePath(relative)))))
                        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                string afterHead = head.Length == 0 ? "" : Git(finish, root, "rev-parse", "--verify", "HEAD").Trim();
                string afterIndex = head.Length == 0 ? "" : Git(finish, root, "diff", "--cached", "--binary");
                if (head.Length > 0 && (afterHead != head || afterIndex != index))
                {
                    throw new ProductException("Git HEAD or index changed during formatting. The run is incomplete; inspect the worktree and preserve the current edits before recovery.");
                }
                int changedCount = changedPaths.Length;
                int targetCount = eligible.Length + (biome?.Targets.Count ?? 0);
                finish.AddCount("changedFiles", changedCount);
                finish.Finish(ExecutionOutcome.Complete);
                rewriteSpan.AddCount("changedFiles", changedCount);
                string[] selectedPaths = biome is null
                    ? eligible.Select(session.Relative).ToArray()
                    : eligible.Select(session.Relative).Concat(biome.Targets).Order(StringComparer.Ordinal).ToArray();
                IEnumerable<string> csharpPhases = eligible.Length > 0 ? plan.PhaseNames : Enumerable.Empty<string>();
                string[] executedPhases = csharpPhases.Concat(biome is null ? Enumerable.Empty<string>() : new[] { biome.PhaseName }).ToArray();
                string[] ruleIds = biome is null ? selectedRules : selectedRules.Concat(biome.SelectedRules).ToArray();
                return new(command, targetCount, changedCount, Math.Max(0, targetCount - changedCount), selectedPaths, changedPaths, ruleIds, notices, executedPhases);
            }
        }
        finally
        {
            try { Directory.Delete(reportDirectory, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Retained-comment capture for a command without a canonicalization phase (one parse per file, computed in parallel).</summary>
    private void CaptureRetained(ExecutionScope parent, string[] eligible, Dictionary<string, byte[]> bytes, Dictionary<string, CSharpParseOptions> parseOptions,
        Dictionary<string, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>> retained)
    {
        using ExecutionScope capture = parent.Child("retainedCapture");
        var captured = new IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>[eligible.Length];
        ComputeInParallel(eligible.Length, i =>
        {
            ComputationFault?.Invoke("retained-capture", eligible[i]);
            (string text, _, _) = Decode(bytes[eligible[i]]);
            captured[i] = CSharpCanonicalizer.CaptureRetainedCommentIndentation(text, parseOptions[eligible[i]]);
        });
        for (int i = 0; i < eligible.Length; i++)
        {
            retained[eligible[i]] = captured[i];
        }

        capture.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// Phase csharp-canonicalization: per-file computation is parallel and owns its syntax snapshot; the results are published
    /// in path order on the coordinator after every computation completed.
    /// </summary>
    private void RunCanonicalization(ExecutionScope parent, RepositorySession session, string[] eligible, Dictionary<string, byte[]> bytes,
        Dictionary<string, CSharpParseOptions> parseOptions, Dictionary<string, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>> retained, List<string> notices)
    {
        using ExecutionScope modernize = parent.Child("modernize");
        var modernized = new ModernizedFile[eligible.Length];
        ComputeInParallel(eligible.Length, i =>
        {
            ComputationFault?.Invoke("csharp-canonicalization", eligible[i]);
            // The original snapshot is the only source of the pre-mutation bytes; no reread is needed.
            modernized[i] = Modernize(bytes[eligible[i]], parseOptions[eligible[i]]);
        });
        for (int i = 0; i < eligible.Length; i++)
        {
            string path = eligible[i];
            ModernizedFile result = modernized[i];
            retained[path] = result.Retained;
            notices.AddRange(result.Notices.Select(message => session.Relative(path) + ": " + message));
            if (!string.Equals(result.Source, result.Text, StringComparison.Ordinal))
            {
                WriteSource(modernize, path, result.Encode());
            }
        }

        modernize.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// The final pass: fresh post-SDK bytes are read in order; the readability layout (when the plan has that phase) and retained-comment
    /// restoration are computed in parallel from each file's own snapshot; the results are published in path order.
    /// </summary>
    private void RunFinalPass(ExecutionScope parent, RepositorySession session, ExecutionPlan plan, string[] eligible, Dictionary<string, CSharpParseOptions> parseOptions,
        Dictionary<string, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>> retained, List<string> notices)
    {
        using ExecutionScope final = parent.Child("finalPass");
        bool layout = plan.Has(PhaseKind.FinalCsharpLayout);
        var current = new byte[eligible.Length][];
        for (int i = 0; i < eligible.Length; i++)
        {
            current[i] = ReadSource(final, eligible[i]);
        }

        var finalized = new FinalizedFile[eligible.Length];
        ComputeInParallel(eligible.Length, i =>
        {
            string path = eligible[i];
            ComputationFault?.Invoke("final-csharp-layout", path);
            finalized[i] = FinalizeFile(layout, current[i], retained[path], parseOptions[path]);
        });
        for (int i = 0; i < eligible.Length; i++)
        {
            string path = eligible[i];
            FinalizedFile result = finalized[i];
            if (result.LongLineNotice is not null)
            {
                notices.Add(session.Relative(path) + ": " + result.LongLineNotice);
            }

            if (!string.Equals(result.Source, result.Text, StringComparison.Ordinal))
            {
                WriteSource(final, path, result.Encode());
            }
        }

        final.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>The owning project's effective C# parse options (language version, preprocessor symbols, documentation mode).</summary>
    private static CSharpParseOptions EffectiveParseOptions(Project project) =>
        project.ParseOptions as CSharpParseOptions ?? new CSharpParseOptions(LanguageVersion.Default);

    /// <summary>Decodes source bytes; the detected encoding and BOM presence are kept so the same bytes can be re-encoded.</summary>
    private static (string Text, System.Text.Encoding Encoding, bool HadBom) Decode(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content), detectEncodingFromByteOrderMarks: true);
        string text = reader.ReadToEnd();
        System.Text.Encoding encoding = reader.CurrentEncoding;
        bool hadBom = encoding.GetPreamble().Length > 0 && content.AsSpan().StartsWith(encoding.GetPreamble());
        return (text, encoding, hadBom);
    }

    /// <summary>Encodes text with the original encoding and, when the original had one, its byte order mark.</summary>
    private static byte[] Encode(string text, System.Text.Encoding encoding, bool hadBom)
    {
        byte[] body = encoding.GetBytes(text);
        return hadBom ? encoding.GetPreamble().Concat(body).ToArray() : body;
    }

    /// <summary>The line ending a file's layout uses: CRLF when the source contains one, otherwise LF.</summary>
    private static string LayoutNewline(string source) => source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>
    /// Phase csharp-canonicalization for one file: one parse shared by retained-comment capture and modernization. Pure; it never
    /// writes and never touches shared metrics.
    /// </summary>
    private static ModernizedFile Modernize(byte[] sourceBytes, CSharpParseOptions options)
    {
        (string source, System.Text.Encoding encoding, bool hadBom) = Decode(sourceBytes);
        var tree = CSharpSyntaxTree.ParseText(source, options);
        var root = tree.GetRoot();
        IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> retained = CSharpCanonicalizer.CaptureRetainedCommentIndentation(source, root);
        string text = CSharpCanonicalizer.ModernizeRoot(root, options, out IReadOnlyList<string> notices);
        return new ModernizedFile(source, text, retained, notices, encoding, hadBom);
    }

    /// <summary>
    /// The final pass for one file. The post-SDK bytes are parsed once; the layout (when planned) yields a laid-out syntax root, and
    /// retained-comment restoration works on that same root, reparsing only when one of its edits actually changed the text.
    /// Unchanged snapshots and format's no-retain case are not reparsed. Pure.
    /// </summary>
    private static FinalizedFile FinalizeFile(bool layout, byte[] sourceBytes, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> retained, CSharpParseOptions options)
    {
        (string source, System.Text.Encoding encoding, bool hadBom) = Decode(sourceBytes);
        string text = source;
        if (layout || retained.Count > 0)
        {
            SyntaxNode root = CSharpSyntaxTree.ParseText(source, options).GetRoot();
            if (layout)
            {
                // Phase final-csharp-layout: the single custom readability layout, after the combined SDK phase.
                root = CSharpCanonicalizer.LayoutTree(root, LayoutNewline(source));
            }

            root = CSharpCanonicalizer.RestoreRetainedCommentIndentation(root, retained, options);
            text = root.ToFullString();
        }

        string? longLine = layout ? CSharpCanonicalizer.RemainingLongLineNotice(text) : null;
        return new FinalizedFile(source, text, encoding, hadBom, longLine);
    }

    /// <summary>
    /// Runs a computation for each index with the bounded worker count (the processor count unless a test seam sets it). Each computation
    /// writes only its own slot. Every computation completes; if any failed, the lowest-index failure is rethrown before the caller
    /// publishes anything for the phase.
    /// </summary>
    private void ComputeInParallel(int count, Action<int> compute)
    {
        var failures = new ExceptionDispatchInfo?[count];
        int workers = Math.Max(1, ComputeWorkers ?? Environment.ProcessorCount);
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = workers }, index =>
        {
            try
            {
                compute(index);
            }
            catch (Exception error)
            {
                failures[index] = ExceptionDispatchInfo.Capture(error);
            }
        });

        foreach (ExceptionDispatchInfo? failure in failures)
        {
            failure?.Throw();
        }
    }

    /// <summary>
    /// Confirms restore only touched generated restore state: HEAD, the cached index and every selected source file still
    /// match the pre-restore checkpoint. A mismatch stops before any formatter runs, so a stale snapshot never overwrites it.
    /// </summary>
    private void VerifyRestoreLeftSourcesUnchanged(ExecutionScope parent, string[] eligible, Dictionary<string, byte[]> bytes, string head, string index)
    {
        using ExecutionScope verify = parent.Child("restoreVerify");
        if (head.Length > 0)
        {
            string currentHead = TryGit(verify, root, "rev-parse", "--verify", "HEAD").Trim();
            string currentIndex = head.Length == 0 ? "" : Git(verify, root, "diff", "--cached", "--binary");
            if (currentHead != head || currentIndex != index)
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException("dotnet restore changed Git HEAD or the index; no formatting was applied. Inspect the worktree and rerun.");
            }
        }

        foreach (string path in eligible)
        {
            byte[] current = File.ReadAllBytes(path);
            if (!current.AsSpan().SequenceEqual(bytes[path]))
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException($"dotnet restore changed source file '{Path.GetRelativePath(root, path).Replace('\\', '/')}'; no formatting was applied and the worktree is left for inspection.");
            }
        }

        verify.AddCount("sourcesVerified", eligible.Length);
        verify.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// Compares every tracked path that is modified or deleted (including .editorconfig, project files and unselected
    /// sources) with its pre-restore fingerprint. Pre-existing authorized edits match their own fingerprint and pass;
    /// any new change, changed content or reverted edit stops the run before a formatter is invoked and leaves the
    /// worktree in place for inspection. Untracked, ignored restore output is not a tracked change and is ignored here.
    /// </summary>
    private void VerifyRestoreChangedNoUnexpectedTrackedFiles(ExecutionScope parent, IReadOnlyDictionary<string, string> before, bool requiresCheckpoint)
    {
        using ExecutionScope verify = parent.Child("restoreTrackedVerify");
        IReadOnlyDictionary<string, string> after = TrackedChangeFingerprints(verify, root, requiresCheckpoint);
        string[] unexpected = after
            .Where(entry => !before.TryGetValue(entry.Key, out string? previous) || previous != entry.Value)
            .Select(entry => entry.Key)
            .Concat(before.Keys.Where(key => !after.ContainsKey(key)))
            .Order(StringComparer.Ordinal)
            .ToArray();
        verify.AddCount("trackedChangesAfter", after.Count);
        if (unexpected.Length > 0)
        {
            verify.Finish(ExecutionOutcome.Failed);
            string list = string.Join(", ", unexpected.Take(10).Select(path => "'" + path + "'"));
            throw new ProductException($"dotnet restore changed tracked files ({list}{(unexpected.Length > 10 ? ", and more" : "")}); no formatting was applied and the worktree is left for inspection.");
        }

        verify.Finish(ExecutionOutcome.Complete);
    }

    private string FullBiomePath(string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>After the Biome phase, no tracked path outside the union of the C# and Biome selections may have changed.</summary>
    private void VerifyBiomeTrackedChanges(ExecutionScope parent, string[] eligible, IReadOnlyList<string> biomeTargets, string head)
    {
        using ExecutionScope verify = parent.Child("biomeTrackedVerify");
        var selected = eligible.Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).Concat(biomeTargets).ToHashSet(StringComparer.Ordinal);
        string[] unexpected = TrackedChangeFingerprints(verify, root, requiresCheckpoint: head.Length > 0).Keys
            .Where(path => !selected.Contains(path)).Order(StringComparer.Ordinal).ToArray();
        if (unexpected.Length > 0)
        {
            verify.Finish(ExecutionOutcome.Failed);
            string list = string.Join(", ", unexpected.Take(10).Select(path => "'" + path + "'"));
            throw new ProductException($"Biome changed tracked files outside the selected set ({list}{(unexpected.Length > 10 ? ", and more" : "")}); formatting is incomplete and the worktree is left for inspection.");
        }

        verify.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// Fingerprints every modified or deleted tracked path (content hash, or a deletion marker), relative to the root.
    /// When the repository has an established checkpoint, a failed Git inspection throws: a failure is never read as an
    /// empty change list. Controlled fixtures without a checkpoint have no tracked state to compare, so they are empty.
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

    /// <summary>Restores each distinct root once, sequentially, before any custom or SDK mutation. Failure stops the run.</summary>
    private void RestoreRoots(ExecutionScope parent, string[] roots, string head, string index)
    {
        if (roots.Length == 0) { return; }
        using ExecutionScope restore = parent.Child("restore");
        restore.AddCount("restoreRoots", roots.Length);
        // Production runs (no injected phase runner) restore for real; the controlled seam records roots without restoring
        // unless the caller supplies a restore runner.
        Func<string, (int ExitCode, string Output)>? run = restoreRunner ?? (phaseRunner is null ? workspace => RestoreProcess(restore, workspace) : null);
        if (run is null)
        {
            restore.Finish(ExecutionOutcome.Complete);
            return;
        }

        foreach (string workspace in roots)
        {
            (int exit, string output) = run(workspace);
            if (exit != 0)
            {
                restore.Finish(ExecutionOutcome.Failed, exit);
                throw new ProductException($"dotnet restore failed for '{Path.GetRelativePath(root, workspace).Replace('\\', '/')}' with exit code {exit}; no formatting was applied. {output.Trim()}");
            }
        }

        restore.Finish(ExecutionOutcome.Complete);
    }

    private static byte[] ReadSource(ExecutionScope span, string path)
    {
        byte[] content = File.ReadAllBytes(path);
        span.AddCount("fileReads", 1);
        span.AddCount("sourceBytesRead", content.Length);
        return content;
    }

    private static void WriteSource(ExecutionScope span, string path, byte[] content)
    {
        File.WriteAllBytes(path, content);
        span.AddCount("fileWrites", 1);
        span.AddCount("bytesWritten", content.Length);
    }

    private static string CreatePhaseReportDirectory(string root, string phase, int index)
    {
        string directory = Path.Combine(root, $"{index:D3}-{phase}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private ProductException Failure(string phase, int exitCode, string output, string[] eligible, IReadOnlyDictionary<string, byte[]> original)
    {
        string[] partial = eligible.Where(path => File.Exists(path) && !original[path].AsSpan().SequenceEqual(File.ReadAllBytes(path)))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).ToArray();
        return new ProductException($"dotnet format {phase} failed with exit code {exitCode}; formatting is incomplete and edits remain inspectable. Inspect/recover these paths explicitly: {string.Join(", ", partial)}. {output.Trim()}");
    }

    private (int ExitCode, string Output) RunPhase(ExecutionScope parent, string workspace, PlannedPhase phase, string[] files, bool noRestore, string reportDirectory)
    {
        string[] diagnostics = phase.Diagnostics.ToArray();
        // Metric names are ASCII letters, digits, '.' and '_'; phase identifiers use hyphens only in user-facing reports.
        string metricPhase = phase.Name.Replace('-', '_');
        using ExecutionScope phaseSpan = parent.Child("format." + metricPhase);
        phaseSpan.AddCount("batchFiles", files.Length);
        phaseSpan.AddCount("diagnosticIds", diagnostics.Length);
        if (phaseRunner is not null)
        {
            (int exit, string text) = phaseRunner(workspace, phase.Name, files, diagnostics, noRestore, reportDirectory);
            phaseSpan.Finish(exit == 0 ? ExecutionOutcome.Complete : ExecutionOutcome.Failed, exit);
            return (exit, text);
        }

        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add("format");
        start.ArgumentList.Add(workspace);
        // Format is whitespace only, through the SDK whitespace subcommand. Normalize uses the root command without a subcommand:
        // the SDK runs its whitespace formatting and then only the allowlisted style diagnostics in one invocation.
        if (phase.Kind == PhaseKind.SdkWhitespace) { start.ArgumentList.Add("whitespace"); }
        if (noRestore) { start.ArgumentList.Add("--no-restore"); }
        if (diagnostics.Length > 0)
        {
            start.ArgumentList.Add("--diagnostics");
            foreach (string diagnostic in diagnostics) { start.ArgumentList.Add(diagnostic); }
            // Severity info admits the allowlisted diagnostics at their policy severity; the managed severities remain fixed.
            start.ArgumentList.Add("--severity");
            start.ArgumentList.Add("info");
        }
        foreach (string file in files)
        {
            start.ArgumentList.Add("--include");
            start.ArgumentList.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
        }
        start.ArgumentList.Add("--report");
        start.ArgumentList.Add(reportDirectory);
        try
        {
            ObservedProcessResult result = ObservedProcess.Run(phaseSpan, "dotnet.format." + metricPhase, start);
            phaseSpan.Finish(result.ExitCode == 0 ? ExecutionOutcome.Complete : ExecutionOutcome.Failed, result.ExitCode);
            return (result.ExitCode, result.StandardOutput + Environment.NewLine + result.StandardError);
        }
        catch (Win32Exception error) { throw new EnvironmentException("The .NET SDK dotnet format command is unavailable: " + error.Message); }
    }

    /// <summary>
    /// Greedy batch plan: each root solution covers the most still-unassigned owning projects (ordinal path tie-break);
    /// remaining owners become project batches. Every allocated file appears in exactly one batch.
    /// </summary>
    private IReadOnlyList<(string Workspace, string[] Files)> FindBatches(ExecutionScope parent, RepositorySession session, Dictionary<string, (Project Project, Document Document)> assigned)
    {
        var ownerOf = assigned.ToDictionary(pair => pair.Key, pair => pair.Value.Project.FilePath!, StringComparer.OrdinalIgnoreCase);
        var remaining = new HashSet<string>(ownerOf.Values, StringComparer.OrdinalIgnoreCase);

        // Each root solution is probed exactly once; a failed probe is recorded and skipped, never silently covering files.
        var solutionMembers = new SortedDictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string solution in Directory.EnumerateFiles(root, "*.sln*", SearchOption.TopDirectoryOnly).Where(path => Path.GetExtension(path) is ".sln" or ".slnx").Order(StringComparer.Ordinal))
        {
            (int exit, string output) = RunSimple(parent, "sln", solution, "list");
            if (exit != 0)
            {
                parent.AddCount("solutionProbeFailures", 1);
                continue;
            }

            solutionMembers[solution] = output.Split(new[] { (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .Select(line => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(solution)!, line.Trim())))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        var batches = new List<(string Workspace, string[] Files)>();
        var allocated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (remaining.Count > 0)
        {
            string? bestSolution = null;
            int bestCover = 0;
            foreach ((string solution, HashSet<string> members) in solutionMembers)
            {
                int cover = remaining.Count(members.Contains);
                if (cover > bestCover)
                {
                    bestCover = cover;
                    bestSolution = solution;
                }
            }

            if (bestSolution is null) { break; }

            HashSet<string> covered = remaining.Where(solutionMembers[bestSolution].Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string[] files = ownerOf.Where(pair => covered.Contains(pair.Value) && allocated.Add(pair.Key)).Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
            batches.Add((bestSolution, files));
            remaining.ExceptWith(covered);
            solutionMembers.Remove(bestSolution);
        }

        foreach (string project in remaining.Order(StringComparer.Ordinal))
        {
            string[] files = ownerOf.Where(pair => string.Equals(pair.Value, project, StringComparison.OrdinalIgnoreCase) && allocated.Add(pair.Key))
                .Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray();
            if (files.Length > 0) { batches.Add((project, files)); }
        }

        return batches;
    }

    private (int ExitCode, string Output) RestoreProcess(ExecutionScope parent, string workspace)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add("restore");
        start.ArgumentList.Add(workspace);
        ObservedProcessResult result = ObservedProcess.Run(parent, "dotnet.restore", start);
        return (result.ExitCode, result.StandardOutput + result.StandardError);
    }

    private (int ExitCode, string Output) RunSimple(ExecutionScope parent, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        // Labels are fixed metric identifiers: never the final argument, which is a repository path.
        ObservedProcessResult result = ObservedProcess.Run(parent, "dotnet." + arguments[0].Replace('-', '_'), start);
        return (result.ExitCode, result.StandardOutput + result.StandardError);
    }

    private static string Git(ExecutionScope parent, string workingDirectory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        // Metric identifiers allow letters, digits, '.' and '_' only: git subcommands such as rev-parse map '-' to '_'.
        ObservedProcessResult result = ObservedProcess.Run(parent, "git." + arguments[0].Replace('-', '_'), start);
        if (result.ExitCode != 0) { throw new EnvironmentException("Git checkpoint inspection failed: " + result.StandardError.Trim()); }
        return result.StandardOutput;
    }

    private static string TryGit(ExecutionScope parent, string workingDirectory, params string[] arguments)
    {
        try { return Git(parent, workingDirectory, arguments); }
        catch (EnvironmentException) { return ""; }
    }

    /// <summary>A modernized file: the original decoded text, the modernized text, retained annotations and notices.</summary>
    private sealed record ModernizedFile(string Source, string Text, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> Retained, IReadOnlyList<string> Notices, System.Text.Encoding Encoding, bool HadBom)
    {
        /// <summary>The bytes to publish for <see cref="Text"/>, in the original encoding.</summary>
        public byte[] Encode() => RewriteEngine.Encode(Text, Encoding, HadBom);
    }

    /// <summary>A finalized file: the post-SDK text, the final text, its encoding and the remaining long-line notice.</summary>
    private sealed record FinalizedFile(string Source, string Text, System.Text.Encoding Encoding, bool HadBom, string? LongLineNotice)
    {
        /// <summary>The bytes to publish for <see cref="Text"/>, in the original encoding.</summary>
        public byte[] Encode() => RewriteEngine.Encode(Text, Encoding, HadBom);
    }
}
