using System.ComponentModel;
using System.Diagnostics;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiCodeHygiene.Core;

/// <summary>Raw outcome of one external process invocation. Decoding is the adapter's responsibility; product policy reads typed results.</summary>
internal readonly record struct ExternalCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError
);

/// <summary>
/// Explicit Git process dependency for one repository command scope. A runner that cannot start Git throws
/// <see cref="Win32Exception"/> or <see cref="IOException"/>, which callers map to the unavailable-Git environment contract.
/// </summary>
internal delegate ExternalCommandResult GitCommandRunner(string workingDirectory, IReadOnlyList<string> arguments);

/// <summary>Production process adapter. Local tools only; no network access is initiated here.</summary>
internal static class ExternalCommandAdapters
{
    internal static readonly GitCommandRunner Git = (workingDirectory, arguments) => Start(
        "git",
        workingDirectory,
        arguments
    );

    /// <summary>Production Git runner that records each real launch as a child span of the command scope, with its exit code.</summary>
    internal static GitCommandRunner ObservedGit(ExecutionScope scope) => (workingDirectory, arguments) =>
    {
        string subcommand = arguments.Count > 0 ? arguments[0] : "none";

        string span = "git." + new string(
            subcommand.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').Take(48).ToArray()
        );

        ObservedProcessResult result = ObservedProcess.Run(scope, span, Describe(workingDirectory, arguments));

        return new ExternalCommandResult(result.ExitCode, result.StandardOutput, result.StandardError);
    };

    private static ProcessStartInfo Describe(string workingDirectory, IReadOnlyList<string> arguments)
    {
        ProcessStartInfo psi = new("git") {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (string argument in arguments)
        {
            psi.ArgumentList.Add(argument);
        }

        return psi;
    }

    private static ExternalCommandResult Start(
        string executable,
        string workingDirectory,
        IReadOnlyList<string> arguments
    )
    {
        ProcessStartInfo psi = Describe(workingDirectory, arguments);
        using var process = Process.Start(psi) ?? throw new IOException($"'{executable}' did not start.");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();

        process.WaitForExit();
        Task.WaitAll(outputTask, errorTask);
        return new ExternalCommandResult(process.ExitCode, outputTask.Result, errorTask.Result);
    }
}
