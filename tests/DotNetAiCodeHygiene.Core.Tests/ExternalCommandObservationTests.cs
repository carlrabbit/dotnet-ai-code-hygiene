using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// MET-04: production Git launches are observed as real child processes with their actual exit codes;
/// controlled test runners are used as supplied and never appear as launches. No additional invocation roots are created.
/// </summary>
public sealed class ExternalCommandObservationTests
{
    private static ExecutionInvocation Begin() =>
        ExecutionInvocation.Begin("dotnet-hygiene", "observation", "test", null, null, ResourceProbe.Unavailable);

    [Test]
    public async Task SuccessfulProductionGitLaunchIsRecordedAsACompleteProcessSpanWithItsExitCode()
    {
        ExecutionInvocation invocation = Begin();

        ExternalCommandResult result = ExternalCommandAdapters.ObservedGit(invocation.Root)(
            Environment.CurrentDirectory,
            ["version"]
        );

        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardOutput.StartsWith("git version", StringComparison.Ordinal)).IsTrue();

        ExecutionSpan span = record.Spans.Single(s => s.Name == "git.version");

        await Assert.That(span.ProcessLaunch).IsTrue();
        await Assert.That(span.Outcome).IsEqualTo("complete");
        await Assert.That(span.ExitCode).IsEqualTo(0);
        await Assert.That(span.LifetimeMs).IsNotNull();
    }

    [Test]
    public async Task NonzeroProductionGitExitIsRecordedAsFailedAndReturnedUnchanged()
    {
        ExecutionInvocation invocation = Begin();

        ExternalCommandResult result = ExternalCommandAdapters.ObservedGit(invocation.Root)(
            Environment.CurrentDirectory,
            ["rev-parse", "--verify", "refs/heads/no-such-ref-m0037"]
        );

        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        await Assert.That(result.ExitCode).IsNotEqualTo(0);

        ExecutionSpan span = record.Spans.Single(s => s.Name == "git.rev_parse");

        await Assert.That(span.Outcome).IsEqualTo("failed");
        await Assert.That(span.ExitCode).IsEqualTo(result.ExitCode);
    }

    [Test]
    public async Task ProductionWiringObservesTheRealLaunchThroughTheCommandScopeAndReportsItsFailure()
    {
        string notARepository = Path.Combine(Path.GetTempPath(), "hygiene-observe-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(notARepository);

        try
        {
            ExecutionInvocation invocation = Begin();

            HygieneDependencies dependencies = HygieneDependencies.Production with
            {
                Metrics = invocation.Root
            };

            // The product's own reading of a nonzero Git exit is unchanged; the instrumentation must still record the real exit as failed.
            _ = dependencies.GitRunner()(notARepository, ["rev-parse", "--git-dir"]);

            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

            ExecutionSpan span = record.Spans.Single(s => s.Name == "git.rev_parse");

            await Assert.That(span.ProcessLaunch).IsTrue();
            await Assert.That(span.Outcome).IsEqualTo("failed");
            await Assert.That(span.ExitCode).IsNotEqualTo(0);
            await Assert.That(record.Spans.Count(s => s.ParentId is null)).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(notARepository, recursive: true);
        }
    }

    [Test]
    public async Task ControlledRunnersAreUsedAsSuppliedAndNeverAppearAsLaunches()
    {
        ExecutionInvocation invocation = Begin();
        int calls = 0;

        GitCommandRunner controlled = (workingDirectory, arguments) =>
        {
            calls++;
            return new ExternalCommandResult(0, "main\n", string.Empty);
        };

        HygieneDependencies dependencies = HygieneDependencies.Production with
        {
            Git = controlled,
            Metrics = invocation.Root
        };

        string branch = dependencies.GitRunner()(Environment.CurrentDirectory, ["branch", "--show-current"]).StandardOutput;
        ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

        await Assert.That(calls).IsGreaterThan(0);
        await Assert.That(branch.Trim()).IsEqualTo("main");
        await Assert.That(record.Spans.Any(s => s.Name.StartsWith("git.", StringComparison.Ordinal))).IsFalse();
        await Assert.That(record.Spans.Any(s => s.ProcessLaunch)).IsFalse();
    }
}
