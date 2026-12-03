using System.ComponentModel;
using System.Diagnostics;
using DotNetAiWorkbench.ExecutionMetrics;
using Microsoft.CodeAnalysis;

namespace DotNetAiWorkbench.Autoformat.Core;

public sealed record RewriteResult(string Command, int TargetCount, int ChangedCount, int UnchangedCount, IReadOnlyList<string> SelectedPaths, IReadOnlyList<string> ChangedPaths, IReadOnlyList<string> SelectedRuleIds, IReadOnlyList<string> Notices);

/// <summary>Runs the supported SDK formatter in repository-wide batches and reports its actual source changes.</summary>
public sealed class RewriteEngine
{
    public static IReadOnlyList<string> ApprovedDiagnostics => AutoformatPolicy.ApprovedDiagnostics;
    private readonly string root;
    private readonly bool requireCleanCheckpoint;
    private readonly Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)>? phaseRunner;
    private readonly Func<string, (int ExitCode, string Output)>? restoreRunner;
    private readonly ExecutionScope scope;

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

    /// <summary>
    /// Standalone sequence: targets and effective facts, whole-repository policy validation (mutating runs only), clean Git
    /// checkpoint, one batch plan, explicit restore of each distinct root (unless noRestore), modernization from the original
    /// snapshot, SDK style and whitespace with --no-restore, then one final read/write pass per file.
    /// </summary>
    public RewriteResult Rewrite(string command, string[] paths, bool noRestore = false)
    {
        if (command is not ("format" or "normalize")) { throw new ArgumentException("Unknown rewrite command."); }
        using ExecutionScope rewriteSpan = scope.Child("rewrite." + command);
        // The span finishes explicitly: Complete only after the product result exists (including the zero-target return), Failed on any exception.
        try
        {
            RewriteResult result = RewriteWithinSpan(command, paths, noRestore, rewriteSpan);
            rewriteSpan.Finish(ExecutionOutcome.Complete);
            return result;
        }
        catch (Exception)
        {
            rewriteSpan.Finish(ExecutionOutcome.Failed);
            throw;
        }
    }

    private RewriteResult RewriteWithinSpan(string command, string[] paths, bool noRestore, ExecutionScope rewriteSpan)
    {
        using var session = new RepositorySession(root, rewriteSpan);

        if (requireCleanCheckpoint)
        {
            // Standalone runs validate the managed effective policy across the whole repository, even for one explicit file.
            using ExecutionScope policy = rewriteSpan.Child("policy.validate");
            AutoformatPolicy.ValidateEffectiveMechanicalSettings(session);
            policy.Finish(ExecutionOutcome.Complete);
        }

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
        string[] diagnostics = command == "normalize" ? ApprovedDiagnostics.ToArray() : [];
        string[] selectedRules = command == "format"
            ? ["format.csharp.sdk.whitespace"]
            : ["canonicalize.csharp", .. CSharpCanonicalizer.Rules, "format.csharp.sdk.whitespace", .. ApprovedDiagnostics.Select(id => "sdk." + id)];

        rewriteSpan.AddCount("eligibleFiles", eligible.Length);
        // Invocation-level selected-file total, owned here and added exactly once per rewrite.
        rewriteSpan.AddWorkload("selectedFiles", eligible.Length);
        if (eligible.Length == 0)
        {
            return new(command, 0, 0, 0, [], [], selectedRules, []);
        }

        var bytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using (ExecutionScope snapshot = rewriteSpan.Child("sourceSnapshot"))
        {
            foreach (string path in eligible)
            {
                bytes[path] = ReadSource(snapshot, path);
            }
            snapshot.Finish(ExecutionOutcome.Complete);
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

        IReadOnlyList<(string Workspace, string[] Files)> batches;
        using (ExecutionScope planning = rewriteSpan.Child("batchPlan"))
        {
            batches = FindBatches(planning, session, assigned);
            planning.AddCount("batches", batches.Count);
            planning.AddCount("batchFilesTotal", batches.Sum(batch => (long)batch.Files.Length));
            planning.Finish(ExecutionOutcome.Complete);
        }

        if (!noRestore)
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
            if (command == "normalize")
            {
                using ExecutionScope modernize = rewriteSpan.Child("modernize");
                foreach (string path in eligible)
                {
                    // The original snapshot is the only source of the pre-mutation bytes; no reread is needed.
                    byte[] sourceBytes = bytes[path];
                    string source;
                    System.Text.Encoding sourceEncoding;
                    using (var reader = new StreamReader(new MemoryStream(sourceBytes), detectEncodingFromByteOrderMarks: true))
                    {
                        source = reader.ReadToEnd();
                        sourceEncoding = reader.CurrentEncoding;
                    }
                    retainedCommentIndentation[path] = CSharpCanonicalizer.CaptureRetainedCommentIndentation(source);

                    bool hadBom = sourceEncoding.GetPreamble().Length > 0 && sourceBytes.AsSpan().StartsWith(sourceEncoding.GetPreamble());
                    // Production phase 1 (A3): custom modernizations only. No readability layout precedes the SDK phases.
                    string normalized = CSharpCanonicalizer.Modernize(source, assigned[path].Project.ParseOptions as Microsoft.CodeAnalysis.CSharp.CSharpParseOptions, out IReadOnlyList<string> fileNotices);
                    notices.AddRange(fileNotices.Select(message => session.Relative(path) + ": " + message));
                    if (!string.Equals(source, normalized, StringComparison.Ordinal))
                    {
                        byte[] body = sourceEncoding.GetBytes(normalized);
                        byte[] encoded = hadBom ? sourceEncoding.GetPreamble().Concat(body).ToArray() : body;
                        WriteSource(modernize, path, encoded);
                    }
                }
                modernize.Finish(ExecutionOutcome.Complete);
            }
            else
            {
                foreach (string path in eligible)
                {
                    retainedCommentIndentation[path] = CSharpCanonicalizer.CaptureRetainedCommentIndentation(Decode(bytes[path]));
                }
            }

            if (command == "normalize")
            {
                foreach ((string workspace, string[] files) in batches)
                {
                    string phaseReport = CreatePhaseReportDirectory(reportDirectory, "style", batchIndex++);
                    (int styleExit, string output) = RunPhase(rewriteSpan, workspace, "style", files, diagnostics, noRestore: true, phaseReport);
                    if (styleExit != 0) { throw Failure("style", styleExit, output, eligible, bytes); }
                }
            }
            foreach ((string workspace, string[] files) in batches)
            {
                string phaseReport = CreatePhaseReportDirectory(reportDirectory, "whitespace", batchIndex++);
                (int whitespaceExit, string output) = RunPhase(rewriteSpan, workspace, "whitespace", files, [], noRestore: true, phaseReport);
                if (whitespaceExit != 0) { throw Failure("whitespace", whitespaceExit, output, eligible, bytes); }
            }

            // One final pass per file after every SDK phase: a single read of the actual bytes, then the readability layout
            // (normalize only), retained-comment restoration, the final long-line notice and one write when changed.
            using (ExecutionScope final = rewriteSpan.Child("finalPass"))
            {
                foreach (string path in eligible)
                {
                    byte[] sourceBytes = ReadSource(final, path);
                    string source;
                    System.Text.Encoding sourceEncoding;
                    using (var reader = new StreamReader(new MemoryStream(sourceBytes), detectEncodingFromByteOrderMarks: true))
                    {
                        source = reader.ReadToEnd();
                        sourceEncoding = reader.CurrentEncoding;
                    }
                    bool hadBom = sourceEncoding.GetPreamble().Length > 0 && sourceBytes.AsSpan().StartsWith(sourceEncoding.GetPreamble());
                    string text = source;
                    if (command == "normalize")
                    {
                        // Production phase 4 (A3): the single custom readability layout, after SDK style and whitespace.
                        text = CSharpCanonicalizer.ApplyReadabilityLayout(text, out IReadOnlyList<string> fileNotices);
                        notices.AddRange(fileNotices.Select(message => session.Relative(path) + ": " + message));
                    }

                    if (retainedCommentIndentation[path].Count > 0)
                    {
                        text = CSharpCanonicalizer.RestoreRetainedCommentIndentation(text, retainedCommentIndentation[path]);
                    }

                    if (command == "normalize")
                    {
                        string? remaining = CSharpCanonicalizer.RemainingLongLineNotice(text);
                        if (remaining is not null)
                        {
                            notices.Add(session.Relative(path) + ": " + remaining);
                        }
                    }

                    if (!string.Equals(source, text, StringComparison.Ordinal))
                    {
                        byte[] body = sourceEncoding.GetBytes(text);
                        WriteSource(final, path, hadBom ? sourceEncoding.GetPreamble().Concat(body).ToArray() : body);
                    }
                }
                final.Finish(ExecutionOutcome.Complete);
            }

            using (ExecutionScope finish = rewriteSpan.Child("finalize"))
            {
                string[] changedPaths = eligible.Where(path => !bytes[path].AsSpan().SequenceEqual(ReadSource(finish, path)))
                        .Select(session.Relative).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                string afterHead = head.Length == 0 ? "" : Git(finish, root, "rev-parse", "--verify", "HEAD").Trim();
                string afterIndex = head.Length == 0 ? "" : Git(finish, root, "diff", "--cached", "--binary");
                if (head.Length > 0 && (afterHead != head || afterIndex != index))
                {
                    throw new ProductException("Git HEAD or index changed during formatting. The run is incomplete; inspect the worktree and preserve the current edits before recovery.");
                }
                int changedCount = changedPaths.Length;
                finish.AddCount("changedFiles", changedCount);
                finish.Finish(ExecutionOutcome.Complete);
                rewriteSpan.AddCount("changedFiles", changedCount);
                return new(command, eligible.Length, changedCount, Math.Max(0, eligible.Length - changedCount), eligible.Select(session.Relative).ToArray(), changedPaths, selectedRules, notices);
            }
        }
        finally
        {
            try { Directory.Delete(reportDirectory, recursive: true); } catch (IOException) { }
        }
    }

    private static string Decode(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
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

    private (int ExitCode, string Output) RunPhase(ExecutionScope parent, string workspace, string phase, string[] files, string[] diagnostics, bool noRestore, string reportDirectory)
    {
        using ExecutionScope phaseSpan = parent.Child("format." + phase);
        phaseSpan.AddCount("batchFiles", files.Length);
        phaseSpan.AddCount("diagnosticIds", diagnostics.Length);
        if (phaseRunner is not null)
        {
            (int exit, string text) = phaseRunner(workspace, phase, files, diagnostics, noRestore, reportDirectory);
            phaseSpan.Finish(exit == 0 ? ExecutionOutcome.Complete : ExecutionOutcome.Failed, exit);
            return (exit, text);
        }

        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add("format");
        start.ArgumentList.Add(workspace);
        start.ArgumentList.Add(phase);
        if (noRestore) { start.ArgumentList.Add("--no-restore"); }
        start.ArgumentList.Add("--report");
        start.ArgumentList.Add(reportDirectory);
        foreach (string file in files)
        {
            start.ArgumentList.Add("--include");
            start.ArgumentList.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
        }
        if (diagnostics.Length > 0)
        {
            start.ArgumentList.Add("--diagnostics");
            foreach (string diagnostic in diagnostics) { start.ArgumentList.Add(diagnostic); }
        }
        try
        {
            ObservedProcessResult result = ObservedProcess.Run(phaseSpan, "dotnet.format." + phase, start);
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
}
