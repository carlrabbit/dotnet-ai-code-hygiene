using System.Diagnostics;

namespace DotNetAiWorkbench.Launcher;

/// <summary>
/// Native entrypoint: resolves the selected channel for this entrypoint name, then runs the chosen deployment's absolute apphost
/// in the foreground with the caller's arguments, working directory, environment and standard streams. The exit code of the
/// product is returned unchanged. Resolution failures are reported on stderr and exit with <see cref="FailureExitCode"/>;
/// the launcher never falls back to another channel, binary or source build.
/// </summary>
internal static class Program
{
    /// <summary>Exit status for a launcher resolution or configuration failure (not a product result).</summary>
    internal const int FailureExitCode = 70;

    private static int Main(string[] args)
    {
        string name = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "dotnet-workbench");
        try
        {
            ProductLaunch launch = Installation.Resolve(Environment.ProcessPath, Environment.GetEnvironmentVariable("WORKBENCH_HOME"), Environment.GetEnvironmentVariable("WORKBENCH_DEV"));
            return Forward(launch, args);
        }
        catch (LauncherException error)
        {
            Console.Error.WriteLine($"{name}: {error.Message}");
            return FailureExitCode;
        }
    }

    /// <summary>Starts the selected product apphost with the exact argument list and waits for it in this process lifetime.</summary>
    private static int Forward(ProductLaunch launch, string[] args)
    {
        var start = new ProcessStartInfo(launch.ExecutablePath) { UseShellExecute = false };
        foreach (string argument in args) { start.ArgumentList.Add(argument); }
        try
        {
            using Process process = Process.Start(start) ?? throw new LauncherException($"the selected {launch.Product} apphost did not start.");
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            throw new LauncherException($"the selected {launch.Product} apphost could not be started: {error.Message}");
        }
    }
}

/// <summary>A resolution or configuration failure with an actionable, path-free diagnostic for the operator.</summary>
internal sealed class LauncherException(string message) : Exception(message);

/// <summary>The resolved product for one launch: its key, the channel and deployment it came from and its absolute apphost.</summary>
internal sealed record ProductLaunch(string Product, string DeploymentId, string Channel, string ExecutablePath);
