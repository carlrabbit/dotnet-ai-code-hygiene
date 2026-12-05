using System.Diagnostics;
using System.Text.Json;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.AgentSkills.Tests;

/// <summary>Deterministic recorder contracts (M0037 VAL-01): fixed clock, no process or OS probes.</summary>
public sealed class ExecutionMetricsContractTests
{
    private static ExecutionInvocation Begin(out Func<long> advance, out long[] now)
    {
        long[] ticks = [0];
        now = ticks;
        advance = () => ticks[0];
        var clock = new ExecutionClock(() => ticks[0], 1000);
        return ExecutionInvocation.Begin("test", "operation", "1.0", null, clock, ResourceProbe.Unavailable);
    }

    [Test]
    public async Task DeploymentProvenanceIsOptionalAndPreservedInSchemaOne()
    {
        const string revision = "0123456789abcdef0123456789abcdef01234567";
        const string deployment = revision + "-20261205T080000Z-01234567";
        ExecutionInvocation deployed = ExecutionInvocation.Begin("test", "operation", "1.0", probe: ResourceProbe.Unavailable, sourceRevision: revision, deploymentId: deployment);
        using JsonDocument deployedJson = JsonDocument.Parse(ExecutionRecordJson.ToUtf8(deployed.Complete(ExecutionOutcome.Complete, 0)));
        await Assert.That(deployedJson.RootElement.GetProperty("schemaVersion").GetInt32()).IsEqualTo(1);
        await Assert.That(deployedJson.RootElement.GetProperty("sourceRevision").GetString()).IsEqualTo(revision);
        await Assert.That(deployedJson.RootElement.GetProperty("deploymentId").GetString()).IsEqualTo(deployment);

        ExecutionInvocation ordinary = Begin(out _, out _);
        using JsonDocument ordinaryJson = JsonDocument.Parse(ExecutionRecordJson.ToUtf8(ordinary.Complete(ExecutionOutcome.Complete, 0)));
        await Assert.That(ordinaryJson.RootElement.TryGetProperty("sourceRevision", out _)).IsFalse();
        await Assert.That(ordinaryJson.RootElement.TryGetProperty("deploymentId", out _)).IsFalse();
    }

    // Two overlapping children [0,50] and [40,90] cover 90 ms of a 100 ms parent: exclusive time is 10, not 100 - 50 - 50.
    [Test]
    public async Task ExclusiveTimeSubtractsTheUnionOfOverlappingChildren()
    {
        ExecutionInvocation invocation = Begin(out _, out long[] now);
        ExecutionScope root = invocation.Root;
        now[0] = 0;
        ExecutionScope first = root.Child("first");
        now[0] = 40;
        ExecutionScope second = root.Child("second");
        now[0] = 50;
        first.Finish(ExecutionOutcome.Complete);
        now[0] = 90;
        second.Finish(ExecutionOutcome.Complete);
        now[0] = 100;
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        ExecutionSpan parent = record.Spans.Single(span => span.Name == "invocation");
        await Assert.That(parent.ElapsedMs).IsEqualTo(100);
        await Assert.That(parent.ExclusiveElapsedMs).IsEqualTo(10);
    }

    // A child still open when its parent finishes is closed as incomplete at the same instant, never as success.
    [Test]
    public async Task OpenChildIsClosedAsIncompleteWhenParentFinishes()
    {
        ExecutionInvocation invocation = Begin(out _, out long[] now);
        ExecutionScope parent = invocation.Root.Child("parent");
        ExecutionScope child = parent.Child("child");
        now[0] = 10;
        parent.Finish(ExecutionOutcome.Complete);
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        ExecutionSpan closed = record.Spans.Single(span => span.Name == "child");
        await Assert.That(closed.Outcome).IsEqualTo("incomplete");
        await Assert.That(child.IsFinished).IsTrue();
    }

    // Regression: git subcommands such as rev-parse must map to a valid label, never a raw hyphenated name.
    [Test]
    public async Task HyphenatedLabelsAreRejectedAndUnderscoredLabelsAreAccepted()
    {
        ExecutionInvocation invocation = Begin(out _, out _);
        Exception? hyphen = null;
        try { invocation.Root.AddCount("git.rev-parse", 1); }
        catch (ArgumentException caught) { hyphen = caught; }

        await Assert.That(hyphen).IsNotNull();
        invocation.Root.AddCount("git.rev_parse", 1);
    }

    // Disabled parity: a disabled invocation accepts the same calls without recording anything.
    [Test]
    public async Task DisabledInvocationRecordsNothing()
    {
        ExecutionScope child = ExecutionInvocation.Disabled.Root.Child("anything");
        child.AddCount("candidateFiles", 3);
        child.Finish(ExecutionOutcome.Complete);

        await Assert.That(ExecutionInvocation.Disabled.Root.IsFinished).IsFalse();
    }

    // Destination contract (MET-03): every rejection happens before the product acts, and the rejected path is never created.
    [Test]
    public async Task ExistingDestinationIsRejectedWithoutChangingIt()
    {
        string dir = NewDirectory();
        try
        {
            string existing = Path.Combine(dir, "metrics.json");
            await File.WriteAllTextAsync(existing, "keep");

            await Assert.That(RejectionOf(existing, [], [])).IsNotNull();
            await Assert.That(await File.ReadAllTextAsync(existing)).IsEqualTo("keep");
        }
        finally { Delete(dir); }
    }

    [Test]
    public async Task DestinationInsideAForbiddenDirectoryIsRejected()
    {
        string dir = NewDirectory();
        try
        {
            await Assert.That(RejectionOf(Path.Combine(dir, "metrics.json"), [dir], [])).IsNotNull();
            await Assert.That(File.Exists(Path.Combine(dir, "metrics.json"))).IsFalse();
        }
        finally { Delete(dir); }
    }

    [Test]
    public async Task DestinationInsideDotGitIsRejectedAsPartOfTheWorktree()
    {
        string dir = NewDirectory();
        try
        {
            string git = Path.Combine(dir, ".git");
            Directory.CreateDirectory(git);

            await Assert.That(RejectionOf(Path.Combine(git, "metrics.json"), [dir], [])).IsNotNull();
            await Assert.That(File.Exists(Path.Combine(git, "metrics.json"))).IsFalse();
        }
        finally { Delete(dir); }
    }

    [Test]
    public async Task DestinationEqualToAnExplicitProductOutputIsRejected()
    {
        string dir = NewDirectory();
        try
        {
            string output = Path.Combine(dir, "out.json");

            await Assert.That(RejectionOf(output, [], [output])).IsNotNull();
            await Assert.That(File.Exists(output)).IsFalse();
        }
        finally { Delete(dir); }
    }

    [Test]
    public async Task DestinationWithAMissingParentDirectoryIsRejected()
    {
        string dir = NewDirectory();
        try
        {
            await Assert.That(RejectionOf(Path.Combine(dir, "missing", "metrics.json"), [], [])).IsNotNull();
        }
        finally { Delete(dir); }
    }

    // Writer failure: a record written to a closed reservation raises an error rather than reporting success.
    [Test]
    public async Task WritingToAClosedReservationRaisesInsteadOfReportingSuccess()
    {
        string dir = NewDirectory();
        try
        {
            ReservedReport reserved = ExecutionReportDestination.Reserve(Path.Combine(dir, "metrics.json"), [], []);
            ExecutionRecord record = Begin(out _, out _).Complete(ExecutionOutcome.Complete, 0);
            reserved.Dispose();

            Exception? error = null;
            try { reserved.Write(record); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
        }
        finally { Delete(dir); }
    }

    // Success: one reserved new file receives exactly one UTF-8 JSON record that carries no per-file detail.
    [Test]
    public async Task ReservedNewFileReceivesOneJsonRecord()
    {
        string dir = NewDirectory();
        try
        {
            string path = Path.Combine(dir, "metrics.json");
            using (ReservedReport reserved = ExecutionReportDestination.Reserve(path, [], []))
            {
                reserved.Write(Begin(out _, out _).Complete(ExecutionOutcome.Complete, 0));
            }

            using JsonDocument document = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
            await Assert.That(document.RootElement.GetProperty("schemaVersion").GetInt32()).IsEqualTo(ExecutionInvocation.SchemaVersion);
            await Assert.That(document.RootElement.GetProperty("tool").GetString()).IsEqualTo("test");
        }
        finally { Delete(dir); }
    }

    // Missing versus zero (MET-02): an unavailable counter is null and unavailable; a measured zero delta is measured zero.
    [Test]
    public async Task UnavailableCountersAreMissingWhileAMeasuredZeroDeltaStaysZero()
    {
        long[] ticks = [0];
        var clock = new ExecutionClock(() => ticks[0], 1000);
        ResourceSample sample = ResourceSample.Empty with { ProcessCpuMs = 5, AllocatedBytes = 100 };
        ExecutionInvocation invocation = ExecutionInvocation.Begin("test", "operation", "1.0", null, clock, new ResourceProbe(() => sample));
        ExecutionScope measured = invocation.Root.Child("measured", measureResources: true);
        measured.Finish(ExecutionOutcome.Complete);
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        ResourceObservation cpu = record.ResourceObservations.Single(observation => observation.SpanId == measured.Id && observation.Metric == "cpuMs");
        await Assert.That(cpu.Status).IsEqualTo("measured");
        await Assert.That(cpu.Value).IsEqualTo(0);
        ResourceObservation gc = record.ResourceObservations.Single(observation => observation.SpanId == measured.Id && observation.Metric == "gen2Collections");
        await Assert.That(gc.Status).IsEqualTo("unavailable");
        await Assert.That(gc.Value).IsNull();
    }

    [Test]
    public async Task UnavailableProbeReportsEveryCounterAsMissingNeverAsZero()
    {
        long[] ticks = [0];
        var clock = new ExecutionClock(() => ticks[0], 1000);
        ExecutionInvocation invocation = ExecutionInvocation.Begin("test", "operation", "1.0", null, clock, ResourceProbe.Unavailable);
        ExecutionScope span = invocation.Root.Child("work", measureResources: true);
        span.Finish(ExecutionOutcome.Complete);
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        ResourceObservation[] observations = record.ResourceObservations.Where(observation => observation.SpanId == span.Id).ToArray();
        await Assert.That(observations.Length).IsGreaterThan(0);
        await Assert.That(observations.All(observation => observation.Value is null && observation.Status == "unavailable")).IsTrue();
    }

    // Retained-handle fallback (MET-02): a counter that decreases between entry and exit is unavailable, not negative.
    [Test]
    public async Task DecreasingCounterFallsBackToUnavailableInsteadOfANegativeDelta()
    {
        long[] ticks = [0];
        var clock = new ExecutionClock(() => ticks[0], 1000);
        ResourceSample entry = ResourceSample.Empty with { ProcessCpuMs = 5, AllocatedBytes = 100 };
        ResourceSample exit = ResourceSample.Empty with { ProcessCpuMs = 5, AllocatedBytes = 50 };
        int captures = 0;
        // Root entry and child entry read `entry`; every later capture reads `exit`.
        ExecutionInvocation invocation = ExecutionInvocation.Begin("test", "operation", "1.0", null, clock, new ResourceProbe(() => captures++ < 2 ? entry : exit));
        ExecutionScope span = invocation.Root.Child("work", measureResources: true);
        span.Finish(ExecutionOutcome.Complete);
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        ResourceObservation allocated = record.ResourceObservations.Single(observation => observation.SpanId == span.Id && observation.Metric == "allocatedBytes");
        await Assert.That(allocated.Status).IsEqualTo("unavailable");
        await Assert.That(allocated.Value).IsNull();
        await Assert.That(allocated.Reason).IsEqualTo("counterUnavailable");
    }

    // Subprocess accounting (MET-02): only successfully started child lifetimes count toward concurrency.
    [Test]
    public async Task OverlappingSuccessfulChildLifetimesReachConcurrencyTwoAndAFailedLaunchDoesNotCount()
    {
        long[] ticks = [0];
        ExecutionInvocation invocation = ExecutionInvocation.Begin("test", "operation", "1.0", null, new ExecutionClock(() => ticks[0], 1000), ResourceProbe.Unavailable);
        invocation.RecordChildLifetime(10, 60);
        invocation.RecordChildLifetime(40, 80);
        // A failed launch spans the same interval but never reaches a lifetime record.
        ExecutionScope failed = invocation.Root.Child("git.status", isProcessLaunch: true);
        ticks[0] = 90;
        failed.Finish(ExecutionOutcome.Failed, 128);
        ticks[0] = 100;
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        await Assert.That(record.Workload.MaxConcurrentChildLaunches).IsEqualTo(2);
        await Assert.That(record.Spans.Single(span => span.Name == "git.status").Outcome).IsEqualTo("failed");
    }

    [Test]
    public async Task AdjacentChildLifetimesNeverOverlapAndReachConcurrencyOne()
    {
        long[] ticks = [0];
        ExecutionInvocation invocation = ExecutionInvocation.Begin("test", "operation", "1.0", null, new ExecutionClock(() => ticks[0], 1000), ResourceProbe.Unavailable);
        invocation.RecordChildLifetime(0, 10);
        invocation.RecordChildLifetime(10, 20);
        ticks[0] = 20;

        await Assert.That(invocation.Complete(ExecutionOutcome.Complete, 0).Workload.MaxConcurrentChildLaunches).IsEqualTo(1);
    }

    // Truthful closure (MET-01): disposal without an explicit finish is incomplete, never success.
    [Test]
    public async Task DisposalWithoutAnExplicitFinishRecordsIncompleteNotSuccess()
    {
        long[] ticks = [0];
        ExecutionInvocation invocation = ExecutionInvocation.Begin("test", "operation", "1.0", null, new ExecutionClock(() => ticks[0], 1000), ResourceProbe.Unavailable);
        ExecutionScope scope = invocation.Root.Child("unfinished");
        ticks[0] = 5;
        scope.Dispose();
        ticks[0] = 10;
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        await Assert.That(record.Spans.Single(span => span.Name == "unfinished").Outcome).IsEqualTo("incomplete");
    }

    // Destination protection (MET-03): a destination below a symbolic link or junction is refused, not guessed.
    [Test]
    public async Task DestinationBelowAJunctionIsRejectedAsAmbiguous()
    {
        string dir = NewDirectory();
        string real = Path.Combine(dir, "real");
        string link = Path.Combine(dir, "link");
        try
        {
            Directory.CreateDirectory(real);
            using (Process mklink = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, real]) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
            {
                await mklink.WaitForExitAsync();
                await Assert.That(mklink.ExitCode).IsEqualTo(0);
            }

            await Assert.That(RejectionOf(Path.Combine(link, "metrics.json"), [], [])).IsNotNull();
            await Assert.That(File.Exists(Path.Combine(real, "metrics.json"))).IsFalse();
        }
        finally
        {
            if (Directory.Exists(link)) { Directory.Delete(link, recursive: false); }
            Delete(dir);
        }
    }

    private static string? RejectionOf(string destination, string[] forbiddenDirectories, string[] forbiddenFiles)
    {
        try
        {
            ExecutionReportDestination.Reserve(destination, forbiddenDirectories, forbiddenFiles).Dispose();
            return null;
        }
        catch (ExecutionReportException error)
        {
            return error.Message;
        }
    }

    private static string NewDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "metrics-destination-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Delete(string dir)
    {
        if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); }
    }

    // MET-02 (representative real process): the direct child exits at once, but a background grandchild inherits stdout
    // and keeps the pipe open for about three seconds. The observed lifetime must end at process exit, before output drains,
    // while the inclusive span still covers the drain.
    [Test]
    public async Task RealChildLifetimeEndsAtExitWhileDelayedOutputDrainsAfterwards()
    {
        ExecutionInvocation invocation = ExecutionInvocation.Begin("test", "lifetime", "test", null, null, ResourceProbe.Unavailable);
        var start = new ProcessStartInfo("cmd");
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add("start /b ping -n 4 127.0.0.1 & exit /b 0");

        ObservedProcessResult result = ObservedProcess.Run(invocation.Root, "delayedDrain", start);
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);
        ExecutionSpan span = record.Spans.Single(s => s.Name == "delayedDrain");

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput.Length).IsGreaterThan(0);
        await Assert.That(span.LifetimeMs).IsNotNull();
        await Assert.That(span.LifetimeMs!.Value).IsLessThan(1500);
        await Assert.That(span.ElapsedMs).IsGreaterThan(2000);
        await Assert.That(span.LifetimeStartOffsetMs).IsNotNull();
        await Assert.That(span.LifetimeStartOffsetMs!.Value).IsGreaterThanOrEqualTo(0);
    }
}
