namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The C# formatting seed. Explicit initialization creates an ordinary root .editorconfig only when none exists: the current default mechanical
/// options plus the explicit compatible values of <see cref="CSharpCompatibility"/>. An existing .editorconfig, including an empty, customized or
/// historical one, is preserved byte-for-byte. No managed markers, structural conformity or project evaluation participate.
/// </summary>
public static class AutoformatPolicy
{
    /// <summary>The SDK style diagnostics applied by normalize. IDE0004 and IDE0005 are retired and never selected.</summary>
    public static IReadOnlyList<string> ApprovedDiagnostics => AutoformatPortfolio.SdkDiagnosticIds;

    /// <summary>
    /// The ordinary default recommendations of the seed. They are overridable project preferences, not enforced settings; the retired IDE0004 and
    /// IDE0005 severities are never written.
    /// </summary>
    private static readonly (string Key, string Value)[] DefaultOptions =
    [
        ("indent_style", "space"), ("indent_size", "4"), ("dotnet_sort_system_directives_first", "true"),
        ("dotnet_separate_import_directive_groups", "false"), ("csharp_prefer_braces", "true"),
        ("csharp_preferred_modifier_order", "public,private,protected,internal,file,static,extern,new,virtual,abstract,sealed,override,readonly,unsafe,required,volatile,async"),
        ("dotnet_style_require_accessibility_modifiers", "always"), ("csharp_style_implicit_object_creation_when_type_is_apparent", "true"),
        ("csharp_prefer_simple_default_expression", "true"), ("dotnet_style_coalesce_expression", "true"),
        ("dotnet_style_prefer_inferred_tuple_names", "true"), ("dotnet_style_prefer_inferred_anonymous_type_member_names", "true"),
        ("dotnet_diagnostic.IDE0011.severity", "error"), ("dotnet_diagnostic.IDE0034.severity", "warning"),
        ("dotnet_diagnostic.IDE0036.severity", "warning"), ("dotnet_diagnostic.IDE0040.severity", "error"),
        ("dotnet_diagnostic.IDE0037.severity", "warning"), ("dotnet_diagnostic.IDE0090.severity", "warning"),
        ("csharp_preserve_single_line_statements", "false"), ("csharp_preserve_single_line_blocks", "false"),
        ("csharp_new_line_before_members_in_anonymous_types", "true")
    ];

    /// <summary>The seed body: the default options, then the compatible values of the inventory whose keys the defaults do not already write.</summary>
    internal static IReadOnlyList<(string Key, string Value)> SeedOptions { get; } = DefaultOptions
        .Concat(CSharpCompatibility.SeedValues.Where(seed => !DefaultOptions.Any(option => option.Key == seed.Key)))
        .ToArray();

    /// <summary>
    /// The complete seed text: the root cutoff, the [*.cs] section and the seed options, in the platform-native newline (CRLF on Windows, LF elsewhere).
    /// The seed carries no end_of_line setting, so the file is portable across consumer platforms.
    /// </summary>
    internal static string SeedText
    {
        get
        {
            string newline = Environment.NewLine;
            return "root = true" + newline + newline + "[*.cs]" + newline
                + string.Join(newline, SeedOptions.Select(option => option.Key + " = " + option.Value)) + newline;
        }
    }

    /// <summary>The outcome of establishing the seed.</summary>
    public enum PolicyInitialization
    {
        /// <summary>A root .editorconfig already exists; nothing was written.</summary>
        Ready,
        /// <summary>No root .editorconfig existed; the seed was created.</summary>
        Created
    }

    /// <summary>Creates the seed when no root .editorconfig exists; otherwise returns <see cref="PolicyInitialization.Ready"/> without reading or changing it.</summary>
    public static PolicyInitialization Initialize(string root, Action? beforeReplace = null)
    {
        root = Path.GetFullPath(root);
        string path = Path.Combine(root, ".editorconfig");
        if (Directory.Exists(path))
        {
            throw new ProductException(".editorconfig is a directory; no changes were made.");
        }

        // A symbolic link or junction at the target is never followed, even when it dangles or points inside the repository.
        if (AutoformatGit.ReachesReparsePoint(root, path))
        {
            throw new ProductException(".editorconfig is a symbolic link or junction and is not followed; no changes were made.");
        }

        if (File.Exists(path))
        {
            // An existing file is the project's configuration, whatever its content; it is never read, repaired or replaced here.
            return PolicyInitialization.Ready;
        }

        string temporary = path + ".autoformat-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(new System.Text.UTF8Encoding(false).GetBytes(SeedText));
                stream.Flush(true);
            }

            beforeReplace?.Invoke();
            // Publication never replaces a file: a configuration another writer created since the check is refused, not overwritten.
            if (File.Exists(path))
            {
                throw new ProductException(".editorconfig was created concurrently during Autoformat initialization; no changes were written.");
            }

            File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

        return PolicyInitialization.Created;
    }

    /// <summary>Creates the seed when no root .editorconfig exists. Returns whether it was created.</summary>
    public static bool EnsureInitialized(string root) => EnsureInitialized(root, null);

    /// <summary>Creates the seed when no root .editorconfig exists, with a test seam before publication. Returns whether it was created.</summary>
    public static bool EnsureInitialized(string root, Action? beforeReplace) => Initialize(root, beforeReplace) == PolicyInitialization.Created;
}
