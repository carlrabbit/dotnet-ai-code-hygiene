using System.CommandLine;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.ExecutionMetrics.CommandLine;

/// <summary>
/// Shared System.CommandLine glue for the opt-in metrics option. Each CLI registers the two recursive options on its
/// root command and runs its actual command through Execute or ExecuteAsync, which reserves the destination before the
/// action, finalizes the record with the actual mapped exit code, and writes the record and summary without changing stdout.
/// </summary>
public sealed class MetricsCommandOptions
{
    public const string MetricsOption = "metrics";
    public const string CorrelationOption = "metrics-correlation";

    public MetricsCommandOptions(string tool, string toolVersion, string? sourceRevision = null, string? deploymentId = null)
    {
        Tool = tool;
        ToolVersion = toolVersion;
        SourceRevision = sourceRevision;
        DeploymentId = deploymentId;
        Metrics = new Option<string?>("--" + MetricsOption)
        {
            Description = "Write one JSON execution record to this new file and a compact summary to stderr. Opt-in; stdout and exit codes are unchanged.",
            Recursive = true,
        };
        Correlation = new Option<string?>("--" + CorrelationOption)
        {
            Description = "Opaque caller correlation identifier (printable ASCII, up to 128 characters). Requires the metrics option.",
            Recursive = true,
        };
    }

    public string Tool { get; }
    public string ToolVersion { get; }
    public string? SourceRevision { get; }
    public string? DeploymentId { get; }
    public Option<string?> Metrics { get; }
    public Option<string?> Correlation { get; }

    /// <summary>Adds the recursive options once to the root command so every subcommand and skill command inherits them.</summary>
    public void AddTo(System.CommandLine.Command root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.Options.Add(Metrics);
        root.Options.Add(Correlation);
    }

    /// <summary>Synchronous form of <see cref="ExecuteAsync"/> for commands whose product action is synchronous.</summary>
    public int Execute(ParseResult parse, string operation, Func<string[]> forbiddenDirectories, Func<string[]> forbiddenFiles, Func<ExecutionInvocation, int> action, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(action);
        return ExecuteAsync(parse, operation, forbiddenDirectories, forbiddenFiles, invocation => Task.FromResult(action(invocation)), error).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Runs one actual command. The action receives an invocation whose root span it may subdivide. When the metrics option
    /// is absent the action runs with the disabled invocation and no record is produced.
    /// </summary>
    /// <param name="parse">The parse result of the selected command.</param>
    /// <param name="operation">Stable command name such as normalize or skill.show, never the command line.</param>
    /// <param name="forbiddenDirectories">Directories that must not contain the report (repository or working directory).</param>
    /// <param name="forbiddenFiles">Explicit product output files that must not be the report.</param>
    /// <param name="action">The existing product action, including its exit mapping; metrics never change its exit.</param>
    /// <param name="error">Stderr writer for metrics diagnostics and the summary.</param>
    public async Task<int> ExecuteAsync(ParseResult parse, string operation, Func<string[]> forbiddenDirectories, Func<string[]> forbiddenFiles, Func<ExecutionInvocation, Task<int>> action, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(action);
        string? path = parse.GetValue(Metrics);
        string? correlation = parse.GetValue(Correlation);
        if (path is null)
        {
            if (correlation is not null)
            {
                error.WriteLine($"--{CorrelationOption} requires --{MetricsOption}.");
                return 2;
            }

            return await action(ExecutionInvocation.Disabled);
        }

        ReservedReport reserved;
        try
        {
            if (correlation is not null) { ExecutionInvocation.ValidateCorrelationId(correlation); }
            reserved = ExecutionReportDestination.Reserve(path, forbiddenDirectories(), forbiddenFiles());
        }
        catch (ExecutionReportException reason)
        {
            error.WriteLine(reason.Message);
            return 2;
        }
        catch (ArgumentException reason)
        {
            error.WriteLine($"--{CorrelationOption} is invalid: {reason.Message}");
            return 2;
        }

        ExecutionInvocation invocation;
        try
        {
            invocation = ExecutionInvocation.Begin(Tool, operation, ToolVersion, correlation, sourceRevision: SourceRevision, deploymentId: DeploymentId);
        }
        catch (Exception)
        {
            // Initialization failed before the product ran: release the reservation this invocation made and stop.
            reserved.Abandon();
            error.WriteLine("metrics could not be initialized; the command was not run.");
            return 2;
        }

        int? exit = null;
        try
        {
            exit = await action(invocation);
            return exit.Value;
        }
        finally
        {
            // Never throws: metrics finalization cannot replace the product's exit code or the exception it is propagating.
            Finish(invocation, reserved, exit, error);
        }
    }

    /// <summary>
    /// Finalizes the record and writes it with the summary. Every failure here is confined to a metrics notice on stderr,
    /// so the product's already established exit code or exception is never masked.
    /// </summary>
    private static void Finish(ExecutionInvocation invocation, ReservedReport reserved, int? exit, TextWriter error)
    {
        try
        {
            ExecutionOutcome outcome = exit == 0 ? ExecutionOutcome.Complete : ExecutionOutcome.Failed;
            ExecutionRecord record = invocation.Complete(outcome, exit);
            reserved.Write(record);
            error.Write(ExecutionSummary.Render(record));
            error.WriteLine("metrics report: " + reserved.FullPath);
        }
        catch (Exception)
        {
            WriteFailureNotice(error);
        }
        finally
        {
            try { reserved.Dispose(); } catch (Exception) { }
        }
    }

    private static void WriteFailureNotice(TextWriter error)
    {
        try { error.WriteLine("metrics: the execution record could not be written; the command result is unchanged."); }
        catch (Exception) { }
    }
}
