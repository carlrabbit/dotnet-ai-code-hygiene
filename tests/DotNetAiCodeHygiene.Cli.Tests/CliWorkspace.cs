using System.Text.Json;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// One hermetic CLI workflow repository: real files in a temporary directory, scripted repository facts, and in-process
/// command invocations through the real System.CommandLine composition. Each file write that a Git worktree would report
/// as a change is declared explicitly (<see cref="Edit"/> or <see cref="Add"/>); <see cref="Commit"/> checkpoints
/// everything, as a commit of the whole worktree does.
/// </summary>
internal sealed class CliWorkspace : IDisposable
{
    private int commits;

    private CliWorkspace(string root, ScriptedRepository git)
    {
        Root = root;
        Git = git;
        // The scripted repository has no Git index; this placeholder gives byte-snapshot assertions a real file that no
        // Hygiene operation may change.
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, ".git", "index"), "scripted repository index placeholder\n");
    }

    internal string Root
    {
        get;
    }

    internal ScriptedRepository Git
    {
        get;
    }

    /// <summary>Formatter outcomes for normalize and format passes; null selects a pass that changes nothing.</summary>
    internal Func<string, string[], RewriteResult>? Formatter
    {
        get; set;
    }

    /// <summary>A committed repository with one checkpoint, on <paramref name="branch"/>.</summary>
    internal static CliWorkspace Create(string prefix, string branch = "main")
    {
        string root = ControlledDependencies.CreateRepository(prefix);

        return new CliWorkspace(root, ScriptedRepository.Committed(root, branch));
    }

    /// <summary>Adopts a directory the test chose, as a committed repository with its default checkpoint.</summary>
    internal static CliWorkspace Adopt(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        return new CliWorkspace(root, ScriptedRepository.Committed(root));
    }

    /// <summary>
    /// A committed repository whose profile is bootstrapped and checkpointed: the state a fresh repository reaches before
    /// Hygiene commands can run. The lifecycle requires a profile, so workflows that begin from a fresh repository use this.
    /// </summary>
    internal static async Task<CliWorkspace> CreateBootstrappedAsync(string prefix)
    {
        CliWorkspace workspace = Create(prefix);
        ProcessResult bootstrap = await workspace.Run("bootstrap");

        if (bootstrap.ExitCode != 0)
        {
            throw new InvalidOperationException(bootstrap.StandardError);
        }

        workspace.Commit("fixture profile checkpoint");
        return workspace;
    }

    /// <summary>A repository whose HEAD is unborn: no commit has been made.</summary>
    internal static CliWorkspace CreateUnborn(string prefix)
    {
        string root = ControlledDependencies.CreateRepository(prefix);

        return new CliWorkspace(root, ScriptedRepository.Unborn(root));
    }

    /// <summary>Writes a file that is part of the checkpointed tree, without declaring a worktree change.</summary>
    internal void Write(string relative, string content)
    {
        string path = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>Changes a checkpointed file: the worktree now reports it as modified.</summary>
    internal void Edit(string relative, string content)
    {
        Write(relative, content);
        Git.Modify(relative);
    }

    /// <summary>Creates a file the checkpoint does not contain: the worktree now reports it as untracked.</summary>
    internal void Add(string relative, string content)
    {
        Write(relative, content);
        Git.AddUntracked(relative);
    }

    /// <summary>Checkpoints the whole worktree, moving HEAD to a new scripted commit identity.</summary>
    internal void Commit(string message)
    {
        _ = message;
        Git.Checkpoint("c" + (++commits));
    }

    /// <summary>Bootstraps the profile, commits it and accepts the report: the repository state most lifecycle workflows start from.</summary>
    internal async Task PrepareAcceptedBaselineAsync()
    {
        Commit("profile input checkpoint");

        ProcessResult bootstrap = await Run("bootstrap", "--output", "json");

        if (bootstrap.ExitCode != 0)
        {
            throw new InvalidOperationException(bootstrap.StandardError);
        }

        Commit("profile bootstrap checkpoint");

        using JsonDocument report = JsonDocument.Parse(bootstrap.StandardOutput);
        string hash = report.RootElement.GetProperty("reportSha256").GetString()!;

        ProcessResult accepted = await Run(
            "baseline",
            "accept",
            "--approver",
            "fixture approver",
            "--report-sha256",
            hash,
            "--output",
            "json"
        );

        if (accepted.ExitCode != 0)
        {
            throw new InvalidOperationException(accepted.StandardError);
        }
    }

    /// <summary>Runs the real command composition in-process with captured writers and this workspace's scripted dependencies.</summary>
    internal async Task<ProcessResult> Run(params string[] arguments) => await RunWith(
        ControlledDependencies.Scripted(Git, Formatter),
        arguments
    );

    /// <summary>
    /// Runs the command as if the Git executable were missing: the real adapter receives a process runner that fails to
    /// start, so the production classification of that condition is what the command observes.
    /// </summary>
    internal async Task<ProcessResult> RunWithoutGit(params string[] arguments) =>
        await RunWith(
            ControlledDependencies.Scripted(Git, Formatter) with
            {
                Repository = null,
                Git = static (_, _) => throw new System.ComponentModel.Win32Exception("git not found"),
            },
            arguments
        );

    /// <summary>
    /// Runs an autonomous command with release discovery enabled, so the update policy reads its controlled <c>dotnet</c> and
    /// helper outcomes. The skip flag is removed from the invocation's variables, not left to the host environment.
    /// </summary>
    internal async Task<ProcessResult> RunFromSubdirectory(
        string relativeDirectory,
        HygieneDependencies dependencies,
        params string[] arguments
    ) =>
        await Invoke(
            dependencies,
            arguments,
            skipUpdate: true,
            Path.Combine(Root, relativeDirectory.Replace('/', Path.DirectorySeparatorChar))
        );

    internal async Task<ProcessResult> RunWithReleaseDiscovery(HygieneDependencies dependencies, params string[] arguments) =>
        await Invoke(dependencies, arguments, skipUpdate: false);

    /// <summary>Runs the command with explicitly supplied dependencies, for tests that replace one boundary.</summary>
    internal async Task<ProcessResult> RunWith(HygieneDependencies dependencies, params string[] arguments) =>
        await Invoke(dependencies, arguments, skipUpdate: true);

    private async Task<ProcessResult> Invoke(
        HygieneDependencies dependencies,
        string[] arguments,
        bool skipUpdate,
        string? workingDirectory = null
    )
    {
        using StringWriter standardOutput = new();
        using StringWriter standardError = new();
        CliInvocation host = CliInvocation.Host();

        Dictionary<string, string?> variables = new(host.Variables, StringComparer.OrdinalIgnoreCase)
        {
            ["DOTNET_HYGIENE_SKIP_UPDATE"] = skipUpdate ? "1" : null,
        };

        CliInvocation invocation = host with
        {
            Out = standardOutput,
            Error = standardError,
            WorkingDirectory = workingDirectory ?? Root,
            Dependencies = dependencies,
            Variables = variables,
        };

        int exitCode = await HygieneCommandLine.InvokeAsync(arguments, invocation);

        return new ProcessResult(exitCode, standardOutput.ToString(), standardError.ToString());
    }

    public void Dispose() => CliTestFiles.DeleteTree(Root);
}

/// <summary>The outcome of one in-process command invocation: exit code and the separated output streams.</summary>
internal sealed record ProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError
);

/// <summary>Deletes temporary fixture trees, clearing read-only attributes so Windows can remove them.</summary>
internal static class CliTestFiles
{
    internal static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        string[] directories = Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories)
            .OrderByDescending(
                directory => directory.Length
            )
            .ToArray();

        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
        }

        foreach (string directory in directories)
        {
            File.SetAttributes(directory, FileAttributes.Normal);
            Directory.Delete(directory, false);
        }

        File.SetAttributes(path, FileAttributes.Normal);
        Directory.Delete(path, false);
    }
}
