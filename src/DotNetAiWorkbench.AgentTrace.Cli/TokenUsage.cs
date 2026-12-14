using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>Incremental, allowlist-only readers for provider transcript JSONL.</summary>
internal static class TokenUsageCollector
{
    private sealed record Cursor(
        long Offset,
        long Line,
        bool Initialized,
        string? Model,
        string? ProviderVersion,
        Dictionary<string, long?>? Totals,
        string? BaselineReason,
        bool CodexTurnAwaitingToken,
        string? Generation,
        long FileCreatedUtcTicks
    );

    private sealed record CounterSet(
        long Input,
        long Cached,
        long Output,
        long Reasoning,
        long Total,
        long? CacheWrite
    );

    private static readonly JsonSerializerOptions CursorOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static void Collect(
        string source,
        string eventName,
        JsonObject hook,
        string root,
        string session,
        string actor,
        TraceService service
    )
    {
        bool boundary = eventName is "SessionStart"
            or "SubagentStart"
            or "Stop"
            or "SubagentStop"
            or "PreCompact"
            or "PostCompact"
            or "SessionEnd";

        if (!boundary)
        {
            return;
        }

        bool subagentCallback = eventName is "SubagentStart" or "SubagentStop" && hook["agent_id"] is not null;

        string? path = subagentCallback
            ? PathString(hook, "agent_transcript_path")
            : PathString(hook, "transcript_path");

        if (string.IsNullOrWhiteSpace(path))
        {
            // SessionEnd and repeated no-op boundaries are not evidence of a missing request.
            // Legacy synthetic hook payloads did not carry transcript_path; keep their original behavior. Native provider payloads
            // include the nullable path field, so an unavailable path there is explicit capture-gap evidence.
            if ((hook.ContainsKey("transcript_path") || hook.ContainsKey("agent_transcript_path"))
                && eventName is "Stop"
                    or "SubagentStop"
                    or "PostCompact")
            {
                RecordCapture(source, session, actor, "failed", "transcript-path-missing", service);
            }

            return;
        }

        try
        {
            string full = Path.GetFullPath(path);
            string stateRoot = Path.Combine(service.TokenStateDirectory, "cursors");

            Directory.CreateDirectory(stateRoot);
            Directory.CreateDirectory(Path.Combine(stateRoot, "locks"));

            string key = Hash(source + "\n" + session + "\n" + actor + "\n" + full);
            using SessionLock streamLock = new(Path.Combine(stateRoot, "locks"), key);
            string statePath = Path.Combine(stateRoot, key + ".json");

            Cursor cursor = File.Exists(statePath)
                ? JsonSerializer.Deserialize<Cursor>(File.ReadAllText(statePath), CursorOptions) ?? new Cursor(
                    0,
                    0,
                    false,
                    null,
                    null,
                    null,
                    null,
                    false,
                    null,
                    0
                )
                : new Cursor(0, 0, false, null, null, null, null, false, null, 0);

            if (string.IsNullOrEmpty(cursor.Generation))
            {
                cursor = cursor with
                {
                    Generation = Guid.NewGuid().ToString("N")
                };
            }

            if (eventName == "SessionStart" && !cursor.Initialized)
            {
                string? reason = String(hook, "source") switch
                {
                    "fork" => "fork-prefix-baseline-unknown",
                    "resume" => "resumed-prefix-baseline-unknown",
                    "compact" => "compacted-prefix-baseline-unknown",
                    _ => null
                };

                if (reason is not null)
                {
                    cursor = cursor with
                    {
                        BaselineReason = reason
                    };
                }
            }

            bool lateClaudeSubagent = !cursor.Initialized
                && source == NativeHooks.Claude
                && eventName == "SubagentStop"
                && subagentCallback;

            bool baseline = !lateClaudeSubagent
                && !cursor.Initialized
                && eventName is "SessionStart" or "SubagentStart";

            using FileStream input = new(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long fileCreated = File.GetCreationTimeUtc(full).Ticks;

            if (cursor.FileCreatedUtcTicks != 0 && cursor.FileCreatedUtcTicks != fileCreated)
            {
                RecordCapture(
                    source,
                    session,
                    actor,
                    "partial",
                    "transcript-replaced",
                    service,
                    providerVersion: cursor.ProviderVersion
                );

                cursor = new Cursor(
                    0,
                    0,
                    false,
                    null,
                    null,
                    null,
                    cursor.BaselineReason,
                    false,
                    Guid.NewGuid().ToString("N"),
                    fileCreated
                );

                baseline = true;
            }
            else if (cursor.FileCreatedUtcTicks == 0)
            {
                cursor = cursor with
                {
                    FileCreatedUtcTicks = fileCreated
                };
            }

            if (!cursor.Initialized && !baseline)
            {
                string reason = lateClaudeSubagent ? "subagent-prefix-lineage-unknown" : "late-attachment-baseline-gap";

                RecordCapture(source, session, actor, "partial", reason, service);

                if (lateClaudeSubagent)
                {
                    cursor = cursor with
                    {
                        BaselineReason = reason
                    };
                }
                else
                {
                    baseline = true;
                }
            }

            if (input.Length < cursor.Offset)
            {
                cursor = new Cursor(
                    0,
                    0,
                    false,
                    null,
                    null,
                    null,
                    cursor.BaselineReason,
                    false,
                    Guid.NewGuid().ToString("N"),
                    fileCreated
                );

                RecordCapture(source, session, actor, "partial", "transcript-replaced-or-truncated", service);
                baseline = true;
            }

            if (baseline)
            {
                // Existing/resumed content is a baseline. Empty newly-created streams remain at offset zero.
                input.Position = 0;

                var existing = ReadLines(input, 0);
                CounterSet? totals = cursor.Totals is null ? null : ToCounters(cursor.Totals);
                string? providerVersion = cursor.ProviderVersion;
                string? model = cursor.Model;

                foreach (var line in existing.Lines)
                {
                    JsonObject? record = Parse(line.Text);

                    if (source == NativeHooks.Codex
                        && String(record, "type") == "session_meta"
                        && record?["payload"] is JsonObject meta)
                    {
                        providerVersion = String(meta, "cli_version");
                        model = String(meta, "model") ?? model;
                    }

                    if (source == NativeHooks.Codex
                        && String(record, "type") == "turn_context"
                        && record?["payload"] is JsonObject context)
                    {
                        model = String(context, "model") ?? model;
                    }

                    if (source == NativeHooks.Codex
                        && String(record, "type") == "event_msg"
                        && record?["payload"] is JsonObject payload
                        && String(payload, "type") == "token_count"
                        && CodexCounters(payload["info"]?["total_token_usage"] as JsonObject) is CounterSet seen)
                    {
                        totals = seen;
                    }
                }

                if (cursor.BaselineReason is string baselineReason)
                {
                    RecordCapture(
                        source,
                        session,
                        actor,
                        "partial",
                        baselineReason,
                        service,
                        existing.Line,
                        providerVersion
                    );
                }

                cursor = cursor with
                {
                    Offset = existing.CompleteOffset,
                    Line = existing.Line,
                    Initialized = true,
                    ProviderVersion = providerVersion,
                    Model = model,
                    Totals = totals is null ? null : ToMap(totals)
                };

                if (totals is not null)
                {
                    cursor = cursor with
                    {
                        BaselineReason = null
                    };
                }

                Save(statePath, cursor);
                return;
            }

            input.Position = cursor.Offset;

            var read = ReadLines(input, cursor.Offset);
            Cursor next = cursor;

            foreach (var line in read.Lines)
            {
                JsonObject? record = Parse(line.Text);

                if (record is null)
                {
                    RecordCapture(
                        source,
                        session,
                        actor,
                        "partial",
                        "record-shape-unrecognized",
                        service,
                        next.Line + 1
                    );
                }
                else if (source == NativeHooks.Claude)
                {
                    next = Claude(record, session, actor, service, next, line.EndOffset);
                }
                else
                {
                    next = Codex(record, session, actor, service, next, line.EndOffset);

                    if (String(record, "type") == "event_msg" && record["payload"] is JsonObject codexPayload)
                    {
                        string? eventType = String(codexPayload, "type");

                        if (eventType is "task_started" or "turn_started")
                        {
                            next = next with
                            {
                                CodexTurnAwaitingToken = true
                            };
                        }
                        else if (eventType == "token_count")
                        {
                            next = next with
                            {
                                CodexTurnAwaitingToken = false
                            };
                        }
                        else if (eventType is "task_complete" or "turn_complete")
                        {
                            if (next.CodexTurnAwaitingToken)
                            {
                                RecordCapture(
                                    "codex",
                                    session,
                                    actor,
                                    "failed",
                                    "completed-turn-missing-token-count",
                                    service,
                                    next.Line + 1,
                                    next.ProviderVersion
                                );
                            }

                            next = next with
                            {
                                CodexTurnAwaitingToken = false
                            };
                        }
                    }
                }

                next = next with
                {
                    Offset = line.EndOffset,
                    Line = next.Line + 1,
                    Initialized = true
                };
            }

            // Advance once per callback, after every observation has been appended. A crash before this write replays the
            // bounded callback batch; provider identities keep effective usage idempotent.
            Save(statePath, next);

            if (read.PartialTail)
            {
                return; // offset remains at the first byte of the incomplete record
            }
        }
        catch (Exception ex) when (
            ex is IOException
                or UnauthorizedAccessException
                or JsonException
                or ArgumentException
                or NotSupportedException
        )
        {
            SafeCapture(
                source,
                session,
                actor,
                "failed",
                ex is UnauthorizedAccessException ? "transcript-unreadable" : "transcript-read-failed",
                service
            );
        }
        catch (Exception)
        {
        // Token telemetry is opportunistic and may not turn a successful lifecycle/tool callback into a hook failure.
        }
    }

    private static Cursor Claude(
        JsonObject record,
        string session,
        string actor,
        TraceService service,
        Cursor c,
        long lineEnd
    )
    {
        if (String(record, "type") != "assistant" || record["message"] is not JsonObject message)
        {
            return c;
        }

        JsonObject? usage = message["usage"] as JsonObject;

        if (usage is null)
        {
            if (String(record, "stopReason") is not null)
            {
                RecordCapture(
                    "claude",
                    session,
                    actor,
                    "failed",
                    "completed-assistant-missing-usage",
                    service,
                    c.Line + 1,
                    String(record, "version")
                );
            }

            return c;
        }

        string? id = String(message, "id"), request = String(record, "requestId");

        if (id is null && request is null)
        {
            RecordCapture(
                "claude",
                session,
                actor,
                "partial",
                "request-identity-missing",
                service,
                c.Line + 1,
                String(record, "version")
            );

            return c;
        }

        Dictionary<string, long?> fields = new()
        {
            ["input_tokens"] = Number(usage, "input_tokens"),
            ["output_tokens"] = Number(usage, "output_tokens"),
            ["cache_creation_input_tokens"] = Number(usage, "cache_creation_input_tokens"),
            ["cache_read_input_tokens"] = Number(usage, "cache_read_input_tokens")
        };

        bool valid = fields.Values.All(v => v is >= 0);
        Dictionary<string, object?> native = new();

        foreach (var pair in fields)
        {
            native[pair.Key] = pair.Value;
        }

        if (usage["cache_creation"] is JsonObject ttl)
        {
            foreach (string key in new[] { "ephemeral_5m_input_tokens", "ephemeral_1h_input_tokens" })
            {
                if (Number(ttl, key) is long n and >= 0)
                {
                    native[key] = n;
                }
            }
        }

        if (String(usage, "service_tier") is string tier && tier.Length <= 40)
        {
            native["service_tier"] = tier;
        }

        string identity = "claude:" + (request is not null ? "request:" + request : "message:" + id);
        long revision = lineEnd;
        bool uncertainChildPrefix = actor != session && c.BaselineReason is not null;
        string captureStatus = valid && !uncertainChildPrefix ? "complete" : "partial";

        string? captureReason = uncertainChildPrefix
            ? c.BaselineReason
            : valid
                ? null
                : "required-metric-missing-or-invalid";

        var evt = UsageEvent(
            session,
            actor,
            "claude",
            identity,
            revision,
            captureStatus,
            captureReason,
            JsonSerializer.Serialize(native),
            String(message, "model"),
            String(record, "version"),
            Time(record),
            service
        );

        service.RecordHookEvent(evt);

        return uncertainChildPrefix
            ? c with
        {
            BaselineReason = null
        }
            : c;
    }

    private static Cursor Codex(
        JsonObject record,
        string session,
        string actor,
        TraceService service,
        Cursor c,
        long lineEnd
    )
    {
        string? type = String(record, "type");

        if (type == "session_meta" && record["payload"] is JsonObject meta)
        {
            return c with
            {
                Model = String(meta, "model") ?? c.Model,
                ProviderVersion = String(meta, "cli_version") ?? c.ProviderVersion
            };
        }

        if (type == "turn_context" && record["payload"] is JsonObject context)
        {
            return c with
            {
                Model = String(context, "model") ?? c.Model
            };
        }

        if (type != "event_msg"
            || record["payload"] is not JsonObject payload
            || String(payload, "type") != "token_count")
        {
            return c;
        }

        JsonObject? info = payload["info"] as JsonObject;
        JsonObject? counters = info?["total_token_usage"] as JsonObject;

        if (counters is null)
        {
            RecordCapture(
                "codex",
                session,
                actor,
                "failed",
                "token-count-shape-unrecognized",
                service,
                c.Line + 1,
                c.ProviderVersion
            );

            return c;
        }

        CounterSet? current = CodexCounters(counters);

        if (current is null)
        {
            RecordCapture(
                "codex",
                session,
                actor,
                "partial",
                "required-metric-missing-or-invalid",
                service,
                c.Line + 1,
                c.ProviderVersion
            );

            return c with
            {
                BaselineReason = "token-count-boundary-invalid"
            };
        }

        CounterSet? previous = c.Totals is null ? null : ToCounters(c.Totals);
        var native = new Dictionary<string, long?>();
        string status = "complete", reason = "";

        if (c.BaselineReason is not null
            || (previous is null && actor != session))
        {
            status = "partial";
            reason = c.BaselineReason ?? "subagent-cumulative-baseline-unknown";
        }
        else if (previous is null)
        {
            native = ToNative(current);
        }
        else if (current.Input < previous.Input
            || current.Cached < previous.Cached
            || current.Output < previous.Output
            || current.Reasoning < previous.Reasoning
            || current.Total < previous.Total
            || (
                current.CacheWrite is not null
                && previous.CacheWrite is not null
                && current.CacheWrite < previous.CacheWrite
            ))
        {
            status = "partial";
            reason = "counter-decrease-without-reset-evidence";
        }
        else
        {
            native["input_tokens"] = current.Input - previous.Input;
            native["cached_input_tokens"] = current.Cached - previous.Cached;
            native["output_tokens"] = current.Output - previous.Output;
            native["reasoning_output_tokens"] = current.Reasoning - previous.Reasoning;
            native["total_tokens"] = current.Total - previous.Total;

            if (current.CacheWrite is long cacheWrite && previous.CacheWrite is long previousCacheWrite)
            {
                native["cache_write_input_tokens"] = cacheWrite - previousCacheWrite;
            }
            else
            {
                native["cache_write_input_tokens"] = null;

                if (current.CacheWrite is not null && previous.CacheWrite is null)
                {
                    status = "partial";
                    reason = "cache-write-baseline-unknown";
                }
            }
        }

        if (info is not null
            && Number(info, "model_context_window") is long window
            && window >= 0)
        {
            native["model_context_window"] = window;
        }

        string id = "codex:" + c.Generation + ":" + lineEnd.ToString(CultureInfo.InvariantCulture);

        service.RecordHookEvent(
            UsageEvent(
                session,
                actor,
                "codex",
                id,
                lineEnd,
                status,
                string.IsNullOrEmpty(reason) ? null : reason,
                JsonSerializer.Serialize(native),
                c.Model ?? String(payload, "model"),
                c.ProviderVersion,
                Time(record),
                service
            )
        );

        return c with
        {
            Totals = ToMap(current),
            BaselineReason = null
        };
    }

    private static TraceEvent UsageEvent(
        string session,
        string actor,
        string provider,
        string identity,
        long revision,
        string status,
        string? reason,
        string json,
        string? model,
        string? providerVersion,
        DateTimeOffset? time,
        TraceService service
    )
    {
        string safe = json;

        // Model strings and service-tier labels are bounded below by the provider reader; no transcript text is copied.
        return new TraceEvent
        {
            Session = session,
            Actor = actor,
            Type = "token-usage",
            TimestampUtc = DateTimeOffset.UtcNow,
            Source = provider,
            UsageIdentity = identity,
            UsageRevision = revision,
            ProviderVersion = providerVersion,
            AgentTraceVersion = ProductVersion(),
            CaptureStatus = status,
            CaptureReason = reason,
            UsageJson = safe,
            UsageTimestampUtc = time,
            UsageModel = Bound(model, 160)
        };
    }

    private static void RecordCapture(
        string source,
        string session,
        string actor,
        string status,
        string reason,
        TraceService service,
        long? line = null,
        string? providerVersion = null
    )
        =>
            service.RecordHookEvent(
                new TraceEvent
                {
                    Session = session,
                    Actor = actor,
                    Type = "token-capture",
                    TimestampUtc = DateTimeOffset.UtcNow,
                    Source = source,
                    CaptureStatus = status,
                    CaptureReason = reason,
                    UsageRevision = line,
                    ProviderVersion = providerVersion,
                    AgentTraceVersion = ProductVersion()
                }
            );

    private static void SafeCapture(
        string source,
        string session,
        string actor,
        string status,
        string reason,
        TraceService service
    )
    {
        try
        {
            RecordCapture(source, session, actor, status, reason, service);
        }
        catch (Exception)
        {
        // The diagnostic is best effort; never change the host runtime's event result.
        }
    }

    private static string ProductVersion() => typeof(TokenUsageCollector).Assembly.GetCustomAttributes(
        typeof(System.Reflection.AssemblyInformationalVersionAttribute),
        false
    )
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split(
            '+'
        )[0] ?? "unknown";

    private static string? Bound(string? value, int max) =>
        value is { Length: > 0 } && value.Length <= max ? value : null;

    private static string? String(JsonObject? o, string key) =>
        o?[key] is JsonValue v && v.TryGetValue(out string? s) ? Bound(s, 160) : null;

    private static string? PathString(JsonObject? o, string key) =>
        o?[key] is JsonValue v
            && v.TryGetValue(out string? s)
            && s.Length <= 4096 ? s : null;

    private static long? Number(JsonObject? o, string key) =>
        o?[key] is JsonValue v && v.TryGetValue(out long n) ? n : null;

    private static DateTimeOffset? Time(JsonObject record) =>
        DateTimeOffset.TryParse(
            String(record, "timestamp"),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var t
        )
            ? t.ToUniversalTime()
            : null;

    private static JsonObject? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static CounterSet? CodexCounters(JsonObject? o)
    {
        if (o is null)
        {
            return null;
        }

        long? i = Number(o, "input_tokens"), c = Number(o, "cached_input_tokens"), output = Number(o, "output_tokens"), r = Number(
            o,
            "reasoning_output_tokens"
        ), t = Number(o, "total_tokens");

        long? cacheWrite = Number(o, "cache_write_input_tokens");
        bool badCacheWrite = o.ContainsKey("cache_write_input_tokens") && cacheWrite is not >= 0;

        return i is >= 0
            && c is >= 0
            && output is >= 0
            && r is >= 0
            && t is >= 0
            && !badCacheWrite
            ? new(i.Value, c.Value, output.Value, r.Value, t.Value, cacheWrite)
            : null;
    }

    private static Dictionary<string, long?> ToMap(CounterSet c) => new() {
        ["input_tokens"] = c.Input,
        ["cached_input_tokens"] = c.Cached,
        ["output_tokens"] = c.Output,
        ["reasoning_output_tokens"] = c.Reasoning,
        ["total_tokens"] = c.Total,
        ["cache_write_input_tokens"] = c.CacheWrite
    };

    private static CounterSet ToCounters(Dictionary<string, long?> c) => new(
        c["input_tokens"]!.Value,
        c["cached_input_tokens"]!.Value,
        c["output_tokens"]!.Value,
        c["reasoning_output_tokens"]!.Value,
        c["total_tokens"]!.Value,
        c.GetValueOrDefault("cache_write_input_tokens")
    );

    private static Dictionary<string, long?> ToNative(CounterSet c) => new() {
        ["input_tokens"] = c.Input,
        ["cached_input_tokens"] = c.Cached,
        ["output_tokens"] = c.Output,
        ["reasoning_output_tokens"] = c.Reasoning,
        ["total_tokens"] = c.Total,
        ["cache_write_input_tokens"] = c.CacheWrite
    };

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static (List<(string Text, long EndOffset)> Lines, long CompleteOffset, long Line, bool PartialTail) ReadLines(Stream stream, long start)
    {
        List<(string, long)> result = new();
        using MemoryStream ms = new();
        int b;
        long position = start, line = 0;

        while ((b = stream.ReadByte()) >= 0)
        {
            position++;

            if (b == '\n')
            {
                result.Add((Encoding.UTF8.GetString(ms.ToArray()).TrimEnd('\r'), position));
                ms.SetLength(0);
                line++;
            }
            else
            {
                ms.WriteByte((byte)b);
            }
        }

        return (result, result.Count == 0 ? start : result[^1].Item2, line, ms.Length != 0);
    }

    private static void Save(string path, Cursor cursor)
    {
        string temp = path + ".tmp";

        File.WriteAllText(temp, JsonSerializer.Serialize(cursor, CursorOptions), new UTF8Encoding(false));
        File.Move(temp, path, true);
    }
}
