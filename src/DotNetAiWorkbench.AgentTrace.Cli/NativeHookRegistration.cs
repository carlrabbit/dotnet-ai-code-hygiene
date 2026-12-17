using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>
/// Explicit user-level registration of the AgentTrace ingest handlers. Reads JSON structurally, owns only exact generated
/// dedicated groups, reports customized or unexpected shapes as conflicts, and writes atomically only when content changes.
/// </summary>
internal static class NativeHookRegistration
{
    private enum State { Absent, Partial, Complete, Conflict }

    public static int Run(string action, string runtime, string? configPath)
    {
        try
        {
            string path = ResolvePath(runtime, configPath);
            return action switch
            {
                "install" => Install(runtime, path),
                "status" => Status(runtime, path),
                "uninstall" => Uninstall(runtime, path),
                _ => throw new TraceException("Unknown hooks action.")
            };
        }
        catch (TraceException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"AgentTrace hooks {action} {runtime}: {ex.GetType().Name} while accessing the configuration; nothing was changed.");
            return 1;
        }
    }

    internal static string ResolvePath(string runtime, string? configPath)
    {
        if (configPath is not null)
        {
            if (!Path.IsPathFullyQualified(configPath))
            {
                throw new TraceException("--config must be an absolute file path.");
            }

            return Path.GetFullPath(configPath);
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (runtime == NativeHooks.Claude)
        {
            string directory = NonEmpty(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")) ?? Path.Combine(home, ".claude");
            return Path.Combine(directory, "settings.json");
        }

        string codexHome = NonEmpty(Environment.GetEnvironmentVariable("CODEX_HOME")) ?? Path.Combine(home, ".codex");
        return Path.Combine(codexHome, "hooks.json");
    }

    private static int Install(string runtime, string path)
    {
        JsonObject root = Load(path);
        Analysis analysis = Analyze(root, runtime);
        RejectConflicts(analysis, path);

        int added = 0;
        JsonObject hooks = EnsureHooks(root);
        foreach (string evt in NativeHooks.Events(runtime))
        {
            if (analysis.Owned[evt] > 0)
            {
                continue;
            }

            if (hooks[evt] is not JsonArray groups)
            {
                groups = new JsonArray();
                hooks[evt] = groups;
            }

            groups.Add((JsonNode?)OwnedGroup(NativeHooks.Command(runtime)));
            added++;
        }

        if (added == 0)
        {
            Console.WriteLine($"{runtime}: already installed; no changes written. config={path}");
            return 0;
        }

        Save(path, root);
        Console.WriteLine($"{runtime}: installed {added} dedicated hook group(s). config={path}");
        Console.WriteLine("Runtime trust and approval are not changed; review the hook in the runtime's own trust flow before expecting it to run.");
        return 0;
    }

    private static int Status(string runtime, string path)
    {
        JsonObject root = Load(path);
        Analysis analysis = Analyze(root, runtime);
        State state = Classify(analysis);
        int owned = analysis.Owned.Values.Count(count => count == 1);
        Console.WriteLine($"{runtime}: {state.ToString().ToLowerInvariant()} ({owned}/{NativeHooks.Events(runtime).Count} events registered). config={path}");
        foreach (string conflict in analysis.Conflicts)
        {
            Console.WriteLine($"  conflict: {conflict}");
        }

        Console.WriteLine("Status reports registration in this configuration only; it does not verify runtime trust, approval, or live hook execution.");
        return state is State.Complete or State.Absent ? 0 : 1;
    }

    private static int Uninstall(string runtime, string path)
    {
        if (!File.Exists(path))
        {
            Console.WriteLine($"{runtime}: absent (no configuration file); no changes. config={path}");
            return 0;
        }

        JsonObject root = Load(path);
        Analysis analysis = Analyze(root, runtime);
        RejectConflicts(analysis, path);

        int removed = 0;
        if (root["hooks"] is JsonObject hooks)
        {
            foreach (string evt in NativeHooks.Events(runtime))
            {
                if (hooks[evt] is not JsonArray groups)
                {
                    continue;
                }

                for (int index = groups.Count - 1; index >= 0; index--)
                {
                    if (groups[index] is JsonObject group && IsOwnedGroup(group, NativeHooks.Command(runtime)))
                    {
                        groups.RemoveAt(index);
                        removed++;
                    }
                }
            }
        }

        if (removed == 0)
        {
            Console.WriteLine($"{runtime}: not installed; no changes. config={path}");
            return 0;
        }

        Save(path, root);
        Console.WriteLine($"{runtime}: removed {removed} dedicated hook group(s); unrelated configuration preserved. config={path}");
        return 0;
    }

    private sealed record Analysis(Dictionary<string, int> Owned, List<string> Conflicts);

    private static State Classify(Analysis analysis)
    {
        if (analysis.Conflicts.Count > 0 || analysis.Owned.Values.Any(count => count > 1))
        {
            return State.Conflict;
        }

        if (analysis.Owned.Values.All(count => count == 1))
        {
            return State.Complete;
        }

        return analysis.Owned.Values.Any(count => count == 1) ? State.Partial : State.Absent;
    }

    private static void RejectConflicts(Analysis analysis, string path)
    {
        if (Classify(analysis) == State.Conflict)
        {
            string detail = analysis.Conflicts.Count > 0 ? string.Join(", ", analysis.Conflicts) : "duplicate dedicated groups";
            throw new TraceException($"Configuration '{path}' has a customized or duplicate AgentTrace handler ({detail}); it was left unchanged. Resolve it manually.");
        }
    }

    /// <summary>Inspects only the events AgentTrace manages; unrelated events, keys and groups are never judged or modified.</summary>
    private static Analysis Analyze(JsonObject root, string runtime)
    {
        string command = NativeHooks.Command(runtime);
        var owned = new Dictionary<string, int>(StringComparer.Ordinal);
        var conflicts = new List<string>();
        JsonObject? hooks = root["hooks"] switch
        {
            null => null,
            JsonObject value => value,
            _ => throw new TraceException("The configuration 'hooks' value is not a JSON object; nothing was changed.")
        };

        foreach (string evt in NativeHooks.Events(runtime))
        {
            owned[evt] = 0;
            if (hooks?[evt] is null)
            {
                continue;
            }

            if (hooks[evt] is not JsonArray groups)
            {
                throw new TraceException($"The configuration hooks.{evt} value is not a JSON array; nothing was changed.");
            }

            foreach (JsonNode? node in groups)
            {
                if (node is not JsonObject group)
                {
                    throw new TraceException($"The configuration hooks.{evt} contains an unexpected group shape; nothing was changed.");
                }

                JsonNode? handlerNode = group["hooks"];
                if (handlerNode is not null and not JsonArray)
                {
                    throw new TraceException($"The configuration hooks.{evt} contains a group whose hooks value is not a JSON array; nothing was changed.");
                }

                var handlers = handlerNode as JsonArray;
                if (IsOwnedGroup(group, command))
                {
                    owned[evt]++;
                }
                else if (handlers is not null && handlers.Any(handler => handler is JsonObject item && Text(item["command"]) == command))
                {
                    conflicts.Add($"hooks.{evt} customized group");
                }
            }
        }

        return new Analysis(owned, conflicts);
    }

    /// <summary>Exactly our generated shape: one dedicated group, no matcher, one command handler with the documented timeout.</summary>
    private static bool IsOwnedGroup(JsonObject group, string command)
    {
        if (group.Count != 1 || group["hooks"] is not JsonArray handlers || handlers.Count != 1 || handlers[0] is not JsonObject handler)
        {
            return false;
        }

        return handler.Count == 3
            && Text(handler["type"]) == "command"
            && Text(handler["command"]) == command
            && handler["timeout"] is JsonValue timeout
            && timeout.TryGetValue(out int seconds)
            && seconds == NativeHooks.HookTimeoutSeconds;
    }

    private static JsonObject OwnedGroup(string command) => new()
    {
        ["hooks"] = new JsonArray(new JsonObject
        {
            ["type"] = JsonValue.Create("command"),
            ["command"] = JsonValue.Create(command),
            ["timeout"] = JsonValue.Create(NativeHooks.HookTimeoutSeconds)
        })
    };

    private static JsonObject EnsureHooks(JsonObject root)
    {
        if (root["hooks"] is JsonObject hooks)
        {
            return hooks;
        }

        var created = new JsonObject();
        root["hooks"] = created;
        return created;
    }

    private static JsonObject Load(string path)
    {
        if (!File.Exists(path))
        {
            return new JsonObject();
        }

        string text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new JsonObject();
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            throw new TraceException($"Configuration '{path}' is not valid JSON; nothing was changed.");
        }

        return node as JsonObject ?? throw new TraceException($"Configuration '{path}' root is not a JSON object; nothing was changed.");
    }

    /// <summary>Same-directory temporary file followed by replacement, so a failed write leaves the existing file intact.</summary>
    private static void Save(string path, JsonObject root)
    {
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + Environment.NewLine;
        string temp = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
