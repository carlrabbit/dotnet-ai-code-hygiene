using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DotNetAiWorkbench.ExecutionMetrics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>Controlled seams for the C# pipeline. Production passes null; tests use them to observe or replace SDK and restore processes.</summary>
internal sealed record CSharpSeams(
    Func<string, string, string[], string[], bool, (int ExitCode, string Output)>? PhaseRunner,
    Func<string, (int ExitCode, string Output)>? RestoreRunner,
    int? ComputeWorkers = null,
    Action<string, string>? ComputationFault = null);

/// <summary>
/// The prepared C# work of one run: the session that owns the document index, the eligible sources with their effective parse options and
/// the planned SDK batches. Preparation performs no source writes; the session is owned and disposed by the caller.
/// </summary>
internal sealed record CSharpPreparation(RepositorySession Session, ExecutionPlan Plan, string[] Eligible, IReadOnlyDictionary<string, CSharpParseOptions> ParseOptions,
    IReadOnlyList<(string Workspace, string[] Files)> Batches);

/// <summary>
/// The concrete C# pipeline: target preparation, the SDK restore and batch processes, the custom canonicalization, the combined and
/// whitespace SDK phases, and the final readability pass. It never reads the Biome work and never owns the Git checkpoint.
/// </summary>
internal sealed class CSharpPipeline
{
    private readonly string root;
    private readonly CSharpSeams seams;

    public CSharpPipeline(string root, CSharpSeams? seams)
    {
        this.root = root;
        this.seams = seams ?? new CSharpSeams(null, null);
    }

    /// <summary>Discovery: the C# targets selected by the inputs (no inputs selects the whole repository). No project is evaluated here.</summary>
    public string[] Discover(ExecutionScope parent, RepositorySession session, string[] inputs)
    {
        using ExecutionScope discovery = parent.Child("discovery");
        string[] targets = session.ResolveTargets(inputs);
        discovery.AddCount("targets", targets.Length);
        discovery.Finish(ExecutionOutcome.Complete);
        return targets;
    }

    /// <summary>
    /// Assignment and preparation: each target gets one effective owner (this evaluates the projects it needs), the targeted compatibility preflight
    /// runs for normalize before any write, and the SDK batch plan is computed. Targets with no owner are not eligible and claim no work. The
    /// preflight is the same for standalone and Hygiene delegation, with or without a clean checkpoint; format never runs it.
    /// </summary>
    public CSharpPreparation Prepare(ExecutionScope parent, RepositorySession session, ExecutionPlan plan, string[] targets, string[] inputs)
    {
        Dictionary<string, (Project Project, Document Document)> assigned;
        using (ExecutionScope assignment = parent.Child("assignment"))
        {
            assigned = session.AssignTargets(targets, inputs);
            assignment.AddCount("assigned", assigned.Count);
            assignment.Finish(ExecutionOutcome.Complete);
        }

        string[] eligible = assigned.Keys.Order(StringComparer.Ordinal).ToArray();
        if (eligible.Length > 0 && plan.Has(PhaseKind.CsharpCanonicalization))
        {
            // Pre-mutation: a recognized incompatible effective preference fails before restore or any language write.
            RequireCompatiblePreferences(parent, session, assigned, eligible);
        }

        // Each eligible file uses its owning project's effective parse options for every custom syntax operation.
        var parseOptions = eligible.ToDictionary(path => path, path => EffectiveParseOptions(assigned[path].Project), StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<(string Workspace, string[] Files)> batches = [];
        if (eligible.Length > 0 && plan.RequiresEvaluatedProjects)
        {
            using ExecutionScope planning = parent.Child("batchPlan");
            batches = FindBatches(planning, session, assigned);
            planning.AddCount("batches", batches.Count);
            planning.AddCount("batchFilesTotal", batches.Sum(batch => (long)batch.Files.Length));
            planning.Finish(ExecutionOutcome.Complete);
        }

        return new CSharpPreparation(session, plan, eligible, parseOptions, batches);
    }

    /// <summary>
    /// The targeted compatibility preflight: the native effective analyzer options of each eligible document (from its owning project, through the
    /// public Roslyn provider, with no compilation and no extra project acquisition) are checked against the protected-preference inventory. A
    /// recognized conflict throws one actionable error; an absent or unset preference is accepted, and an option that cannot be acquired fails.
    /// </summary>
    private static void RequireCompatiblePreferences(ExecutionScope parent, RepositorySession session, Dictionary<string, (Project Project, Document Document)> assigned, string[] eligible)
    {
        using ExecutionScope check = parent.Child("preferenceCompatibility", measureResources: false);
        var sources = new List<(string Path, AnalyzerConfigOptions Options)>(eligible.Length);
        foreach (string path in eligible)
        {
            (Project project, Document document) = assigned[path];
            SyntaxTree? tree = document.GetSyntaxTreeAsync().GetAwaiter().GetResult();
            if (tree is null)
            {
                check.Finish(ExecutionOutcome.Failed);
                throw new ProductException($"Unable to read the effective C# preferences of '{session.Relative(path)}'; no changes were made.");
            }

            sources.Add((session.Relative(path), project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GetOptions(tree)));
        }

        string? message = CSharpCompatibility.Message(CSharpCompatibility.Find(sources));
        check.AddCount("sources", sources.Count);
        if (message is not null)
        {
            check.Finish(ExecutionOutcome.Failed);
            throw new ProductException(message);
        }

        check.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>Restores each distinct prepared workspace root once, before any custom or SDK mutation (unless noRestore or the plan needs no projects).</summary>
    public void Restore(ExecutionScope parent, CSharpPreparation prep, bool noRestore)
    {
        if (noRestore || !prep.Plan.RequiresEvaluatedProjects) { return; }
        string[] roots = prep.Batches.Select(batch => batch.Workspace).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (roots.Length == 0) { return; }
        using ExecutionScope restore = parent.Child("restore");
        restore.AddCount("restoreRoots", roots.Length);
        // Production runs (no injected phase runner) restore for real; the controlled seam records roots without restoring
        // unless the caller supplies a restore runner.
        Func<string, (int ExitCode, string Output)>? run = seams.RestoreRunner ?? (seams.PhaseRunner is null ? workspace => RestoreProcess(restore, workspace) : null);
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

    /// <summary>
    /// Executes the plan's C# phases in order against the original snapshot bytes, then the final pass. SDK phases run one process per batch.
    /// Each phase's failure stops the run; partial edits stay inspectable. Phase names of the executed plan are the plan's own.
    /// </summary>
    public void Execute(ExecutionScope parent, CSharpPreparation prep, IReadOnlyDictionary<string, byte[]> bytes, List<string> notices)
    {
        var parseOptions = prep.ParseOptions;
        var retainedCommentIndentation = new Dictionary<string, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>>(StringComparer.OrdinalIgnoreCase);
        if (!prep.Plan.Has(PhaseKind.CsharpCanonicalization))
        {
            // Without a canonicalization phase, retained comments are captured from the original snapshot before any SDK phase.
            CaptureRetained(parent, prep.Eligible, bytes, parseOptions, retainedCommentIndentation);
        }

        foreach (PlannedPhase phase in prep.Plan.Phases)
        {
            switch (phase.Kind)
            {
                case PhaseKind.CsharpCanonicalization:
                    RunCanonicalization(parent, prep.Session, prep.Eligible, bytes, parseOptions, retainedCommentIndentation, notices);
                    break;
                case PhaseKind.SdkCombined:
                case PhaseKind.SdkWhitespace:
                    // One SDK formatter process per batch: normalize's combined root invocation, or format's whitespace subcommand.
                    foreach ((string workspace, string[] files) in prep.Batches)
                    {
                        (int exit, string output) = RunPhase(parent, workspace, phase, files, noRestore: true);
                        if (exit != 0) { throw Failure(phase.Name, exit, output, prep.Eligible, bytes); }
                    }
                    break;
                case PhaseKind.FinalCsharpLayout:
                    // Executed by the final pass below, which reads the fresh post-SDK bytes once.
                    break;
            }
        }

        RunFinalPass(parent, prep.Session, prep.Plan, prep.Eligible, parseOptions, retainedCommentIndentation, notices);
    }

    /// <summary>Retained-comment capture for a command without a canonicalization phase (one parse per file, computed in parallel).</summary>
    private void CaptureRetained(ExecutionScope parent, string[] eligible, IReadOnlyDictionary<string, byte[]> bytes, IReadOnlyDictionary<string, CSharpParseOptions> parseOptions,
        Dictionary<string, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>> retained)
    {
        using ExecutionScope capture = parent.Child("retainedCapture");
        var captured = new IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>[eligible.Length];
        ComputeInParallel(eligible.Length, i =>
        {
            seams.ComputationFault?.Invoke("retained-capture", eligible[i]);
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
    private void RunCanonicalization(ExecutionScope parent, RepositorySession session, string[] eligible, IReadOnlyDictionary<string, byte[]> bytes,
        IReadOnlyDictionary<string, CSharpParseOptions> parseOptions, Dictionary<string, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>> retained, List<string> notices)
    {
        using ExecutionScope modernize = parent.Child("modernize");
        var modernized = new ModernizedFile[eligible.Length];
        ComputeInParallel(eligible.Length, i =>
        {
            seams.ComputationFault?.Invoke("csharp-canonicalization", eligible[i]);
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
                AutoformatGit.WriteSource(modernize, path, result.Encode());
            }
        }

        modernize.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// The final pass: fresh post-SDK bytes are read in order; the readability layout (when the plan has that phase) and retained-comment
    /// restoration are computed in parallel from each file's own snapshot; the results are published in path order.
    /// </summary>
    private void RunFinalPass(ExecutionScope parent, RepositorySession session, ExecutionPlan plan, string[] eligible, IReadOnlyDictionary<string, CSharpParseOptions> parseOptions,
        Dictionary<string, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation>> retained, List<string> notices)
    {
        using ExecutionScope final = parent.Child("finalPass");
        bool layout = plan.Has(PhaseKind.FinalCsharpLayout);
        var current = new byte[eligible.Length][];
        for (int i = 0; i < eligible.Length; i++)
        {
            current[i] = AutoformatGit.ReadSource(final, eligible[i]);
        }

        var finalized = new FinalizedFile[eligible.Length];
        ComputeInParallel(eligible.Length, i =>
        {
            string path = eligible[i];
            seams.ComputationFault?.Invoke("final-csharp-layout", path);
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
                AutoformatGit.WriteSource(final, path, result.Encode());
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
        int workers = Math.Max(1, seams.ComputeWorkers ?? Environment.ProcessorCount);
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

    private ProductException Failure(string phase, int exitCode, string output, string[] eligible, IReadOnlyDictionary<string, byte[]> original)
    {
        string[] partial = eligible.Where(path => File.Exists(path) && !original[path].AsSpan().SequenceEqual(File.ReadAllBytes(path)))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).ToArray();
        return new ProductException($"dotnet format {phase} failed with exit code {exitCode}; formatting is incomplete and edits remain inspectable. Inspect/recover these paths explicitly: {string.Join(", ", partial)}. {output.Trim()}");
    }

    private (int ExitCode, string Output) RunPhase(ExecutionScope parent, string workspace, PlannedPhase phase, string[] files, bool noRestore)
    {
        string[] diagnostics = phase.Diagnostics.ToArray();
        // Metric names are ASCII letters, digits, '.' and '_'; phase identifiers use hyphens only in user-facing reports.
        string metricPhase = phase.Name.Replace('-', '_');
        using ExecutionScope phaseSpan = parent.Child("format." + metricPhase);
        phaseSpan.AddCount("batchFiles", files.Length);
        phaseSpan.AddCount("diagnosticIds", diagnostics.Length);
        if (seams.PhaseRunner is not null)
        {
            (int exit, string text) = seams.PhaseRunner(workspace, phase.Name, files, diagnostics, noRestore);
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

    /// <summary>A modernized file: the original decoded text, the modernized text, retained annotations and notices.</summary>
    private sealed record ModernizedFile(string Source, string Text, IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> Retained, IReadOnlyList<string> Notices, System.Text.Encoding Encoding, bool HadBom)
    {
        /// <summary>The bytes to publish for <see cref="Text"/>, in the original encoding.</summary>
        public byte[] Encode() => CSharpPipeline.Encode(Text, Encoding, HadBom);
    }

    /// <summary>A finalized file: the post-SDK text, the final text, its encoding and the remaining long-line notice.</summary>
    private sealed record FinalizedFile(string Source, string Text, System.Text.Encoding Encoding, bool HadBom, string? LongLineNotice)
    {
        /// <summary>The bytes to publish for <see cref="Text"/>, in the original encoding.</summary>
        public byte[] Encode() => CSharpPipeline.Encode(Text, Encoding, HadBom);
    }
}
