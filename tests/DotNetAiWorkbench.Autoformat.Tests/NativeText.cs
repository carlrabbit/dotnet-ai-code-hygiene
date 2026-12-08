namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// Fixture text with the platform-native line ending, as the tools write it. Git-backed fixtures are therefore policy-compliant: the working tree
/// is CRLF on Windows, and the repository's effective core.autocrlf stores the index as LF. Content assertions read text with line endings
/// normalized to LF, so they compare semantics; line-ending policy and byte oracles assert the native bytes directly.
/// </summary>
internal static class NativeText
{
    /// <summary>The text with every line break converted to the platform-native newline.</summary>
    internal static string Convert(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", Environment.NewLine, StringComparison.Ordinal);

    internal static void WriteAllText(string path, string text) => File.WriteAllText(path, Convert(text));

    internal static Task WriteAllTextAsync(string path, string text) => File.WriteAllTextAsync(path, Convert(text));

    internal static void AppendAllText(string path, string text) => File.AppendAllText(path, Convert(text));

    /// <summary>The file's text with CRLF converted to LF, for content assertions.</summary>
    internal static string ReadAllTextLf(string path) => File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);

    internal static async Task<string> ReadAllTextLfAsync(string path) => (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The fixture repository's effective core.autocrlf: true on Windows (CRLF working tree, LF index), input elsewhere.</summary>
    internal static string GitAutocrlf => OperatingSystem.IsWindows() ? "true" : "input";
}
