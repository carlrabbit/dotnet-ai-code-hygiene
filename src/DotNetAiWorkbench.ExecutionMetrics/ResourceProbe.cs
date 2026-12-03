using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DotNetAiWorkbench.ExecutionMetrics;

/// <summary>Nullable snapshot of counters. A null value means that counter was not observed, never zero.</summary>
public sealed record ResourceSample(
    double? ProcessCpuMs,
    long? AllocatedBytes,
    long? Gen0Collections,
    long? Gen1Collections,
    long? Gen2Collections,
    long? WorkingSetBytes,
    long? PeakWorkingSetBytes,
    long? HostIdleTicks,
    long? HostKernelTicks,
    long? HostUserTicks,
    long? AvailablePhysicalBytes,
    long? TotalPhysicalBytes,
    long? IoReadBytes = null,
    long? IoWriteBytes = null,
    long? IoReadOperations = null,
    long? IoWriteOperations = null)
{
    public static ResourceSample Empty { get; } = new(null, null, null, null, null, null, null, null, null, null, null, null);
}

/// <summary>Captures portable and Windows-platform resource counters. Failures degrade to unavailable values.</summary>
public sealed class ResourceProbe
{
    private readonly Func<ResourceSample> capture;

    public ResourceProbe(Func<ResourceSample> capture) => this.capture = capture ?? throw new ArgumentNullException(nameof(capture));

    public static ResourceProbe Default { get; } = new(CaptureSystem);

    public static ResourceProbe Unavailable { get; } = new(() => ResourceSample.Empty);

    public ResourceSample Capture()
    {
        try { return capture(); }
        catch (Exception error) when (error is not OutOfMemoryException) { return ResourceSample.Empty; }
    }

    private static ResourceSample CaptureSystem()
    {
        double? cpu = null;
        long? working = null;
        long? peak = null;
        IoCounters? io = null;
        try
        {
            using Process current = Process.GetCurrentProcess();
            current.Refresh();
            cpu = current.TotalProcessorTime.TotalMilliseconds;
            working = current.WorkingSet64;
            peak = current.PeakWorkingSet64;
            if (OperatingSystem.IsWindows()) { io = ReadProcessIo(current.Handle); }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            cpu = null;
        }

        (long? idle, long? kernel, long? user) = CaptureHostTimes();
        (long? available, long? total) = CaptureMemory();
        return new ResourceSample(
            cpu,
            GC.GetTotalAllocatedBytes(false),
            GC.CollectionCount(0),
            GC.CollectionCount(1),
            GC.CollectionCount(2),
            working,
            peak,
            idle,
            kernel,
            user,
            available,
            total,
            io is null ? null : (long)io.Value.ReadTransferCount,
            io is null ? null : (long)io.Value.WriteTransferCount,
            io is null ? null : (long)io.Value.ReadOperationCount,
            io is null ? null : (long)io.Value.WriteOperationCount);
    }

    [SupportedOSPlatform("windows")]
    private static (long? Idle, long? Kernel, long? User) CaptureHostTimes()
    {
        if (!OperatingSystem.IsWindows()) { return (null, null, null); }
        try
        {
            return GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user)
                ? (idle.Ticks, kernel.Ticks, user.Ticks)
                : (null, null, null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return (null, null, null); }
    }

    private static (long? Available, long? Total) CaptureMemory()
    {
        if (!OperatingSystem.IsWindows()) { return (null, null); }
        return CaptureWindowsMemory();
    }

    [SupportedOSPlatform("windows")]
    private static (long? Available, long? Total) CaptureWindowsMemory()
    {
        try
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            return GlobalMemoryStatusEx(ref status) ? ((long)status.AvailPhys, (long)status.TotalPhys) : (null, null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return (null, null); }
    }

    /// <summary>Retrieves process I/O counters for a live process handle. Explicit process I/O, not physical disk I/O.</summary>
    [SupportedOSPlatform("windows")]
    internal static IoCounters? ReadProcessIo(IntPtr processHandle)
    {
        try
        {
            return GetProcessIoCounters(processHandle, out IoCounters counters) ? counters : null;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FileTime
    {
        public uint Low;
        public uint High;
        public readonly long Ticks => ((long)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessIoCounters(IntPtr processHandle, out IoCounters counters);
}

/// <summary>One derived measurement with explicit scope, unit, status and reason. Values are nullable.</summary>
public sealed record ResourceObservation(int? SpanId, string Scope, string Metric, string Unit, double? Value, string Status, string? Reason)
{
    internal static IEnumerable<ResourceObservation> ForSpan(ExecutionScope span, ResourceProbe probe, ResourceSample? entry, ResourceSample exit)
    {
        int id = span.Id;
        ResourceSample start = entry ?? ResourceSample.Empty;
        var results = new List<ResourceObservation>
        {
            Delta(id, "currentProcess", "cpuMs", "ms", start.ProcessCpuMs, exit.ProcessCpuMs),
            Delta(id, "currentProcess", "allocatedBytes", "bytes", start.AllocatedBytes, exit.AllocatedBytes),
            Delta(id, "currentProcess", "gen0Collections", "count", start.Gen0Collections, exit.Gen0Collections),
            Delta(id, "currentProcess", "gen1Collections", "count", start.Gen1Collections, exit.Gen1Collections),
            Delta(id, "currentProcess", "gen2Collections", "count", start.Gen2Collections, exit.Gen2Collections),
            Point(id, "currentProcess", "workingSetStartBytes", "bytes", entry?.WorkingSetBytes),
            Point(id, "currentProcess", "workingSetEndBytes", "bytes", exit.WorkingSetBytes),
            Point(id, "host", "availablePhysicalEndBytes", "bytes", exit.AvailablePhysicalBytes),
            // Process I/O is explicit process-level I/O (including non-disk I/O), never physical disk throughput.
            Delta(id, "currentProcess", "processIoReadBytes", "bytes", start.IoReadBytes, exit.IoReadBytes, "explicitProcessIoNotDiskThroughput"),
            Delta(id, "currentProcess", "processIoWriteBytes", "bytes", start.IoWriteBytes, exit.IoWriteBytes, "explicitProcessIoNotDiskThroughput"),
            Delta(id, "currentProcess", "processIoReadOperations", "count", start.IoReadOperations, exit.IoReadOperations, null),
            Delta(id, "currentProcess", "processIoWriteOperations", "count", start.IoWriteOperations, exit.IoWriteOperations, null),
        };

        results.Add(HostBusy(id, start, exit));
        results.Add(new ResourceObservation(id, "host", "diskActivity", "bytes", null, "unavailable", "hostDiskCountersNotImplemented"));
        if (span.Parent is null)
        {
            // Process lifetime peak is not a phase peak and never stands for allocated memory.
            results.Add(Point(id, "currentProcess", "processLifetimePeakWorkingSetBytes", "bytes", exit.PeakWorkingSetBytes));
            results.Add(OccupiedCores(id, start, exit, span));
            // Explicit limitation: the record measures this process only; child trees and persistent servers are not accounted.
            results.Add(new ResourceObservation(id, "processTree", "cpuMs", "ms", null, "unavailable", "directChildrenOnlyNotTreeAccounted"));
            results.Add(new ResourceObservation(id, "processTree", "workingSetBytes", "bytes", null, "unavailable", "directChildrenOnlyNotTreeAccounted"));
        }

        return results;
    }

    private static ResourceObservation Delta(int id, string scope, string metric, string unit, double? before, double? after)
    {
        if (before is null || after is null || after.Value < before.Value)
        {
            return new(id, scope, metric, unit, null, "unavailable", "counterUnavailable");
        }
        return new(id, scope, metric, unit, after.Value - before.Value, "measured", null);
    }

    private static ResourceObservation Delta(int id, string scope, string metric, string unit, long? before, long? after)
    {
        if (before is null || after is null || after.Value < before.Value)
        {
            return new(id, scope, metric, unit, null, "unavailable", "counterUnavailable");
        }
        return new(id, scope, metric, unit, after.Value - before.Value, "measured", null);
    }

    private static ResourceObservation Delta(int id, string scope, string metric, string unit, long? before, long? after, string? reason)
    {
        if (before is null || after is null || after.Value < before.Value)
        {
            return new(id, scope, metric, unit, null, "unavailable", "counterUnavailable");
        }
        return new(id, scope, metric, unit, after.Value - before.Value, "measured", reason);
    }

    private static ResourceObservation Point(int id, string scope, string metric, string unit, long? value) =>
        value is null
            ? new(id, scope, metric, unit, null, "unavailable", "counterUnavailable")
            : new(id, scope, metric, unit, value.Value, "measured", null);

    private static ResourceObservation HostBusy(int id, ResourceSample start, ResourceSample exit)
    {
        if (start.HostIdleTicks is null || start.HostKernelTicks is null || start.HostUserTicks is null
            || exit.HostIdleTicks is null || exit.HostKernelTicks is null || exit.HostUserTicks is null)
        {
            return new(id, "host", "cpuBusyFraction", "fraction", null, "unavailable", "hostCountersNotAvailable");
        }

        long idle = exit.HostIdleTicks.Value - start.HostIdleTicks.Value;
        long kernel = exit.HostKernelTicks.Value - start.HostKernelTicks.Value;
        long user = exit.HostUserTicks.Value - start.HostUserTicks.Value;
        long total = kernel + user;
        if (idle < 0 || kernel < 0 || user < 0 || total <= 0)
        {
            return new(id, "host", "cpuBusyFraction", "fraction", null, "unavailable", "hostCounterDeltaInvalid");
        }

        // GetSystemTimes kernel time includes idle time; busy = (kernel + user - idle) / (kernel + user).
        double busy = Math.Clamp((total - idle) / (double)total, 0, 1);
        string? reason = Environment.ProcessorCount > 64 ? "processorGroupsNotAggregated" : null;
        return new(id, "host", "cpuBusyFraction", "fraction", busy, reason is null ? "measured" : "partial", reason);
    }

    private static ResourceObservation OccupiedCores(int id, ResourceSample start, ResourceSample exit, ExecutionScope span)
    {
        if (start.ProcessCpuMs is null || exit.ProcessCpuMs is null || exit.ProcessCpuMs.Value < start.ProcessCpuMs.Value)
        {
            return new(id, "currentProcess", "averageOccupiedCores", "cores", null, "unavailable", "counterUnavailable");
        }
        double elapsed = span.ElapsedMsForObservation;
        if (elapsed <= 0)
        {
            return new(id, "currentProcess", "averageOccupiedCores", "cores", null, "unavailable", "zeroElapsed");
        }
        return new(id, "currentProcess", "averageOccupiedCores", "cores", (exit.ProcessCpuMs.Value - start.ProcessCpuMs.Value) / elapsed, "measured", null);
    }
}
