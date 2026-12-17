using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAiWorkbench.AgentTrace;

internal enum CommandCaptureMode
{
    Fingerprint,
    Full
}

internal sealed record RepositoryPolicy(string Provider, string? Identifier, string StorePath, CommandCaptureMode CaptureMode);

/// <summary>Central operator-owned store mappings and durable native session routes.</summary>
internal static class AgentTraceSettings
{
    private const int Schema = 2;
    private const int RouteSchema = 1;
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DotNetAiWorkbench", "agenttrace-settings.json");
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static RepositoryPolicy ReadRepository(string root, string? settingsPath = null)
    {
        string file = Path.Combine(root, ".agenttrace.json");
        string provider = "jsonl", configuredPath = Path.Combine(".agenttrace", "sessions");
        string? identifier = null;
        CommandCaptureMode capture = CommandCaptureMode.Fingerprint;
        if (File.Exists(file))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
                JsonElement e = doc.RootElement;
                if (e.ValueKind != JsonValueKind.Object || e.GetProperty("schemaVersion").GetInt32() != Schema)
                {
                    throw new TraceException(".agenttrace.json must use schemaVersion 2.");
                }
                ValidateProperties(e, "schemaVersion", "storage", "capture");
                JsonElement storage = e.GetProperty("storage");
                provider = storage.GetProperty("provider").GetString() ?? "";
                if (provider == "sqlite")
                {
                    ValidateProperties(storage, "provider", "identifier");
                    identifier = storage.GetProperty("identifier").GetString();
                    if (!ValidIdentifier(identifier))
                    {
                        throw new TraceException("SQLite storage requires an identifier containing only letters, digits, dot, underscore or hyphen.");
                    }
                }
                else if (provider == "jsonl")
                {
                    ValidateProperties(storage, "provider", "path");
                    if (storage.TryGetProperty("path", out JsonElement path))
                    {
                        configuredPath = path.GetString() ?? "";
                    }
                }
                else
                {
                    throw new TraceException(".agenttrace.json storage.provider must be 'sqlite' or 'jsonl'.");
                }

                if (e.TryGetProperty("capture", out JsonElement c))
                {
                    ValidateProperties(c, "commandCapture");
                    if (c.TryGetProperty("commandCapture", out JsonElement captureSetting))
                    {
                        string? mode = captureSetting.GetString();
                        capture = mode switch { "fingerprint" => CommandCaptureMode.Fingerprint, "full" => CommandCaptureMode.Full, _ => throw new TraceException("capture.commandCapture must be 'fingerprint' or 'full'.") };
                    }
                }
            }
            catch (TraceException)
            {
                throw;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IOException or ArgumentException or NotSupportedException)
            {
                throw new TraceException("Invalid .agenttrace.json; expected schemaVersion 2 with valid storage and capture settings.");
            }
        }

        if (provider == "sqlite")
        {
            CentralSettings settings = Load(settingsPath);
            if (!settings.Locations.TryGetValue(identifier!, out string? location))
            {
                throw new TraceException($"No SQLite location is mapped for identifier '{identifier}'. Run 'agenttrace config storage set {identifier} <absolute-local-file>'.");
            }
            return new RepositoryPolicy(provider, identifier, NormalizeDatabasePath(location, settingsPath), capture);
        }

        if (Path.IsPathFullyQualified(configuredPath))
        {
            throw new TraceException("JSONL storage path must be relative to the repository root.");
        }
        string full = Path.GetFullPath(Path.Combine(root, configuredPath));
        if (!IsWithin(full, root))
        {
            throw new TraceException("JSONL storage path must stay inside the repository root.");
        }
        return new RepositoryPolicy(provider, null, full, capture);
    }

    public static string ResolveSettingsPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return DefaultPath;
        }
        if (!Path.IsPathFullyQualified(path))
        {
            throw new TraceException("--settings must be an absolute file path.");
        }
        return Path.GetFullPath(path);
    }

    public static CentralSettings Load(string? path = null)
    {
        string settingsPath = ResolveSettingsPath(path);
        if (!File.Exists(settingsPath))
        {
            return new CentralSettings(new Dictionary<string, string>(StringComparer.Ordinal));
        }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
            JsonElement root = doc.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != Schema)
            {
                throw new TraceException("AgentTrace settings use an unsupported schema version.");
            }
            ValidateProperties(root, "schemaVersion", "storageLocations");
            JsonElement locations = root.GetProperty("storageLocations");
            Dictionary<string, string> result = new(StringComparer.Ordinal);
            foreach (JsonProperty property in locations.EnumerateObject())
            {
                if (!ValidIdentifier(property.Name) || property.Value.ValueKind != JsonValueKind.String)
                {
                    throw new TraceException("AgentTrace storage settings contain an invalid identifier or path.");
                }
                result.Add(property.Name, NormalizeDatabasePath(property.Value.GetString()!, settingsPath));
            }
            return new CentralSettings(result);
        }
            catch (TraceException)
            {
                throw;
            }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IOException or ArgumentException or NotSupportedException)
            {
                throw new TraceException("AgentTrace settings are malformed or unsupported; correct the file before changing it.");
            }
    }

    public static void SetLocation(string id, string path, string? settingsFile, bool remove)
    {
        if (!ValidIdentifier(id))
        {
            throw new TraceException("Storage identifier may contain only letters, digits, dot, underscore or hyphen.");
        }
        string normalized = remove ? "" : NormalizeDatabasePath(path, settingsFile);
        string file = ResolveSettingsPath(settingsFile), directory = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(directory);
        using FileStream held = AcquireLock(Path.Combine(directory, "agenttrace-settings.lock"));
        CentralSettings existing = Load(file);
        Dictionary<string, string> map = new(existing.Locations, StringComparer.Ordinal);
        if (remove)
        {
            if (!map.Remove(id))
            {
                return;
            }
        }
        else
        {
            if (map.TryGetValue(id, out string? previous) && PathComparer.Equals(previous, normalized))
            {
                return;
            }
            map[id] = normalized;
        }
        string temp = Path.Combine(directory, ".agenttrace-settings." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var doc = new JsonObject { ["schemaVersion"] = Schema, ["storageLocations"] = new JsonObject() };
            foreach (var item in map.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                ((JsonObject)doc["storageLocations"]!)[item.Key] = item.Value;
            }
            File.WriteAllText(temp, doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine, new UTF8Encoding(false));
            File.Move(temp, file, true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    public static SessionRoute? ReadRoute(string source, string nativeSession, string? settingsPath = null)
    {
        string path = RouteFile(source, nativeSession, settingsPath);
        if (!File.Exists(path))
        {
            return null;
        }
        try
        {
            SessionRoute? route = JsonSerializer.Deserialize(File.ReadAllText(path), TraceJsonContext.Default.SessionRoute);
            if (route is null
                || route.SchemaVersion != RouteSchema
                || route.Source != source
                || string.IsNullOrWhiteSpace(route.NativeSession)
                || route.NativeSession != nativeSession
                || !Path.IsPathFullyQualified(route.Root)
                || !Path.IsPathFullyQualified(route.StorePath)
                || route.Provider is not ("jsonl" or "sqlite")
                || route.Provider == "sqlite" && !ValidIdentifier(route.Identifier)
                || route.Provider == "jsonl" && route.Identifier is not null)
            {
                throw new HookIngestException("session route metadata is invalid; restore its original repository configuration.");
            }
            return route;
        }
            catch (HookIngestException)
            {
                throw;
            }
            catch
            {
                throw new HookIngestException("session route metadata is unreadable; restore its original repository configuration.");
            }
    }

    public static SessionRoute Bind(string source, string nativeSession, string root, RepositoryPolicy policy, string? settingsPath = null)
    {
        string directory = RoutesDirectory(settingsPath);
        Directory.CreateDirectory(directory);
        string path = RouteFile(source, nativeSession, settingsPath);
        using FileStream held = AcquireRouteLock(path + ".lock");
        SessionRoute? current = ReadRoute(source, nativeSession, settingsPath);
        if (current is not null)
        {
            return current;
        }
        SessionRoute route = new(RouteSchema, source, nativeSession, Path.GetFullPath(root), policy.Provider, policy.Identifier, policy.StorePath);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(route, TraceJsonContext.Default.SessionRoute));
            File.Move(temp, path, false);
            return route;
        }
        catch (IOException) when (File.Exists(path))
        {
            return ReadRoute(source, nativeSession, settingsPath)!;
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    public static string RoutesDirectory(string? settingsPath = null) => ResolveSettingsPath(settingsPath) + ".routes";
    public static string RouteFile(string source, string session, string? settingsPath = null)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(source + "\n" + session));
        return Path.Combine(RoutesDirectory(settingsPath), Convert.ToHexString(hash).ToLowerInvariant() + ".json");
    }

    public static bool SameDestination(SessionRoute route, RepositoryPolicy policy) => route.Provider == policy.Provider
        && route.Identifier == policy.Identifier && PathComparer.Equals(route.StorePath, policy.StorePath);

    public static string NormalizeDatabasePath(string value, string? settingsPath = null)
    {
        if (!Path.IsPathFullyQualified(value) || value.StartsWith("\\\\", StringComparison.Ordinal) || value.Contains("://", StringComparison.Ordinal))
        {
            throw new TraceException("SQLite locations must be absolute local database file paths; network paths and URIs are not allowed.");
        }
        string full = Path.GetFullPath(value);
        if (Directory.Exists(full))
        {
            throw new TraceException("SQLite location points to a directory; choose a database file path.");
        }
        string settings = ResolveSettingsPath(settingsPath);
        string settingsLock = Path.Combine(Path.GetDirectoryName(settings)!, "agenttrace-settings.lock");
        string routes = settings + ".routes";
        string tokenState = settings + ".token-state";
        if (PathComparer.Equals(full, settings) || PathComparer.Equals(full, settingsLock)
            || full.StartsWith(routes, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            || full.StartsWith(tokenState, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new TraceException("SQLite location collides with AgentTrace settings or routing state.");
        }
        return full;
    }

    private static bool ValidIdentifier(string? id) => !string.IsNullOrEmpty(id) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
    private static void ValidateProperties(JsonElement element, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Any(property => !allowed.Contains(property.Name, StringComparer.Ordinal)))
        {
            throw new TraceException("AgentTrace configuration contains unknown or invalid fields.");
        }
    }
    private static bool IsWithin(string child, string parent)
    { string p = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar; return child.StartsWith(p, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal); }
    private static FileStream AcquireLock(string path)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(30))
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when (IsLockContention(ex)) { Thread.Sleep(20); }
        }
        throw new TraceException("AgentTrace settings are busy; retry the configuration command.");
    }

    private static FileStream AcquireRouteLock(string path)
    {
        // Hook invocations have a five-second external timeout; reserve at least two seconds for routing and the event append.
        var timer = System.Diagnostics.Stopwatch.StartNew();
        TimeSpan budget = TimeSpan.FromSeconds(3);
        while (timer.Elapsed < budget)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when (IsLockContention(ex))
            {
                if (timer.Elapsed < budget)
                {
                    Thread.Sleep(10);
                }
            }
        }
        throw new HookIngestException("session route is busy; retry on a later callback.");
    }

    private static bool IsLockContention(IOException exception)
    {
        // Windows reports sharing/lock violations; Unix reports EAGAIN for an exclusive file lock collision.
        int code = exception.HResult & 0xFFFF;
        return code is 11 or 32 or 33;
    }
    internal sealed record CentralSettings(Dictionary<string, string> Locations);
}

internal sealed record SessionRoute(int SchemaVersion, string Source, string NativeSession, string Root, string Provider, string? Identifier, string StorePath);
