using System.Reflection;
using System.Text;

namespace DotNetAiWorkbench.AgentSkills;

/// <summary>
/// One tool-owned portable Agent Skill. Its content is the exact canonical <c>SKILL.md</c> byte sequence
/// embedded in the owning executable, and the same bytes back both <c>skill show</c> and <c>skill sync</c>.
/// </summary>
public sealed class AgentSkillDefinition
{
    private readonly byte[] _content;

    private AgentSkillDefinition(
        string ownerId,
        string name,
        byte[] content
    )
    {
        OwnerId = ownerId;
        Name = name;
        _content = content;
    }

    /// <summary>Gets the stable identifier of the owning tool, recorded in the ownership manifest.</summary>
    public string OwnerId
    {
        get;
    }

    /// <summary>Gets the skill directory name, which equals the frontmatter <c>name</c>.</summary>
    public string Name
    {
        get;
    }

    /// <summary>Gets the exact canonical <c>SKILL.md</c> UTF-8 bytes, including frontmatter.</summary>
    public ReadOnlyMemory<byte> Content => _content;

    /// <summary>Loads the canonical skill from an embedded resource and validates its portable frontmatter.</summary>
    /// <param name="assembly">The owning executable's assembly.</param>
    /// <param name="resourceName">The manifest resource name, as declared by the owning project.</param>
    /// <param name="ownerId">The stable owning tool identifier.</param>
    /// <param name="name">The skill directory name and required frontmatter name.</param>
    /// <returns>The validated definition.</returns>
    public static AgentSkillDefinition FromEmbeddedResource(
        Assembly assembly,
        string resourceName,
        string ownerId,
        string name
    )
    {
        using Stream stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded Agent Skill resource '{resourceName}' is missing.");

        using MemoryStream buffer = new();

        stream.CopyTo(buffer);
        return Create(ownerId, name, buffer.ToArray());
    }

    /// <summary>Creates a definition from canonical bytes after validating the portable Agent Skills subset.</summary>
    /// <param name="ownerId">The stable owning tool identifier.</param>
    /// <param name="name">The skill directory name and required frontmatter name.</param>
    /// <param name="content">The exact canonical <c>SKILL.md</c> bytes.</param>
    /// <returns>The validated definition.</returns>
    public static AgentSkillDefinition Create(
        string ownerId,
        string name,
        byte[] content
    )
    {
        ArgumentNullException.ThrowIfNull(content);

        if (!IsValidIdentifier(ownerId))
        {
            throw new ArgumentException(
                $"Owner identifier '{ownerId}' must be lowercase ASCII letters, digits and single hyphens.",
                nameof(ownerId)
            );
        }

        if (!IsValidIdentifier(name))
        {
            throw new ArgumentException(
                $"Skill name '{name}' must be 1-64 lowercase ASCII letters, digits and single hyphens.",
                nameof(name)
            );
        }

        ValidateFrontmatter(name, content);
        return new AgentSkillDefinition(ownerId, name, content);
    }

    /// <summary>Checks the lowercase, hyphenated identifier form required for owners and skill directory names.</summary>
    /// <param name="value">The candidate identifier.</param>
    /// <returns><see langword="true"/> when the value is a valid portable identifier.</returns>
    public static bool IsValidIdentifier(string value)
    {
        if (value.Length is 0 or > 64
            || value[0] == '-'
            || value[^1] == '-')
        {
            return false;
        }

        bool previousHyphen = false;

        foreach (char character in value)
        {
            if (character == '-')
            {
                if (previousHyphen)
                {
                    return false;
                }

                previousHyphen = true;
                continue;
            }

            previousHyphen = false;

            if (character is not (
                (>= 'a' and <= 'z')
                or (>= '0' and <= '9')
            ))
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateFrontmatter(string name, byte[] content)
    {
        string text;

        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(
                content
            );
        }
        catch (DecoderFallbackException)
        {
            throw new ArgumentException("Agent Skill content must be valid UTF-8 without a byte-order mark.");
        }

        string[] lines = text.Split('\n');

        if (lines.Length < 3 || lines[0].TrimEnd('\r') != "---")
        {
            throw new ArgumentException("Agent Skill content must begin with YAML frontmatter.");
        }

        string? declaredName = null, description = null;
        bool closed = false;

        for (int index = 1; index < lines.Length && !closed; index++)
        {
            string line = lines[index].TrimEnd('\r');

            if (line == "---")
            {
                closed = true;
                continue;
            }

            int colon = line.IndexOf(':', StringComparison.Ordinal);

            if (colon <= 0)
            {
                continue;
            }

            string key = line[..colon], value = line[(colon + 1)..].Trim();

            if (key == "name")
            {
                declaredName = value;
            }
            else if (key == "description")
            {
                description = value;
            }
        }

        if (!closed)
        {
            throw new ArgumentException("Agent Skill frontmatter must be closed by a '---' line.");
        }

        if (declaredName != name)
        {
            throw new ArgumentException($"Agent Skill frontmatter name must equal '{name}'.");
        }

        if (string.IsNullOrWhiteSpace(description) || description.Length > 1024)
        {
            throw new ArgumentException(
                "Agent Skill frontmatter requires a non-empty description of at most 1024 characters."
            );
        }
    }
}
