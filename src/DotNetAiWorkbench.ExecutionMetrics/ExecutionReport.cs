using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace DotNetAiWorkbench.ExecutionMetrics;

/// <summary>A metrics destination that cannot be used. The message is safe to show; it never includes raw paths of product data.</summary>
public sealed class ExecutionReportException(string message) : Exception(message);

/// <summary>A create-new report file held open from before the action until final serialization.</summary>
public sealed class ReservedReport : IDisposable
{
    private FileStream? stream;

    internal ReservedReport(string fullPath, FileStream stream)
    {
        FullPath = fullPath;
        this.stream = stream;
    }

    public string FullPath { get; }

    /// <summary>Writes the single UTF-8 JSON record to the reserved handle and flushes it.</summary>
    public void Write(ExecutionRecord record)
    {
        if (stream is null) { throw new InvalidOperationException("The reserved metrics report is closed."); }
        byte[] bytes = ExecutionRecordJson.ToUtf8(record);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>Releases the handle and removes the empty reservation this invocation created, before any product action.</summary>
    public void Abandon()
    {
        Dispose();
        try { File.Delete(FullPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        stream?.Dispose();
        stream = null;
    }
}

/// <summary>Resolves and reserves an explicit opt-in metrics destination before any product mutation.</summary>
public static class ExecutionReportDestination
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <param name="requested">The caller's path, absolute or relative to the current directory.</param>
    /// <param name="forbiddenDirectories">Directories whose contents must never receive the report (for example the worktree, including .git).</param>
    /// <param name="forbiddenFiles">Explicit product output files that must not be the report.</param>
    public static ReservedReport Reserve(string? requested, IEnumerable<string> forbiddenDirectories, IEnumerable<string> forbiddenFiles)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            throw new ExecutionReportException("--metrics requires a destination file path.");
        }

        string full;
        try { full = Path.GetFullPath(requested); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ExecutionReportException("--metrics destination is not a valid file path.");
        }

        if (Directory.Exists(full) || File.Exists(full))
        {
            throw new ExecutionReportException("--metrics destination already exists; choose a new file path.");
        }

        string? parent = Path.GetDirectoryName(full);
        if (parent is null || !Directory.Exists(parent))
        {
            throw new ExecutionReportException("--metrics destination directory must already exist.");
        }

        ValidateNoReparseAncestors(parent, "--metrics destination must not be below a symbolic link or reparse point.");

        // A protected path reached through a link cannot be compared safely; refuse rather than guess its real location.
        foreach (string forbidden in forbiddenDirectories.Concat(forbiddenFiles))
        {
            ValidateNoReparseAncestors(Path.GetFullPath(forbidden), "--metrics cannot be checked safely: a protected output or store path is below a symbolic link or reparse point.");
        }

        foreach (string forbidden in forbiddenDirectories)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(forbidden));
            if (full.Equals(root, PathComparison) || full.StartsWith(root + Path.DirectorySeparatorChar, PathComparison))
            {
                throw new ExecutionReportException("--metrics destination must be outside the target repository, working directory and product output directories.");
            }
        }

        foreach (string output in forbiddenFiles)
        {
            if (full.Equals(Path.GetFullPath(output), PathComparison))
            {
                throw new ExecutionReportException("--metrics destination must differ from the command's explicit output or store path.");
            }
        }

        try
        {
            var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            return new ReservedReport(full, stream);
        }
        catch (IOException)
        {
            throw new ExecutionReportException("--metrics destination could not be reserved as a new file.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new ExecutionReportException("--metrics destination is not writable.");
        }
    }

    /// <summary>
    /// The nearest enclosing Git worktree root (a directory or file named .git) of a directory, or null outside any worktree.
    /// Used to protect the actual repository, not merely the invocation directory.
    /// </summary>
    public static string? WorktreeRootOf(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        for (DirectoryInfo? current = new(Path.GetFullPath(directory)); current is not null; current = current.Parent)
        {
            if (Directory.Exists(Path.Combine(current.FullName, ".git")) || File.Exists(Path.Combine(current.FullName, ".git")))
            {
                return current.FullName;
            }
        }

        return null;
    }

    /// <summary>Refuses a path whose existing components include a symbolic link or reparse point. Missing components are skipped.</summary>
    private static void ValidateNoReparseAncestors(string path, string message)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (!Path.Exists(current)) { continue; }
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new ExecutionReportException(message);
            }
        }
    }
}

/// <summary>Compact human summary written to stderr after the record. Never includes per-file detail.</summary>
public static class ExecutionSummary
{
    public static string Render(ExecutionRecord record)
    {
        var text = new StringBuilder();
        text.Append("metrics: ").Append(record.Tool).Append(' ').Append(record.Operation).Append(' ')
            .Append(record.Outcome);
        if (record.ExitCode is int exit) { text.Append(" exit=").Append(exit); }
        text.Append(" elapsed=").Append(record.ElapsedMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append("ms\n");

        foreach (ExecutionSpan span in record.Spans.Where(s => s.ParentId == 1))
        {
            text.Append("  ").Append(span.Name).Append(" elapsed=").Append(Ms(span.ElapsedMs))
                .Append(" exclusive=").Append(Ms(span.ExclusiveElapsedMs)).Append(' ').Append(span.Outcome).Append('\n');
        }

        string counters = string.Join(", ", record.Workload.Counters.Select(pair => pair.Key + "=" + pair.Value));
        text.Append("workload: ").Append(counters.Length == 0 ? "none" : counters)
            .Append("; maxConcurrentChildLaunches=").Append(record.Workload.MaxConcurrentChildLaunches).Append('\n');

        foreach (ResourceObservation observation in record.ResourceObservations.Where(o => o.SpanId == 1 && o.Status == "measured"))
        {
            text.Append("resource: ").Append(observation.Scope).Append('.').Append(observation.Metric).Append('=')
                .Append(observation.Value?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(' ').Append(observation.Unit).Append('\n');
        }

        return text.ToString();
    }

    private static string Ms(double value) => value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "ms";
}

/// <summary>Result of one observed child process: exit code and both captured streams.</summary>
public sealed record ObservedProcessResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>
/// The single instrumentation boundary for real child processes. It starts the process once with the caller's
/// ProcessStartInfo, drains stdout and stderr concurrently, retains the process handle until its counters are read,
/// and records a child span with exit code and best-effort resource observations. It never waits for detached work.
/// </summary>
public static class ObservedProcess
{
    public static ObservedProcessResult Run(ExecutionScope parent, string spanName, ProcessStartInfo start)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(start);
        ExecutionInvocation invocation = parent.Invocation;
        start.UseShellExecute = false;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;

        // The span is the inclusive command execution; the lifetime interval below is the child's own observed lifetime.
        ExecutionScope span = parent.Child(spanName, measureResources: false, isProcessLaunch: true);
        invocation.AddWorkload("processStartAttempts", 1);
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("The process could not be started.");
        }
        catch (Exception)
        {
            // A failed start has no child lifetime and never contributes to concurrency.
            invocation.AddWorkload("processStartFailures", 1);
            span.Finish(ExecutionOutcome.Failed);
            throw;
        }

        long lifetimeStart = invocation.Clock.Now();
        invocation.AddWorkload("processStarts", 1);
        using (process)
        {
            IntPtr handle = SafeHandleOrZero(process);
            // Drain both streams concurrently while the child runs, so a full pipe cannot block it.
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            long lifetimeEnd = invocation.Clock.Now();
            invocation.RecordChildLifetime(span, lifetimeStart, lifetimeEnd);
            invocation.AddWorkload("processCompletions", 1);
            // Post-exit stream draining happens after the lifetime ends and is part of the span only.
            Task.WaitAll(stdout, stderr);
            int exit = process.ExitCode;
            if (invocation.Enabled) { ObserveChild(invocation, span, process, handle); }
            span.Finish(exit == 0 ? ExecutionOutcome.Complete : ExecutionOutcome.Failed, exit);
            return new ObservedProcessResult(exit, stdout.Result, stderr.Result);
        }
    }

    private static IntPtr SafeHandleOrZero(Process process)
    {
        try { return process.Handle; }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or Win32Exception) { return IntPtr.Zero; }
    }

    private static void ObserveChild(ExecutionInvocation invocation, ExecutionScope span, Process process, IntPtr handle)
    {
        var observations = new List<ResourceObservation>();
        int id = span.Id;
        try
        {
            observations.Add(new ResourceObservation(id, "directChild", "cpuMs", "ms", process.TotalProcessorTime.TotalMilliseconds, "measured", null));
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or Win32Exception)
        {
            observations.Add(new ResourceObservation(id, "directChild", "cpuMs", "ms", null, "unavailable", "counterUnavailable"));
        }

        try
        {
            observations.Add(new ResourceObservation(id, "directChild", "peakWorkingSetBytes", "bytes", process.PeakWorkingSet64, "measured", null));
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or Win32Exception)
        {
            observations.Add(new ResourceObservation(id, "directChild", "peakWorkingSetBytes", "bytes", null, "unavailable", "counterUnavailable"));
        }

        if (OperatingSystem.IsWindows() && handle != IntPtr.Zero)
        {
            ResourceProbeIo(observations, id, handle);
        }
        else
        {
            observations.Add(new ResourceObservation(id, "directChild", "processIo", "bytes", null, "unavailable", "platformUnsupported"));
        }

        lock (invocation.Gate) { invocation.Observations.AddRange(observations); }
    }

    private static void ResourceProbeIo(List<ResourceObservation> observations, int id, IntPtr handle)
    {
        ResourceProbeIoPlatform(observations, id, handle);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ResourceProbeIoPlatform(List<ResourceObservation> observations, int id, IntPtr handle)
    {
        var counters = ResourceProbeAccessor.ReadIo(handle);
        if (counters is null)
        {
            observations.Add(new ResourceObservation(id, "directChild", "processIoBytes", "bytes", null, "unavailable", "processIoUnavailable"));
            return;
        }

        var value = counters.Value;
        observations.Add(new ResourceObservation(id, "directChild", "processIoReadBytes", "bytes", (double)value.ReadTransferCount, "measured", "explicitProcessIoNotDiskThroughput"));
        observations.Add(new ResourceObservation(id, "directChild", "processIoWriteBytes", "bytes", (double)value.WriteTransferCount, "measured", "explicitProcessIoNotDiskThroughput"));
        observations.Add(new ResourceObservation(id, "directChild", "processIoOtherBytes", "bytes", (double)value.OtherTransferCount, "measured", "explicitProcessIoNotDiskThroughput"));
        observations.Add(new ResourceObservation(id, "directChild", "processIoReadOperations", "count", (double)value.ReadOperationCount, "measured", null));
        observations.Add(new ResourceObservation(id, "directChild", "processIoWriteOperations", "count", (double)value.WriteOperationCount, "measured", null));
    }
}

/// <summary>Bridges the child-process observer to the platform I/O reader without exposing native types.</summary>
internal static class ResourceProbeAccessor
{
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static ResourceProbe.IoCounters? ReadIo(IntPtr handle) => ResourceProbe.ReadProcessIo(handle);
}
