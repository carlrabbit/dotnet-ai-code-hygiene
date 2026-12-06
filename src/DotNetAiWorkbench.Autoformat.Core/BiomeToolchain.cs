using System.Runtime.InteropServices;
using System.Text.Json;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>The resolved, repository-local native Biome executable and its verified version.</summary>
public sealed record BiomeTool(string Executable, string Version);

/// <summary>
/// Resolves the project-local Biome native executable from the installed root package. There is no PATH, shim, downloaded, global or
/// BIOME_BINARY fallback, and Bun is never invoked as the formatter. Any layout that is not exactly the expected one fails before mutation.
/// </summary>
public static class BiomeToolchain
{
    /// <summary>Resolves and verifies the executable for the root, or throws an actionable repair instruction.</summary>
    public static BiomeTool Resolve(string root) => Resolve(root, OperatingSystem.IsWindows(), RuntimeInformation.OSArchitecture);

    internal static BiomeTool Resolve(string root, bool windows, Architecture architecture)
    {
        if (!windows)
        {
            throw new ProductException("Biome integration in this release supports Windows x64 and arm64 only. No changes were made.");
        }

        string arch = architecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => throw new ProductException($"Biome integration supports Windows x64 and arm64 only, not {architecture}. No changes were made.")
        };

        string rootManifest = Path.Combine(root, "package.json");
        string declared = ReadDeclaredVersion(rootManifest);
        string coreVersion = ReadPackageVersion(Path.Combine(root, "node_modules", "@biomejs", "biome", "package.json"));
        string platformDirectory = Path.Combine(root, "node_modules", "@biomejs", $"cli-win32-{arch}");
        string platformVersion = ReadPackageVersion(Path.Combine(platformDirectory, "package.json"));
        string executable = Path.Combine(platformDirectory, "biome.exe");

        if (!File.Exists(executable))
        {
            throw Missing($"the native platform package '@biomejs/cli-win32-{arch}' with biome.exe is not installed");
        }

        if (coreVersion != platformVersion || declared != coreVersion)
        {
            throw Missing($"the root package manifest ({declared}), the '@biomejs/biome' package ({coreVersion}) and the native platform package ({platformVersion}) do not agree");
        }

        if (!IsSupported(coreVersion))
        {
            throw Missing($"Biome {coreVersion} is not a supported version (2.6.x with patch 10 or later)");
        }

        return new BiomeTool(executable, coreVersion);
    }

    /// <summary>Supported stable versions: 2.6.x with patch 10 or later, no prerelease suffix.</summary>
    internal static bool IsSupported(string version)
    {
        string[] parts = version.Split('.');
        return parts.Length == 3
            && parts[0] == "2" && parts[1] == "6"
            && int.TryParse(parts[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int patch)
            && patch >= 10;
    }

    private static ProductException Missing(string reason) =>
        new($"Biome cannot run: {reason}. Install the exact supported version in the repository root with `{BiomePolicy.InstallInstruction}`, then retry. Autoformat never installs, downloads or invokes Bun for formatting. No changes were made.");

    private static string ReadDeclaredVersion(string manifest)
    {
        if (!File.Exists(manifest)) { throw Missing("the root package.json is missing"); }
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifest));
        foreach (string section in new[] { "devDependencies", "dependencies" })
        {
            if (document.RootElement.TryGetProperty(section, out JsonElement dependencies)
                && dependencies.ValueKind == JsonValueKind.Object
                && dependencies.TryGetProperty(BiomePolicy.PackageName, out JsonElement value)
                && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() ?? string.Empty;
            }
        }

        throw Missing("the root package.json does not declare '@biomejs/biome'");
    }

    private static string ReadPackageVersion(string manifest)
    {
        if (!File.Exists(manifest)) { throw Missing($"'{Path.GetRelativePath(Path.GetDirectoryName(Path.GetDirectoryName(manifest)!)!, manifest).Replace('\\', '/')}' is missing (the isolated or incomplete layout has no root package)"); }
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifest));
        return document.RootElement.TryGetProperty("version", out JsonElement version) && version.ValueKind == JsonValueKind.String
            ? version.GetString() ?? string.Empty
            : throw Missing($"'{manifest}' has no version");
    }
}
