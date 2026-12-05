using System.ComponentModel;
using System.Diagnostics;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Raw outcome of one external process invocation. Decoding is the adapter's responsibility; product policy reads typed results.</summary>
internal readonly record struct ExternalCommandResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>
/// Explicit Git process dependency for one repository command scope. Product decisions (base selection, path scope,
/// checkpoint identity) consume its typed outputs; tests supply controlled outcomes instead of starting Git.
/// A runner that cannot start Git throws <see cref="Win32Exception"/> or <see cref="IOException"/>, which callers map to
/// the unavailable-Git environment contract.
/// </summary>
internal delegate ExternalCommandResult GitCommandRunner(string workingDirectory, IReadOnlyList<string> arguments);

/// <summary>
/// Explicit SDK evaluation dependency for one profile command scope: runs <c>dotnet msbuild</c> for a project and returns
/// its raw evaluation output. Effective-property interpretation belongs to the product, not the runner.
/// </summary>
internal delegate ExternalCommandResult MSBuildEvaluationRunner(string workingDirectory, IReadOnlyList<string> arguments);

/// <summary>
/// Explicit <c>dotnet</c> process dependency for SDK commands outside evaluation, such as formatter verification.
/// Product policy interprets the raw result. Runtime package management is not a Hygiene capability and has no seam.
/// </summary>
internal delegate ExternalCommandResult DotNetCommandRunner(string workingDirectory, IReadOnlyList<string> arguments);

/// <summary>Production process adapters. Local tools only; no network access is initiated here.</summary>
internal static class ExternalCommandAdapters
{
    internal static readonly GitCommandRunner Git = (workingDirectory, arguments) => Start("git", workingDirectory, arguments);
    internal static readonly MSBuildEvaluationRunner MSBuild = (workingDirectory, arguments) => Start("dotnet", workingDirectory, ["msbuild", .. arguments]);
    internal static readonly DotNetCommandRunner DotNet = (workingDirectory, arguments) => Start("dotnet", workingDirectory, arguments);

    /// <summary>
    /// Production Git runner that records each real launch as a child span of the command scope, with its exit code. A nonzero
    /// exit is recorded as a failed span; the raw result is returned unchanged for product policy to interpret.
    /// </summary>
    internal static GitCommandRunner ObservedGit(ExecutionScope scope) =>
        (workingDirectory, arguments) => Observed(scope, GitSpanName(arguments), "git", workingDirectory, arguments);

    /// <summary>Production MSBuild evaluation runner, observed as one <c>dotnet.msbuild</c> process span.</summary>
    internal static MSBuildEvaluationRunner ObservedMSBuild(ExecutionScope scope) =>
        (workingDirectory, arguments) => Observed(scope, "dotnet.msbuild", "dotnet", workingDirectory, ["msbuild", .. arguments]);

    /// <summary>Production <c>dotnet</c> runner, observed as one <c>dotnet.command</c> process span.</summary>
    internal static DotNetCommandRunner ObservedDotNet(ExecutionScope scope) =>
        (workingDirectory, arguments) => Observed(scope, "dotnet.command", "dotnet", workingDirectory, arguments);

    /// <summary>Fixed, whitelisted span labels: the Git subcommand only, never a path or argument value.</summary>
    private static string GitSpanName(IReadOnlyList<string> arguments)
    {
        string subcommand = arguments.Count > 0 ? arguments[0] : "none";
        return "git." + new string(subcommand.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').Take(48).ToArray());
    }

    private static ExternalCommandResult Observed(ExecutionScope scope, string spanName, string executable, string workingDirectory, IReadOnlyList<string> arguments)
    {
        ObservedProcessResult result = ObservedProcess.Run(scope, spanName, Describe(executable, workingDirectory, arguments));
        return new ExternalCommandResult(result.ExitCode, result.StandardOutput, result.StandardError);
    }

    private static ProcessStartInfo Describe(string executable, string workingDirectory, IReadOnlyList<string> arguments)
    {
        var psi = new ProcessStartInfo(executable) { WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments) { psi.ArgumentList.Add(argument); }

        return psi;
    }

    private static ExternalCommandResult Start(string executable, string workingDirectory, IReadOnlyList<string> arguments)
    {
        ProcessStartInfo psi = Describe(executable, workingDirectory, arguments);
        using var process = System.Diagnostics.Process.Start(psi) ?? throw new IOException($"'{executable}' did not start.");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(outputTask, errorTask);
        return new ExternalCommandResult(process.ExitCode, outputTask.Result, errorTask.Result);
    }
}
