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
}
