using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetAiWorkbench.Launcher;

/// <summary>
/// Installation resolution for one launch (M0038). The installation root is the parent of the launcher's <c>bin</c> directory
/// and must carry the workbench ownership marker. A complete deployment is selected by a validated <c>WORKBENCH_REVISION</c>
/// session override, otherwise by <c>active.json</c>. The chosen deployment's manifest must name this product's apphost,
/// which must exist inside that deployment without reparse redirection. Every failure is explicit; nothing searches PATH,
/// the repository or the source tree.
/// </summary>
internal static partial class Installation
{
    internal const string MarkerFileName = "workbench-installation.json";
    internal const string ActivePointerFileName = "active.json";
    internal const string ManifestFileName = "manifest.json";
    internal const string DeploymentsDirectoryName = "deployments";
    internal const int SchemaVersion = 1;

    /// <summary>Fixed mapping from the apphost file name to the product key of the deployment manifest.</summary>
    private static readonly IReadOnlyDictionary<string, string> ProductKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["dotnet-autoformat"] = "autoformat",
        ["dotnet-hygiene"] = "hygiene",
        ["agenttrace"] = "agenttrace",
    };

    private static readonly string[] RequiredProductKeys = ["autoformat", "hygiene", "agenttrace"];

    /// <summary>Deployment IDs are a full lowercase Git SHA, a UTC timestamp and a unique suffix: a safe ASCII path segment.</summary>
    [GeneratedRegex("^[0-9a-f]{40}-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}$", RegexOptions.CultureInvariant)]
    internal static partial Regex DeploymentIdPattern();

    internal static ProductLaunch Resolve(string? processPath, string? workbenchHome, string? revisionOverride)
    {
        string entryName = processPath is null ? "" : Path.GetFileNameWithoutExtension(processPath);
        if (processPath is null || !ProductKeys.TryGetValue(entryName, out string? product))
        {
            throw new LauncherException("this is not a workbench entrypoint name; run dotnet-autoformat, dotnet-hygiene or agenttrace from the installed bin directory.");
        }

        string bin = Path.GetDirectoryName(processPath)!;
        if (!string.Equals(Path.GetFileName(bin), "bin", StringComparison.OrdinalIgnoreCase))
        {
            throw new LauncherException("the launcher is not in an installation bin directory; use the configured WORKBENCH_HOME\\bin launcher.");
        }

        string root = Path.GetDirectoryName(bin)!;
        RejectReparse(root);
        RejectReparse(bin);
        string marker = Path.Combine(root, MarkerFileName);
        if (!File.Exists(marker) || !ReadSchema(marker))
        {
            throw new LauncherException("the installation has no valid workbench ownership marker. Run eng/deploy.ps1 with WORKBENCH_HOME set to this installation, or repair the configured root.");
        }

        if (!string.IsNullOrEmpty(workbenchHome) && !SameDirectory(workbenchHome, root))
        {
            throw new LauncherException("WORKBENCH_HOME does not name the installation that contains this launcher. Set it to the configured root or start the matching launcher; no fallback is used.");
        }

        (string deploymentId, string selection) = SelectRevision(root, revisionOverride);
        string deploymentDirectory = Path.Combine(root, DeploymentsDirectoryName, deploymentId);
        string manifestPath = Path.Combine(deploymentDirectory, ManifestFileName);
        if (!Directory.Exists(deploymentDirectory) || !File.Exists(manifestPath))
        {
            throw new LauncherException($"deployment '{deploymentId}' is missing or incomplete ({selection}). Select a complete deployment with eng/use.ps1 -Revision or eng/activate.ps1 -Revision.");
        }

        RejectReparse(deploymentDirectory);
        string executable = ManifestExecutable(manifestPath, deploymentId, product!, deploymentDirectory);
        return new ProductLaunch(product!, deploymentId, selection, executable);
    }

    private static (string DeploymentId, string Selection) SelectRevision(string root, string? revisionOverride)
    {
        if (!string.IsNullOrEmpty(revisionOverride))
        {
            if (!DeploymentIdPattern().IsMatch(revisionOverride))
            {
                throw new LauncherException("WORKBENCH_REVISION is not a deployment ID. Use eng/use.ps1 -Revision with a complete deployment ID, or -Clear.");
            }

            return (revisionOverride, "session override WORKBENCH_REVISION");
        }

        string pointer = Path.Combine(root, ActivePointerFileName);
        string? active = null;
        try
        {
            if (File.Exists(pointer))
            {
                // Delete sharing lets an atomic replacement of the pointer proceed while a launcher reads the current copy.
                using FileStream stream = new(pointer, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using StreamReader reader = new(stream);
                using JsonDocument document = JsonDocument.Parse(reader.ReadToEnd());
                if (document.RootElement.TryGetProperty("schemaVersion", out JsonElement schema) && schema.ValueKind == JsonValueKind.Number && schema.GetInt32() == SchemaVersion
                    && document.RootElement.TryGetProperty("deploymentId", out JsonElement id) && id.ValueKind == JsonValueKind.String)
                {
                    active = id.GetString();
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            throw new LauncherException("the active deployment pointer is unreadable. Activate a complete deployment with eng/activate.ps1 -Revision.");
        }

        if (active is null || !DeploymentIdPattern().IsMatch(active))
        {
            throw new LauncherException("no active deployment is selected. Activate a complete deployment with eng/activate.ps1 -Revision, or pin one for this session with eng/use.ps1 -Revision.");
        }

        return (active, "active pointer");
    }

    private static string ManifestExecutable(string manifestPath, string deploymentId, string product, string deploymentDirectory)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out JsonElement schema) || schema.ValueKind != JsonValueKind.Number || schema.GetInt32() != SchemaVersion
                || !root.TryGetProperty("deploymentId", out JsonElement id) || id.GetString() != deploymentId
                || !root.TryGetProperty("products", out JsonElement products) || products.ValueKind != JsonValueKind.Object)
            {
                throw new LauncherException($"deployment '{deploymentId}' has an invalid manifest. Select a known good complete deployment.");
            }

            foreach (string key in RequiredProductKeys)
            {
                if (!products.TryGetProperty(key, out _))
                {
                    throw new LauncherException($"deployment '{deploymentId}' does not provide the {key} product. Select a known good complete deployment.");
                }
            }

            string relative = products.GetProperty(product).GetString() ?? "";
            string executable = ResolveInside(deploymentDirectory, relative, deploymentId, product);
            return executable;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            throw new LauncherException($"deployment '{deploymentId}' has an unreadable manifest. Select a known good complete deployment.");
        }
    }

    /// <summary>Combines a manifest-relative path with the deployment directory only when it stays inside it and names a real, non-redirected file.</summary>
    private static string ResolveInside(string deploymentDirectory, string relative, string deploymentId, string product)
    {
        bool unsafeShape = relative.Length == 0 || Path.IsPathRooted(relative) || relative.Contains(':') || relative.Contains('\\')
            || relative.Split('/').Any(segment => segment is "" or "." or "..");
        if (unsafeShape)
        {
            throw new LauncherException($"deployment '{deploymentId}' names an unsafe {product} executable path. Select a known good complete deployment.");
        }

        string full = Path.GetFullPath(Path.Combine(deploymentDirectory, relative.Replace('/', Path.DirectorySeparatorChar)));
        string prefix = Path.GetFullPath(deploymentDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            throw new LauncherException($"deployment '{deploymentId}' does not contain the {product} apphost it declares. Select a known good complete deployment.");
        }

        RejectReparse(Path.GetDirectoryName(full)!);
        RejectReparse(full);
        return full;
    }

    private static bool ReadSchema(string path)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.TryGetProperty("schemaVersion", out JsonElement schema) && schema.ValueKind == JsonValueKind.Number && schema.GetInt32() == SchemaVersion;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    private static bool SameDirectory(string configured, string root)
    {
        if (!Path.IsPathFullyQualified(configured))
        {
            throw new LauncherException("WORKBENCH_HOME must be an absolute local path.");
        }

        string left = Path.GetFullPath(configured).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string right = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Rejects junctions, symbolic links and other reparse redirections in a managed installation path.</summary>
    private static void RejectReparse(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) { return; }
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new LauncherException("an installation path is a junction or symbolic link. Use a plain local directory for WORKBENCH_HOME.");
        }
    }
}
