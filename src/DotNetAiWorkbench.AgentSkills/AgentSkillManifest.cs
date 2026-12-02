using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DotNetAiWorkbench.AgentSkills;

/// <summary>
/// Small deterministic per-skill ownership record. It detects whether the installed <c>SKILL.md</c> is still the
/// content this tool last wrote; it is not an authorization token, registry or configuration layer.
/// </summary>
internal static class AgentSkillManifest
{
    /// <summary>The only supported manifest schema version.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Classifies the ownership record found beside a skill.</summary>
    public enum Kind
    {
        /// <summary>No manifest exists.</summary>
        Absent,

        /// <summary>The manifest names this tool and skill; its fingerprint is available.</summary>
        Owned,

        /// <summary>A manifest exists but names another owner, another skill, or is malformed.</summary>
        Unrecognized,
    }

    /// <summary>The result of reading a manifest.</summary>
    /// <param name="Status">The ownership classification.</param>
    /// <param name="SkillSha256">The recorded lowercase SHA-256 of the installed <c>SKILL.md</c>, when owned.</param>
    public readonly record struct State(Kind Status, string? SkillSha256);

    /// <summary>Reads and classifies the manifest at <paramref name="path"/>.</summary>
    /// <param name="skill">The skill that the manifest must name.</param>
    /// <param name="path">The manifest path inside the skill directory.</param>
    /// <returns>The ownership state.</returns>
    public static State Read(AgentSkillDefinition skill, string path)
    {
        AgentSkillFiles.EnsureNotRedirected(path);

        if (Directory.Exists(path))
        {
            return new State(Kind.Unrecognized, null);
        }

        if (!File.Exists(path))
        {
            return new State(Kind.Absent, null);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(AgentSkillFiles.ReadAllBytes(path));
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 4)
            {
                return new State(Kind.Unrecognized, null);
            }

            bool versionMatches = root.TryGetProperty("schemaVersion", out JsonElement version)
                && version.ValueKind == JsonValueKind.Number
                && version.TryGetInt32(out int number)
                && number == SchemaVersion;

            bool ownerMatches = root.TryGetProperty("owner", out JsonElement owner)
                && owner.ValueKind == JsonValueKind.String
                && owner.GetString() == skill.OwnerId;

            bool nameMatches = root.TryGetProperty("skill", out JsonElement name)
                && name.ValueKind == JsonValueKind.String
                && name.GetString() == skill.Name;

            string? fingerprint = root.TryGetProperty("skillSha256", out JsonElement sha)
                && sha.ValueKind == JsonValueKind.String
                ? sha.GetString()
                : null;

            if (versionMatches
                && ownerMatches
                && nameMatches
                && IsSha256(fingerprint))
            {
                return new State(Kind.Owned, fingerprint);
            }

            return new State(Kind.Unrecognized, null);
        }
        catch (JsonException)
        {
            return new State(Kind.Unrecognized, null);
        }
    }

    /// <summary>Serializes the manifest with fixed property order, LF newlines and no byte-order mark.</summary>
    /// <param name="skill">The skill being installed.</param>
    /// <param name="skillSha256">The lowercase SHA-256 of the canonical <c>SKILL.md</c> bytes.</param>
    /// <returns>The manifest UTF-8 bytes.</returns>
    public static byte[] Create(AgentSkillDefinition skill, string skillSha256) =>
        Encoding.UTF8.GetBytes(
            "{\n" +
            $"  \"schemaVersion\": {SchemaVersion},\n" +
            $"  \"owner\": \"{skill.OwnerId}\",\n" +
            $"  \"skill\": \"{skill.Name}\",\n" +
            $"  \"skillSha256\": \"{skillSha256}\"\n" +
            "}\n"
        );

    /// <summary>Computes the lowercase SHA-256 hex fingerprint of the given bytes.</summary>
    /// <param name="bytes">The bytes to hash.</param>
    /// <returns>The lowercase hexadecimal digest.</returns>
    public static string Sha256(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(
            character => character is (>= '0' and <= '9')
                or (>= 'a' and <= 'f')
        );
}
