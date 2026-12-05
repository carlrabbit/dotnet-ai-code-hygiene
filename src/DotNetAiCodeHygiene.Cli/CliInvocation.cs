using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Cli;

/// <summary>
/// Explicit context for one CLI invocation: output and error writers, the invocation directory and the external dependencies
/// of the command scope. The production host supplies the real console, current directory and process adapters; tests
/// construct the same record with in-memory writers and controlled dependencies. No command reads or mutates process-global
/// state through this type, and no command consults environment variables: the tools have no environment-driven behavior.
/// </summary>
internal sealed record CliInvocation(TextWriter Out, TextWriter Error, string WorkingDirectory, HygieneDependencies Dependencies)
{
    /// <summary>Snapshot of the actual host invocation: console streams, current directory and real adapters.</summary>
    internal static CliInvocation Host() => new(Console.Out, Console.Error, Environment.CurrentDirectory, HygieneDependencies.Production);
}
