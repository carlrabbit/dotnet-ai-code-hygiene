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

    public RewriteEngine(string? cwd, Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)> phaseRunner)
        : this(cwd, requireCleanCheckpoint: false) => this.phaseRunner = phaseRunner;
    public string Root => root;

    public RewriteResult Rewrite(string command, string[] paths, bool noRestore = false)
    {
        if (command is not ("format" or "normalize")) { throw new ArgumentException("Unknown rewrite command."); }
        using ExecutionScope rewriteSpan = scope.Child("rewrite." + command);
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
        string[] diagnostics = command == "normalize" ? ApprovedDiagnostics.ToArray() : [];
        string[] selectedRules = command == "format"
            ? ["format.csharp.sdk.whitespace"]
            : ["canonicalize.csharp", .. CSharpCanonicalizer.Rules, "format.csharp.sdk.whitespace", .. ApprovedDiagnostics.Select(id => "sdk." + id)];

        rewriteSpan.AddCount("eligibleFiles", eligible.Length);
        if (eligible.Length == 0)
        {
            return new(command, 0, 0, 0, [], [], selectedRules, []);
        }

        var bytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using (ExecutionScope read = rewriteSpan.Child("sourceSnapshot"))
        {
            foreach (string path in eligible)
            {
                bytes[path] = ReadSource(read, path);
            }
            read.Finish(ExecutionOutcome.Complete);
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
                    byte[] sourceBytes = ReadSource(modernize, path);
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
                    byte[] sourceBytes = File.ReadAllBytes(path);
                    using var reader = new StreamReader(new MemoryStream(sourceBytes), detectEncodingFromByteOrderMarks: true);
                    retainedCommentIndentation[path] = CSharpCanonicalizer.CaptureRetainedCommentIndentation(reader.ReadToEnd());
                }
            }
            IReadOnlyList<(string Workspace, string[] Files)> batches;
            using (ExecutionScope planning = rewriteSpan.Child("batchPlan"))
            {
                batches = FindBatches(planning, session, assigned);
                planning.AddCount("batches", batches.Count);
                planning.Finish(ExecutionOutcome.Complete);
            }
            if (command == "normalize")
            {
                foreach ((string workspace, string[] files) in batches)
                {
                    string phaseReport = CreatePhaseReportDirectory(reportDirectory, "style", batchIndex++);
                    (int styleExit, string output) = RunPhase(rewriteSpan, workspace, "style", files, diagnostics, noRestore, phaseReport);
                    if (styleExit != 0) { throw Failure("style", styleExit, output, eligible, bytes); }
                }
            }
            foreach ((string workspace, string[] files) in batches)
            {
                string phaseReport = CreatePhaseReportDirectory(reportDirectory, "whitespace", batchIndex++);
                (int whitespaceExit, string output) = RunPhase(rewriteSpan, workspace, "whitespace", files, [], noRestore, phaseReport);
                if (whitespaceExit != 0) { throw Failure("whitespace", whitespaceExit, output, eligible, bytes); }
            }

            // Production phase 4 (A3): the single custom readability layout, run once per file after SDK style and SDK
            // whitespace, so the SDK formatter cannot undo opinionated layouts such as a complete vertical parameter list.
            if (command == "normalize")
            {
                using ExecutionScope layout = rewriteSpan.Child("finalLayout");
                foreach (string path in eligible)
                {
                    byte[] sourceBytes = ReadSource(layout, path);
                    string source;
                    System.Text.Encoding sourceEncoding;
                    using (var reader = new StreamReader(new MemoryStream(sourceBytes), detectEncodingFromByteOrderMarks: true))
                    {
                        source = reader.ReadToEnd();
                        sourceEncoding = reader.CurrentEncoding;
                    }

                    bool hadBom = sourceEncoding.GetPreamble().Length > 0 && sourceBytes.AsSpan().StartsWith(sourceEncoding.GetPreamble());
                    string normalized = CSharpCanonicalizer.ApplyReadabilityLayout(source, out IReadOnlyList<string> fileNotices);
                    notices.AddRange(fileNotices.Select(message => session.Relative(path) + ": " + message));
                    if (!string.Equals(source, normalized, StringComparison.Ordinal))
                    {
                        byte[] body = sourceEncoding.GetBytes(normalized);
                        byte[] encoded = hadBom ? sourceEncoding.GetPreamble().Concat(body).ToArray() : body;
                        WriteSource(layout, path, encoded);
                    }
                }
                layout.Finish(ExecutionOutcome.Complete);
            }

            using (ExecutionScope comments = rewriteSpan.Child("retainedComments"))
            {
                foreach (string path in eligible)
                {
                    if (retainedCommentIndentation[path].Count == 0)
                    {
                        continue;
                    }

                    byte[] sourceBytes = ReadSource(comments, path);
                    string source;
                    System.Text.Encoding sourceEncoding;
                    using (var reader = new StreamReader(new MemoryStream(sourceBytes), detectEncodingFromByteOrderMarks: true))
                    {
                        source = reader.ReadToEnd();
                        sourceEncoding = reader.CurrentEncoding;
                    }

                    string restored = CSharpCanonicalizer.RestoreRetainedCommentIndentation(source, retainedCommentIndentation[path]);
                    if (!string.Equals(source, restored, StringComparison.Ordinal))
                    {
                        bool hadBom = sourceEncoding.GetPreamble().Length > 0 && sourceBytes.AsSpan().StartsWith(sourceEncoding.GetPreamble());
                        byte[] body = sourceEncoding.GetBytes(restored);
                        WriteSource(comments, path, hadBom ? sourceEncoding.GetPreamble().Concat(body).ToArray() : body);
                    }
                }
                comments.Finish(ExecutionOutcome.Complete);
            }

            using (ExecutionScope finish = rewriteSpan.Child("finalize"))
            {
                if (command == "normalize")
                {
                    // One long-line notice per file, computed from the final bytes after every phase and comment restoration.
                    foreach (string path in eligible)
                    {
                        string? remaining = CSharpCanonicalizer.RemainingLongLineNotice(File.ReadAllText(path));
                        if (remaining is not null)
                        {
                            notices.Add(session.Relative(path) + ": " + remaining);
                        }
                    }
                }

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

    private IReadOnlyList<(string Workspace, string[] Files)> FindBatches(ExecutionScope parent, RepositorySession session, Dictionary<string, (Project Project, Document Document)> assigned)
    {
        string[] projects = assigned.Values.Select(value => value.Project.FilePath).Where(path => path is not null).Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (string solution in Directory.EnumerateFiles(root, "*.sln*", SearchOption.TopDirectoryOnly).Where(path => Path.GetExtension(path) is ".sln" or ".slnx"))
        {
            (int exit, string output) = RunSimple(parent, "sln", solution, "list");
            if (exit != 0) { continue; }
            var listed = output.Split(new[] { (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .Select(line => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(solution)!, line.Trim())))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (projects.All(listed.Contains))
            {
                return [(solution, assigned.Keys.Order(StringComparer.Ordinal).ToArray())];
            }
        }
        return assigned.GroupBy(pair => pair.Value.Project.FilePath!, StringComparer.OrdinalIgnoreCase)
            .Select(group => (group.Key, group.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToArray())).ToArray();
    }

    private (int ExitCode, string Output) RunSimple(ExecutionScope parent, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        ObservedProcessResult result = ObservedProcess.Run(parent, "dotnet." + arguments[0] + "." + arguments[^1], start);
        return (result.ExitCode, result.StandardOutput + result.StandardError);
    }

    private static string Git(ExecutionScope parent, string workingDirectory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        ObservedProcessResult result = ObservedProcess.Run(parent, "git." + arguments[0], start);
        if (result.ExitCode != 0) { throw new EnvironmentException("Git checkpoint inspection failed: " + result.StandardError.Trim()); }
        return result.StandardOutput;
    }

    private static string TryGit(ExecutionScope parent, string workingDirectory, params string[] arguments)
    {
        try { return Git(parent, workingDirectory, arguments); }
        catch (EnvironmentException) { return ""; }
    }
}
