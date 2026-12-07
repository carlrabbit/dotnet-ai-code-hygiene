using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetAiWorkbench.Launcher;

/// <summary>
/// Installation resolution for one launch (M0043). The installation root is the parent of the launcher's <c>bin</c> directory
/// and must carry the protocol-3 ownership marker. Ordinary invocations select the default channel pointer <c>active.json</c>.
/// A leading <c>--workbench-dev</c> argument (handled by <see cref="Program"/>) selects <c>dev.json</c> for that invocation only.
/// No Workbench or AgentTrace environment variable is read, so stale inherited values cannot redirect a launch. The selected
/// deployment's manifest must name this product's apphost, which must exist inside that deployment without reparse redirection.
/// There is no revision override and no fallback between channels. Nothing searches PATH, the repository or the source tree.
/// </summary>
internal static partial class Installation
{
    internal const string MarkerFileName = "workbench-installation.json";
    internal const string DefaultPointerFileName = "active.json";
    internal const string DevelopmentPointerFileName = "dev.json";
    internal const string ManifestFileName = "manifest.json";
    internal const string DeploymentsDirectoryName = "deployments";
    internal const string OwnerName = "DotNetAiWorkbench";

    /// <summary>
    /// Installation protocol carried by the ownership marker. It is the launcher compatibility contract, not a manifest schema.
    /// Protocol 3 launchers resolve the installation from their own location and read no Workbench environment variables.
    /// </summary>
    internal const int ProtocolVersion = 3;

    /// <summary>The previous launcher protocol, which read WORKBENCH_HOME and WORKBENCH_DEV. It is refused here and upgraded only by the explicit deploy upgrade.</summary>
    internal const int PreviousProtocolVersion = 2;

    /// <summary>Manifest and channel pointer schema.</summary>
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

    /// <summary>Resolves the product apphost for one launch. <paramref name="development"/> is true only for an explicit <c>--workbench-dev</c> invocation.</summary>
    internal static ProductLaunch Resolve(string? processPath, bool development)
    {
        string entryName = processPath is null ? "" : Path.GetFileNameWithoutExtension(processPath);
        if (processPath is null || !ProductKeys.TryGetValue(entryName, out string? product))
        {
            throw new LauncherException("this is not a workbench entrypoint name; run dotnet-autoformat, dotnet-hygiene or agenttrace from the installed bin directory.");
        }

        string bin = Path.GetDirectoryName(processPath)!;
        if (!string.Equals(Path.GetFileName(bin), "bin", StringComparison.OrdinalIgnoreCase))
        {
            throw new LauncherException("the launcher is not in an installation bin directory; start the installed launcher from the configured bin directory on PATH.");
        }

        string root = Path.GetDirectoryName(bin)!;
        RejectReparse(root);
        RejectReparse(bin);
        RequireProtocol(Path.Combine(root, MarkerFileName));

        (string channel, string pointerFileName) = SelectChannel(development);
        string deploymentId = ReadPointer(root, pointerFileName, channel);
        string deploymentDirectory = Path.Combine(root, DeploymentsDirectoryName, deploymentId);
        string manifestPath = Path.Combine(deploymentDirectory, ManifestFileName);
        if (!Directory.Exists(deploymentDirectory) || !File.Exists(manifestPath))
        {
            throw new LauncherException($"the {channel} deployment '{deploymentId}' is missing or incomplete. Redeploy that channel from a clean committed workbench checkout{DeployHint(channel)}.");
        }

        RejectReparse(deploymentDirectory);
        string executable = ManifestExecutable(manifestPath, deploymentId, product!, deploymentDirectory, channel);
        return new ProductLaunch(product!, deploymentId, channel, executable);
    }

    /// <summary>Ordinary invocations select the default channel; only the explicit development selector selects the development channel.</summary>
    internal static (string Channel, string PointerFileName) SelectChannel(bool development)
        => development ? ("development", DevelopmentPointerFileName) : ("default", DefaultPointerFileName);

    private static string DeployHint(string channel) => channel == "development" ? " with eng/deploy.ps1 -Dev" : " with eng/deploy.ps1";

    /// <summary>
    /// Protocol 3 is required. Protocol 2 is refused with the explicit in-place upgrade instruction; protocol 1 and foreign or
    /// malformed markers are refused with their own instructions. Nothing here modifies the installation.
    /// </summary>
    private static void RequireProtocol(string marker)
    {
        if (!File.Exists(marker))
        {
            throw new LauncherException("the installation has no workbench ownership marker. Run eng/deploy.ps1 with an installation root set by eng/setup.ps1 to a fresh or configured root.");
        }

        string? owner = null;
        int? protocol = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(marker));
            if (document.RootElement.TryGetProperty("owner", out JsonElement ownerElement) && ownerElement.ValueKind == JsonValueKind.String)
            {
                owner = ownerElement.GetString();
            }

            if (document.RootElement.TryGetProperty("schemaVersion", out JsonElement schema) && schema.ValueKind == JsonValueKind.Number && schema.TryGetInt32(out int version))
            {
                protocol = version;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            owner = null;
        }

        if (owner != OwnerName)
        {
            throw new LauncherException("the installation ownership marker is malformed or belongs to another tool. Correct the configured installation root or use a fresh root.");
        }

        if (protocol == PreviousProtocolVersion)
        {
            throw new LauncherException("this installation uses protocol 2 launchers, which read WORKBENCH_HOME and WORKBENCH_DEV. Run eng/deploy.ps1 -UpgradeLauncher from the clean committed checkout while no Workbench tool is running, then retry. Nothing was changed.");
        }

        if (protocol == 1)
        {
            throw new LauncherException("this installation uses protocol 1 (revision-pinning launchers) and is not upgraded in place. Deploy from a clean committed checkout to a new absent or empty installation root. Nothing was changed.");
        }

        if (protocol != ProtocolVersion)
        {
            throw new LauncherException("the installation uses an unsupported protocol. Use a new absent or empty installation root; nothing was changed.");
        }
    }

    /// <summary>Reads one channel pointer. Absence and invalidity are explicit; nothing falls back to the other channel.</summary>
    private static string ReadPointer(string root, string pointerFileName, string channel)
    {
        string pointer = Path.Combine(root, pointerFileName);
        if (!File.Exists(pointer))
        {
            throw new LauncherException(channel == "development"
                ? "--workbench-dev selects the development channel, but no development deployment exists. Run eng/deploy.ps1 -Dev from a clean committed workbench checkout, or run the command without --workbench-dev to use the default."
                : "no default deployment is selected. Run eng/deploy.ps1 from a clean committed workbench checkout.");
        }

        string? id = null;
        try
        {
            // Delete sharing lets an atomic replacement of the pointer proceed while a launcher reads the current copy.
            using FileStream stream = new(pointer, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new(stream);
            using JsonDocument document = JsonDocument.Parse(reader.ReadToEnd());
            if (document.RootElement.TryGetProperty("schemaVersion", out JsonElement schema) && schema.ValueKind == JsonValueKind.Number && schema.GetInt32() == SchemaVersion
                && document.RootElement.TryGetProperty("deploymentId", out JsonElement deployment) && deployment.ValueKind == JsonValueKind.String)
            {
                id = deployment.GetString();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            throw new LauncherException($"the {channel} deployment pointer is unreadable. Redeploy that channel from a clean committed checkout{DeployHint(channel)}.");
        }

        if (id is null || !DeploymentIdPattern().IsMatch(id))
        {
            throw new LauncherException($"the {channel} deployment pointer is invalid. Redeploy that channel from a clean committed checkout{DeployHint(channel)}.");
        }

        return id;
    }

    private static string ManifestExecutable(string manifestPath, string deploymentId, string product, string deploymentDirectory, string channel)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out JsonElement schema) || schema.ValueKind != JsonValueKind.Number || schema.GetInt32() != SchemaVersion
                || !root.TryGetProperty("deploymentId", out JsonElement id) || id.GetString() != deploymentId
                || !root.TryGetProperty("products", out JsonElement products) || products.ValueKind != JsonValueKind.Object)
            {
                throw new LauncherException($"the {channel} deployment '{deploymentId}' has an invalid manifest. Redeploy that channel from a known good committed checkout.");
            }

            foreach (string key in RequiredProductKeys)
            {
                if (!products.TryGetProperty(key, out _))
                {
                    throw new LauncherException($"the {channel} deployment '{deploymentId}' does not provide the {key} product. Redeploy that channel from a known good committed checkout.");
                }
            }

            string relative = products.GetProperty(product).GetString() ?? "";
            return ResolveInside(deploymentDirectory, relative, deploymentId, product, channel);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            throw new LauncherException($"the {channel} deployment '{deploymentId}' has an unreadable manifest. Redeploy that channel from a known good committed checkout.");
        }
    }

    /// <summary>Combines a manifest-relative path with the deployment directory only when it stays inside it and names a real, non-redirected file.</summary>
    private static string ResolveInside(string deploymentDirectory, string relative, string deploymentId, string product, string channel)
    {
        bool unsafeShape = relative.Length == 0 || Path.IsPathRooted(relative) || relative.Contains(':') || relative.Contains('\\')
            || relative.Split('/').Any(segment => segment is "" or "." or "..");
        if (unsafeShape)
        {
            throw new LauncherException($"the {channel} deployment '{deploymentId}' names an unsafe {product} executable path. Redeploy that channel from a known good committed checkout.");
        }

        string full = Path.GetFullPath(Path.Combine(deploymentDirectory, relative.Replace('/', Path.DirectorySeparatorChar)));
        string prefix = Path.GetFullPath(deploymentDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            throw new LauncherException($"the {channel} deployment '{deploymentId}' does not contain the {product} apphost it declares. Redeploy that channel from a known good committed checkout.");
        }

        RejectReparse(Path.GetDirectoryName(full)!);
        RejectReparse(full);
        return full;
    }

    /// <summary>Rejects junctions, symbolic links and other reparse redirections in a managed installation path.</summary>
    private static void RejectReparse(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) { return; }
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new LauncherException("an installation path is a junction or symbolic link. Use a plain local directory for the installation root.");
        }
    }
}
