using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetAiWorkbench.BuildInfo;

/// <summary>
/// Read-only provenance of the running workbench product. Deployment binds the deployment ID, full source revision and
/// clean-source state into each product assembly as assembly metadata (see DotNetAiWorkbench.BuildInfo.projitems), so the
/// answer comes from the executing assembly rather than from PATH, an environment label or a manifest. Ordinary builds carry
/// no deployment identity: their deploymentId and sourceRevision are null and sourceState is 'unknown'. Nothing here reads
/// or reports a machine path.
/// </summary>
internal static class BuildInformation
{
    /// <summary>The planner-authored root-help pointer shared by every workbench CLI (AGENT-HELP, M0039).</summary>
    internal const string HelpPointer =
        "Local workbench setup and development deployment: https://github.com/carlrabbit/dotnet-ai-code-hygiene#local-workbench-setup\n" +
        "Use --build-info to identify the running build. Workbench updates are explicit operator actions; tools do not update themselves.";

    /// <summary>Help text of the shared <c>--build-info</c> option.</summary>
    internal const string BuildInfoDescription = "Print the running tool's version, source revision and deployment identity as JSON.";

    private const string DeploymentIdKey = "WorkbenchDeploymentId";
    private const string SourceRevisionKey = "WorkbenchSourceRevision";
    private const string SourceStateKey = "WorkbenchSourceState";

    /// <summary>The scalar effective SemVer of the executing product, without build metadata; the same value as <c>--version</c>.</summary>
    internal static string Version(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    /// <summary>Source revision embedded into the running product, or null when unavailable.</summary>
    internal static string? SourceRevision(Assembly assembly) => Metadata(assembly, SourceRevisionKey);

    /// <summary>Deployment identity embedded into the running product, or null for an ordinary build.</summary>
    internal static string? DeploymentId(Assembly assembly) => Metadata(assembly, DeploymentIdKey);

    /// <summary>The JSON build-info document (indented, camelCase, no other stdout) for one product.</summary>
    internal static string Json(string tool, Assembly assembly, bool nativeAot = false)
    {
        string? deploymentId = DeploymentId(assembly);
        string? sourceRevision = SourceRevision(assembly);
        bool verified = deploymentId is not null && sourceRevision is not null && Metadata(assembly, SourceStateKey) == "clean";
        return JsonSerializer.Serialize(
            new BuildInfoDocument(tool, Version(assembly), sourceRevision, deploymentId, verified ? "clean" : "unknown", nativeAot),
            BuildInfoJsonContext.Default.BuildInfoDocument
        );
    }

    private static string? Metadata(Assembly assembly, string key)
    {
        string? value = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(attribute => attribute.Key == key)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

internal sealed record BuildInfoDocument(
    string Tool,
    string Version,
    string? SourceRevision,
    string? DeploymentId,
    string SourceState,
    bool NativeAot
);

[System.Text.Json.Serialization.JsonSourceGenerationOptions(
    PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true
)]
[System.Text.Json.Serialization.JsonSerializable(typeof(BuildInfoDocument))]
internal partial class BuildInfoJsonContext : JsonSerializerContext { }
