using System.Collections;
using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Cli;

/// <summary>
/// Explicit context for one CLI invocation: output and error writers, the invocation directory, environment values and the
/// external dependencies of the command scope. The production host supplies the real console, current directory,
/// environment and process adapters; tests construct the same record with in-memory writers and controlled dependencies.
/// No command reads or mutates process-global state through this type.
/// </summary>
internal sealed record CliInvocation(
    TextWriter Out,
    TextWriter Error,
    string WorkingDirectory,
    HygieneDependencies Dependencies,
    IReadOnlyDictionary<string, string?> Variables
)
{
    internal string? GetEnvironmentVariable(string name) =>
        Variables.TryGetValue(name, out string? value) ? value : null;

    /// <summary>Snapshot of the actual host invocation: console streams, current directory and environment, real adapters.</summary>
    internal static CliInvocation Host() => new(
        Console.Out,
        Console.Error,
        Environment.CurrentDirectory,
        HygieneDependencies.Production,
        Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
            .ToDictionary(
                entry => (string)entry.Key,
                entry => (string?)entry.Value,
                StringComparer.OrdinalIgnoreCase
            )
    );
}
