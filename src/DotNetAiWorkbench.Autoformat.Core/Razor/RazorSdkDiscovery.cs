using System.Diagnostics;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>The consumer-selected SDK identity: the version and the absolute base directory reported by `dotnet --info`.</summary>
internal sealed record RazorSdkIdentity(string Version, string BasePath)
{
    public override string ToString() => $"SDK {Version} at '{BasePath}'";
}

/// <summary>
/// Discovers the SDK that the consumer's command line selects, from the actual `dotnet --info` output of the repository root, with the
/// English UI language and no PATH mutation for the child process. The parse is fail-closed: a missing, duplicated or unverifiable Base
/// Path, a version disagreement, or a missing compiler/Roslyn file is a discovery failure, never a guess from the installed SDK listing.
/// </summary>
internal static class RazorSdkDiscovery
{
    /// <summary>Assemblies and files the adapter loads from the selected SDK, relative to its base directory.</summary>
    internal const string CompilerRelativePath = @"Sdks\Microsoft.NET.Sdk.Razor\source-generators\Microsoft.CodeAnalysis.Razor.Compiler.dll";
    internal const string UtilitiesRelativePath = @"Sdks\Microsoft.NET.Sdk.Razor\source-generators\Microsoft.AspNetCore.Razor.Utilities.Shared.dll";
    internal const string RoslynCoreRelativePath = @"Roslyn\bincore\Microsoft.CodeAnalysis.dll";
    internal const string RoslynCSharpRelativePath = @"Roslyn\bincore\Microsoft.CodeAnalysis.CSharp.dll";

    internal static RazorSdkIdentity Discover(ExecutionScope parent, string root)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("--info");
        // The child process alone is pinned to English output and kept from adding global tool directories to PATH; nothing persists.
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        start.Environment["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "false";
        ObservedProcessResult result = ObservedProcess.Run(parent, "dotnet.info", start);
        if (result.ExitCode != 0)
        {
            throw new EnvironmentException("dotnet --info failed while selecting the SDK for Razor formatting: " + result.StandardError.Trim());
        }

        return Parse(result.StandardOutput);
    }

    /// <summary>Parses the `.NET SDK` version and the unique `Runtime Environment` Base Path, then validates the SDK directory.</summary>
    internal static RazorSdkIdentity Parse(string output)
    {
        string? version = null;
        var basePaths = new List<string>();
        string section = string.Empty;
        foreach (string raw in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (raw.Length == 0) { continue; }
            // Section headers are unindented lines ending with a colon; key lines are indented.
            if (!char.IsWhiteSpace(raw[0]))
            {
                section = raw.TrimEnd();
                continue;
            }

            string line = raw.Trim();
            if (section == ".NET SDK:" && version is null && line.StartsWith("Version:", StringComparison.Ordinal))
            {
                version = line["Version:".Length..].Trim();
            }
            else if (section == "Runtime Environment:" && line.StartsWith("Base Path:", StringComparison.Ordinal))
            {
                basePaths.Add(line["Base Path:".Length..].Trim());
            }
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            throw new EnvironmentException("dotnet --info did not report the selected .NET SDK version; Razor formatting cannot select a compiler.");
        }

        if (basePaths.Count != 1)
        {
            throw new EnvironmentException($"dotnet --info reported {basePaths.Count} Base Path entries in the Runtime Environment; exactly one is required to select the Razor compiler.");
        }

        string basePath = basePaths[0].TrimEnd('\\', '/');
        if (!Path.IsPathFullyQualified(basePath) || !Directory.Exists(basePath))
        {
            throw new EnvironmentException($"The selected SDK Base Path is not an existing absolute directory: '{basePaths[0]}'.");
        }

        string leaf = Path.GetFileName(basePath);
        // A directory named by a version must name the version the SDK reported; a different leaf is a different installation layout.
        if (leaf.Length > 0 && char.IsDigit(leaf[0]) && !string.Equals(leaf, version, StringComparison.OrdinalIgnoreCase))
        {
            throw new EnvironmentException($"The selected SDK directory '{leaf}' does not match the reported SDK version '{version}'.");
        }

        var identity = new RazorSdkIdentity(version, basePath);
        RequireFile(identity, CompilerRelativePath);
        RequireFile(identity, UtilitiesRelativePath);
        RequireFile(identity, RoslynCoreRelativePath);
        RequireFile(identity, RoslynCSharpRelativePath);
        return identity;
    }

    private static void RequireFile(RazorSdkIdentity identity, string relative)
    {
        string full = Path.Combine(identity.BasePath, relative);
        if (!File.Exists(full))
        {
            throw new EnvironmentException($"The selected {identity} does not contain the required Razor file '{relative}'.");
        }
    }
}
