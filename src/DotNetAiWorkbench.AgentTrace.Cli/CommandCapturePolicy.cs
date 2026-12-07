using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>Command-capture mode for one repository. Fingerprint is the default; full stores command text on hook command starts only.</summary>
internal enum CommandCaptureMode
{
    Fingerprint,
    Full,
}

/// <summary>
/// Operator-local persistent command-capture policy (M0043). The settings file lives at the OS LocalApplicationData folder
/// (<c>DotNetAiWorkbench/agenttrace-settings.json</c>), never in a repository, so a checked-out repository cannot enable plaintext
/// capture by itself. A repository is matched by its canonical Git root; a missing file or entry means fingerprint. Malformed,
/// duplicate or unknown settings fail closed to fingerprint for ingestion and are refused for writing. Writes are serialized by
/// a settings-directory lock, replace the file atomically and preserve every unrelated entry and top-level property.
/// </summary>
internal static class CommandCapturePolicy
{
    public const int SchemaVersion = 1;
    public const string FileName = "agenttrace-settings.json";
    private const string LockName = "agenttrace-settings.lock";
    private const string ListName = "commandCapture";

    /// <summary>The installed default: the operator's LocalApplicationData folder. Tests pass an explicit disposable path instead.</summary>
    public static string DefaultPath() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DotNetAiWorkbench", FileName);

    /// <summary>Canonical absolute Git root: full path without a trailing separator (a drive root keeps its separator).</summary>
    public static string Canonical(string repositoryRoot)
    {
        string full = Path.GetFullPath(repositoryRoot);
        string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 0 || Path.GetPathRoot(full) == full ? full : trimmed;
    }

    /// <summary>Windows path semantics are case-insensitive; other platforms compare exactly.</summary>
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The effective mode for one repository. Any unusable settings produce fingerprint and a sanitized diagnostic; nothing is echoed.</summary>
    public static (CommandCaptureMode Mode, string? Warning) Effective(string settingsPath, string repositoryRoot)
    {
        try
        {
            string canonical = Canonical(repositoryRoot);
            foreach (Entry entry in Load(settingsPath).Entries)
            {
                if (PathComparer.Equals(Canonical(entry.Root), canonical))
                {
                    return (entry.Mode, null);
                }
            }

            return (CommandCaptureMode.Fingerprint, null);
        }
        catch (Exception error) when (error is TraceException or IOException or UnauthorizedAccessException)
        {
            return (CommandCaptureMode.Fingerprint, "AgentTrace command capture settings are unusable, so command text was not captured for this event; fingerprint only. Correct or remove the operator settings file.");
        }
    }

    /// <summary>Reads the settings without creating or changing anything. A missing file is an empty, valid policy.</summary>
    public static Settings Load(string settingsPath)
    {
        if (!File.Exists(settingsPath))
        {
            return new Settings(Array.Empty<Entry>());
        }

        string text = File.ReadAllText(settingsPath);
        return Parse(text).Settings;
    }

    /// <summary>
    /// Sets the mode for one canonical repository root. Full adds or keeps an entry; fingerprint removes it. Returns false, and
    /// touches nothing, when the stored policy already matches. Malformed existing settings are refused, never overwritten.
    /// </summary>
    public static bool Set(string settingsPath, string repositoryRoot, CommandCaptureMode mode)
    {
        string canonical = Canonical(repositoryRoot);
        if (mode == CommandCaptureMode.Fingerprint && !File.Exists(settingsPath))
        {
            return false;
        }

        string directory = Path.GetDirectoryName(settingsPath)!;
        Directory.CreateDirectory(directory);
        using FileStream _ = AcquireLock(directory);

        JsonObject document;
        if (File.Exists(settingsPath))
        {
            ParsedSettings parsed = Parse(File.ReadAllText(settingsPath));
            document = parsed.Document;
        }
        else
        {
            document = new JsonObject { ["schemaVersion"] = SchemaVersion, [ListName] = new JsonArray() };
        }

        JsonArray list = (JsonArray)document[ListName]!;
        int index = -1;
        for (int i = 0; i < list.Count; i++)
        {
            if (PathComparer.Equals(Canonical(list[i]!["repositoryRoot"]!.GetValue<string>()), canonical))
            {
                index = i;
                break;
            }
        }

        if (mode == CommandCaptureMode.Full)
        {
            if (index >= 0 && list[index]!["mode"]!.GetValue<string>() == ModeText(CommandCaptureMode.Full))
            {
                return false;
            }

            if (index >= 0)
            {
                list[index]!["mode"] = ModeText(CommandCaptureMode.Full);
            }
            else
            {
                list.Add(new JsonObject { ["repositoryRoot"] = canonical, ["mode"] = ModeText(CommandCaptureMode.Full) });
            }
        }
        else
        {
            if (index < 0)
            {
                return false;
            }

            list.RemoveAt(index);
        }

        WriteAtomically(settingsPath, document);
        return true;
    }

    private static string ModeText(CommandCaptureMode mode) => mode == CommandCaptureMode.Full ? "full" : "fingerprint";

    private static ParsedSettings Parse(string text)
    {
        const string malformed = "The AgentTrace command capture settings file is malformed; it must be a JSON object with schemaVersion 1 and a commandCapture array of exact repositoryRoot and mode entries.";
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new TraceException(malformed);
        }

        JsonObject document;
        try
        {
            document = JsonNode.Parse(text) as JsonObject ?? throw new TraceException(malformed);
        }
        catch (JsonException)
        {
            throw new TraceException(malformed);
        }

        if (document["schemaVersion"] is not JsonValue version || !version.TryGetValue(out int schema) || schema != SchemaVersion)
        {
            throw new TraceException("The AgentTrace command capture settings file uses an unsupported schema version; no change was made.");
        }

        if (document[ListName] is not JsonArray list)
        {
            throw new TraceException(malformed);
        }

        var entries = new List<Entry>();
        var seen = new HashSet<string>(PathComparer);
        foreach (JsonNode? node in list)
        {
            if (node is not JsonObject item || item.Count != 2 || item["repositoryRoot"] is not JsonValue rootValue || item["mode"] is not JsonValue modeValue
                || !rootValue.TryGetValue(out string? root) || !modeValue.TryGetValue(out string? mode) || string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            {
                throw new TraceException(malformed);
            }

            CommandCaptureMode parsed = mode switch
            {
                "full" => CommandCaptureMode.Full,
                "fingerprint" => CommandCaptureMode.Fingerprint,
                _ => throw new TraceException("The AgentTrace command capture settings file contains an unknown capture mode; only 'full' and 'fingerprint' are valid. Correct the file; nothing was changed.")
            };
            if (!seen.Add(Canonical(root)))
            {
                throw new TraceException("The AgentTrace command capture settings file contains a duplicate repository entry. Correct the file; nothing was changed.");
            }

            entries.Add(new Entry(root, parsed));
        }

        return new ParsedSettings(document, new Settings(entries));
    }

    private static FileStream AcquireLock(string directory)
    {
        string path = Path.Combine(directory, LockName);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt < 3000)
            {
                Thread.Sleep(20);
            }
        }
    }

    /// <summary>Same-directory temporary file followed by replacement: an interrupted write leaves the previous valid file intact.</summary>
    private static void WriteAtomically(string path, JsonObject document)
    {
        string directory = Path.GetDirectoryName(path)!;
        string temporary = Path.Combine(directory, "." + FileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temporary, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine, new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>One operator-local entry: the canonical root as written and its mode.</summary>
    internal sealed record Entry(string Root, CommandCaptureMode Mode);

    /// <summary>The validated policy.</summary>
    internal sealed record Settings(IReadOnlyList<Entry> Entries);

    private sealed record ParsedSettings(JsonObject Document, Settings Settings);
}
