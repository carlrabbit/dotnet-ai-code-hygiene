using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>Incremental, allowlist-only readers for provider transcript JSONL.</summary>
internal static class TokenUsageCollector
{
    internal sealed record Cursor(
        long Offset,
        long Line,
        bool Initialized,
        string? ProviderVersion,
        string? BaselineReason,
        long FileCreatedUtcTicks,
        long? BaselineEndOffset = null,
        long? BaselineExclusionEndOffset = null,
        bool SkippingOversizedLine = false,
        long? OversizedLineStartOffset = null,
        bool BacklogPending = false
    )
    {
        public List<string> CodexTurnIds { get; init; } = [];
    }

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
            bool expectedCodexCompletion = source == NativeHooks.Codex
                && eventName is ("Stop" or "SubagentStop")
                && hook["turn_id"] is not null;

            if ((
                hook.ContainsKey("transcript_path")
                || hook.ContainsKey("agent_transcript_path")
                || expectedCodexCompletion
            )
                && eventName is (
                    "Stop"
                    or "SubagentStop"
                    or "PostCompact"
                ))
            {
                string? turnId = source == NativeHooks.Codex ? String(hook, "turn_id") : null;
                string? threadId = turnId is null ? null : CodexThreadId(session, actor);

                RecordCapture(
                    source,
                    session,
                    actor,
                    "failed",
                    "transcript-path-missing",
                    service,
                    captureIdentity: turnId is not null && threadId is not null
                        ? "codex:turn:" + Hash(threadId + "\n" + turnId)
                        : null,
                    nativeThreadId: threadId,
                    nativeTurnId: turnId
                );
            }

            return;
        }

        try
        {
            string full = Path.GetFullPath(path);

            // Response-level Codex state must never resume an old development delta cursor.
            string stateRoot = Path.Combine(
                service.TokenStateDirectory,
                source == NativeHooks.Codex ? "response-cursors" : "cursors"
            );

            Directory.CreateDirectory(stateRoot);
            Directory.CreateDirectory(Path.Combine(stateRoot, "locks"));

            string key = Hash(source + "\n" + session + "\n" + actor + "\n" + full);

            if (!SessionLock.TryAcquire(
                Path.Combine(stateRoot, "locks"),
                key,
                TimeSpan.FromMilliseconds(300),
                out SessionLock? streamLock
            ))
            {
                SafeCapture(source, session, actor, "partial", "usage-stream-lock-busy", service);
                return;
            }

            using (streamLock)
            {
                string statePath = Path.Combine(stateRoot, key + ".json");

                Cursor cursor = File.Exists(statePath)
                    ? JsonSerializer.Deserialize(File.ReadAllText(statePath), TraceJsonContext.Default.Cursor) ?? new Cursor(
                        0,
                        0,
                        false,
                        null,
                        null,
                        0
                    )
                    : new Cursor(0, 0, false, null, null, 0);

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

                using FileStream input = new(
                    full,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete
                );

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
                        cursor.BaselineReason,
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
                    string reason = lateClaudeSubagent
                        ? "subagent-prefix-lineage-unknown"
                        : "late-attachment-baseline-gap";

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
                        cursor.BaselineReason,
                        fileCreated
                    );

                    RecordCapture(source, session, actor, "partial", "transcript-replaced-or-truncated", service);
                    baseline = true;
                }

                if (baseline)
                {
                    // Existing/resumed content is a baseline. Empty newly-created streams remain at offset zero.
                    cursor = cursor with
                    {
                        BaselineEndOffset = cursor.BaselineEndOffset ?? input.Length,
                        BaselineExclusionEndOffset = cursor.BaselineExclusionEndOffset ?? input.Length
                    };

                    long exclusionEnd = cursor.BaselineExclusionEndOffset.Value;
                    long? frozenEnd = cursor.BaselineEndOffset;
                    string backlogIdentity = "backlog:" + Hash(source + "\n" + session + "\n" + actor + "\n" + full);

                    void FinalizeBaselineBatch(
                        Cursor next,
                        IEnumerable<(string Text, long EndOffset)> consumedLines,
                        long observedEnd,
                        bool partialTail,
                        bool skipIncomplete,
                        string? pendingReason = null,
                        string? pendingIdentity = null
                    )
                    {
                        string? providerVersion = next.ProviderVersion;

                        foreach (var line in consumedLines)
                        {
                            JsonObject? record = Parse(line.Text);

                            if (source == NativeHooks.Codex
                                && String(record, "type") == "session_meta"
                                && record?["payload"] is JsonObject meta)
                            {
                                providerVersion = String(meta, "cli_version") ?? providerVersion;
                            }
                        }

                        if (pendingReason is not null)
                        {
                            RecordCapture(
                                source,
                                session,
                                actor,
                                "partial",
                                pendingReason,
                                service,
                                next.Line,
                                providerVersion,
                                pendingIdentity
                            );
                        }

                        if (HasPendingCoverage(observedEnd, next.Offset, partialTail, skipIncomplete))
                        {
                            RecordCapture(
                                source,
                                session,
                                actor,
                                "partial",
                                "usage-backlog-pending",
                                service,
                                next.Line,
                                providerVersion,
                                backlogIdentity
                            );

                            next = next with
                            {
                                BacklogPending = true
                            };
                        }
                        else if (next.BacklogPending)
                        {
                            RecordCapture(
                                source,
                                session,
                                actor,
                                "complete",
                                null,
                                service,
                                next.Line,
                                providerVersion,
                                backlogIdentity
                            );

                            next = next with
                            {
                                BacklogPending = false
                            };
                        }

                        if (next.BaselineReason is string baselineReason)
                        {
                            RecordCapture(
                                source,
                                session,
                                actor,
                                "partial",
                                baselineReason,
                                service,
                                next.Line,
                                providerVersion
                            );
                        }

                        next = next with
                        {
                            Initialized = !partialTail
                                && !skipIncomplete
                                && next.Offset >= next.BaselineExclusionEndOffset,
                            ProviderVersion = providerVersion,
                            BaselineEndOffset = frozenEnd,
                            BaselineExclusionEndOffset = next.BaselineExclusionEndOffset ?? exclusionEnd
                        };

                        Save(statePath, next);
                    }

                    if (cursor.SkippingOversizedLine)
                    {
                        input.Position = cursor.Offset;

                        string identity = "baseline:" + Hash(full + "\n" + cursor.OversizedLineStartOffset);

                        bool belongsToFrozenBaseline = frozenEnd is long frozenBoundary
                            && cursor.OversizedLineStartOffset < frozenBoundary;

                        var continuation = ReadLines(
                            input,
                            cursor.Offset,
                            skipLine: true,
                            skipStartOffset: cursor.OversizedLineStartOffset,
                            stopAfterSkippedLine: true
                        );

                        RecordCapture(
                            source,
                            session,
                            actor,
                            "partial",
                            "baseline-record-pending",
                            service,
                            cursor.Line,
                            captureIdentity: identity
                        );

                        if (!continuation.SkipIncomplete)
                        {
                            RecordCapture(
                                source,
                                session,
                                actor,
                                "complete",
                                null,
                                service,
                                cursor.Line,
                                captureIdentity: identity
                            );
                        }

                        long completedExclusionEnd = exclusionEnd;

                        if (!continuation.SkipIncomplete
                            && belongsToFrozenBaseline
                            && frozenEnd is long baselineEnd
                            && continuation.CompleteOffset > baselineEnd)
                        {
                            completedExclusionEnd = Math.Max(exclusionEnd, continuation.CompleteOffset);
                        }

                        cursor = cursor with
                        {
                            Offset = continuation.CompleteOffset,
                            SkippingOversizedLine = continuation.SkipIncomplete,
                            OversizedLineStartOffset = continuation.SkipIncomplete
                                ? cursor.OversizedLineStartOffset
                                : null,
                            BaselineExclusionEndOffset = completedExclusionEnd,
                            Initialized = !continuation.SkipIncomplete
                                && continuation.CompleteOffset >= completedExclusionEnd
                        };

                        FinalizeBaselineBatch(
                            cursor,
                            continuation.Lines,
                            input.Length,
                            continuation.SkipIncomplete,
                            continuation.SkipIncomplete
                        );

                        return;
                    }

                    input.Position = cursor.Offset;

                    var existing = ReadLines(input, cursor.Offset, exclusionEnd);

                    bool frozenBoundaryIsStraddled = frozenEnd is > 0 && !HasNewlineAt(input, frozenEnd.Value - 1);

                    if (frozenBoundaryIsStraddled
                        && !existing.BacklogRemains
                        && (existing.PartialTail || existing.SkipIncomplete))
                    {
                        string identity = "baseline:" + Hash(full + "\n" + existing.CompleteOffset);

                        cursor = cursor with
                        {
                            Offset = frozenEnd!.Value,
                            Line = cursor.Line + existing.Line,
                            SkippingOversizedLine = true,
                            OversizedLineStartOffset = existing.SkipIncomplete
                                ? existing.SkipStartOffset
                                : existing.CompleteOffset,
                            BaselineExclusionEndOffset = exclusionEnd
                        };

                        RecordCapture(
                            source,
                            session,
                            actor,
                            "partial",
                            "baseline-straddling-record-pending",
                            service,
                            cursor.Line,
                            captureIdentity: identity
                        );

                        FinalizeBaselineBatch(
                            cursor,
                            existing.Lines,
                            input.Length,
                            existing.PartialTail,
                            existing.SkipIncomplete
                        );

                        return;
                    }

                    if (existing.SkipIncomplete)
                    {
                        string identity = "baseline:" + Hash(full + "\n" + existing.SkipStartOffset);

                        cursor = cursor with
                        {
                            Offset = existing.CompleteOffset,
                            Line = cursor.Line + existing.Line,
                            SkippingOversizedLine = true,
                            OversizedLineStartOffset = existing.SkipStartOffset,
                            Initialized = false
                        };

                        FinalizeBaselineBatch(
                            cursor,
                            existing.Lines,
                            input.Length,
                            existing.PartialTail,
                            existing.SkipIncomplete,
                            "baseline-record-pending",
                            identity
                        );

                        return;
                    }

                    cursor = cursor with
                    {
                        Offset = existing.CompleteOffset,
                        Line = cursor.Line + existing.Line,
                        Initialized = !existing.PartialTail && existing.CompleteOffset >= exclusionEnd,
                        BaselineEndOffset = frozenEnd,
                        BaselineExclusionEndOffset = exclusionEnd,
                    };

                    FinalizeBaselineBatch(
                        cursor,
                        existing.Lines,
                        input.Length,
                        existing.PartialTail,
                        existing.SkipIncomplete
                    );

                    return;
                }

                input.Position = cursor.Offset;

                var read = ReadLines(
                    input,
                    cursor.Offset,
                    skipLine: cursor.SkippingOversizedLine,
                    skipStartOffset: cursor.OversizedLineStartOffset
                );

                Cursor next = cursor;

                if (read.SkippedOversizedLine)
                {
                    long skippedRecordStart = cursor.SkippingOversizedLine
                        ? cursor.OversizedLineStartOffset ?? read.SkipStartOffset
                        : read.SkipStartOffset;

                    RecordCapture(
                        source,
                        session,
                        actor,
                        "partial",
                        "oversized-transcript-record-skipped",
                        service,
                        next.Line,
                        captureIdentity: "oversized:" + Hash(full + "\n" + skippedRecordStart)
                    );

                    next = next with
                    {
                        Offset = read.CompleteOffset,
                        SkippingOversizedLine = read.SkipIncomplete,
                        OversizedLineStartOffset = read.SkipIncomplete ? skippedRecordStart : null
                    };
                }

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
                    else
                    {
                        next = source == NativeHooks.Claude
                            ? Claude(record, session, actor, service, next, line.EndOffset)
                            : Codex(record, session, actor, service, next, line.EndOffset);
                    }

                    next = next with
                    {
                        Offset = line.EndOffset,
                        Line = next.Line + 1,
                        Initialized = true
                    };
                }

                if (HasPendingCoverage(read.ObservedEnd, next.Offset, read.PartialTail, read.SkipIncomplete))
                {
                    string identity = "backlog:" + Hash(source + "\n" + session + "\n" + actor + "\n" + full);

                    RecordCapture(
                        source,
                        session,
                        actor,
                        "partial",
                        "usage-backlog-pending",
                        service,
                        next.Line,
                        captureIdentity: identity
                    );

                    next = next with
                    {
                        BacklogPending = true
                    };
                }
                else if (next.BacklogPending)
                {
                    RecordCapture(
                        source,
                        session,
                        actor,
                        "complete",
                        null,
                        service,
                        next.Line,
                        captureIdentity: "backlog:" + Hash(source + "\n" + session + "\n" + actor + "\n" + full)
                    );

                    next = next with
                    {
                        BacklogPending = false
                    };
                }

                if (source == NativeHooks.Codex && eventName is "Stop" or "SubagentStop")
                {
                    string? expectedTurn = String(hook, "turn_id");
                    string? thread = CodexThreadId(session, actor);

                    if (expectedTurn is not null
                        && thread is not null
                        && !next.CodexTurnIds.Contains(expectedTurn, StringComparer.Ordinal))
                    {
                        RecordCapture(
                            source,
                            session,
                            actor,
                            "failed",
                            "completed-turn-missing-response-usage",
                            service,
                            next.Line,
                            next.ProviderVersion,
                            "codex:turn:" + Hash(thread + "\n" + expectedTurn),
                            thread,
                            expectedTurn
                        );
                    }
                }

                // Advance once per callback, after every observation has been appended. A crash before this write replays the
                // bounded callback batch; provider identities keep effective usage idempotent.
                Save(statePath, next);

                if (read.PartialTail)
                {
                    return; // offset remains at the first byte of the incomplete record
                }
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
        if (String(record, "type") != "assistant")
        {
            return c;
        }

        if (record["message"] is not JsonObject message)
        {
            if (String(record, "stopReason") is not null || String(record, "stop_reason") is not null)
            {
                RecordCapture(
                    "claude",
                    session,
                    actor,
                    "failed",
                    "completed-assistant-shape-unrecognized",
                    service,
                    c.Line + 1,
                    String(record, "version")
                );
            }

            return c;
        }

        JsonObject? usage = message["usage"] as JsonObject;

        if (usage is null)
        {
            if (String(record, "stopReason") is not null || String(message, "stop_reason") is not null)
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
        bool anyValid = fields.Values.Any(v => v is >= 0);
        Dictionary<string, object?> native = new();

        foreach (var pair in fields)
        {
            native[pair.Key] = pair.Value is >= 0 ? pair.Value : null;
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

        string? originSession = String(record, "sessionId");
        string? originAgent = String(record, "agentId");

        string identity = "claude:" + (originSession ?? "origin-unknown") + ":" + (originAgent ?? "root") + ":"
            + (request is not null ? "request:" + request : "message:" + id);

        long revision = lineEnd;

        string? childId = actor.StartsWith(session + ":", StringComparison.Ordinal)
            ? actor[(session.Length + 1)..]
            : null;

        bool nativeChildOwned = childId is not null && String(record, "agentId") == childId;

        bool uncertainChildPrefix = actor != session
            && c.BaselineReason is not null
            && !nativeChildOwned;

        string captureStatus = valid && !uncertainChildPrefix
            ? "complete"
            : anyValid
                ? "partial"
                : "failed";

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
            MetricsJson(native),
            String(message, "model"),
            String(record, "version"),
            Time(record),
            service
        ) with
        {
            NativeOriginSessionId = originSession,
            NativeOriginAgentId = originAgent
        };

        service.TryRecordTokenEvent(evt, TimeSpan.FromMilliseconds(100));

        // Parsing one new-looking child row cannot establish where an inherited
        // prefix ends. Keep the uncertainty until native lineage evidence exists.
        return c;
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

        if (type == "event_msg"
            && record["payload"] is JsonObject countPayload
            && String(countPayload, "type") == "token_count"
            && countPayload["info"] is JsonObject countInfo
            && Number(countInfo, "model_context_window") is long contextWindow and >= 0)
        {
            string threadId = CodexThreadId(session, actor) ?? "";

            service.TryRecordTokenEvent(
                new TraceEvent
                {
                    Session = session,
                    Actor = actor,
                    Type = "token-context",
                    TimestampUtc = DateTimeOffset.UtcNow,
                    Source = "codex",
                    UsageIdentity = "codex:context:" + Hash(
                        threadId + "\n" + lineEnd.ToString(CultureInfo.InvariantCulture)
                    ),
                    UsageRevision = lineEnd,
                    UsageTimestampUtc = Time(record),
                    NativeThreadId = threadId,
                    ProviderVersion = c.ProviderVersion,
                    AgentTraceVersion = ProductVersion(),
                    UsageJson = new JsonObject { ["model_context_window"] = contextWindow }.ToJsonString()
                },
                TimeSpan.FromMilliseconds(100)
            );
        }

        if (type == "session_meta" && record["payload"] is JsonObject meta)
        {
            return c with
            {
                ProviderVersion = String(meta, "cli_version") ?? c.ProviderVersion
            };
        }

        if (type != "token_usage_record" || record["payload"] is not JsonObject payload)
        {
            return c;
        }

        string? thread = String(payload, "thread_id"), response = String(payload, "response_id");
        string expectedThread = CodexThreadId(session, actor) ?? "";

        if (thread is null || response is null)
        {
            RecordCapture(
                "codex",
                session,
                actor,
                "failed",
                "response-identity-missing",
                service,
                c.Line + 1,
                c.ProviderVersion
            );

            return c;
        }

        if (!string.Equals(thread, expectedThread, StringComparison.Ordinal))
        {
            // A copied response belongs to its original native thread, not this stream.
            return c;
        }

        if (payload["usage"] is not JsonObject usage)
        {
            RecordCapture(
                "codex",
                session,
                actor,
                "failed",
                "response-usage-missing",
                service,
                c.Line + 1,
                c.ProviderVersion
            );

            return c;
        }

        string[] required = [
            "input_tokens",
            "cached_input_tokens",
            "output_tokens",
            "reasoning_output_tokens",
            "total_tokens"
        ];

        Dictionary<string, long?> native = new();

        foreach (string name in required)
        {
            long? value = Number(usage, name);

            native[name] = value is >= 0 ? value : null;
        }

        long? cacheWrite = Number(usage, "cache_write_input_tokens");

        native["cache_write_input_tokens"] = cacheWrite is >= 0 ? cacheWrite : null;

        int valid = native.Where(pair => required.Contains(pair.Key, StringComparer.Ordinal)).Count(
            pair => pair.Value is not null
        );

        string status = valid == required.Length
            ? "complete"
            : valid == 0
                ? "failed"
                : "partial";

        string identity = "codex:response:" + Hash(thread + "\n" + response);

        service.TryRecordTokenEvent(
            UsageEvent(
                session,
                actor,
                "codex",
                identity,
                lineEnd,
                status,
                status == "complete" ? null : "required-metric-missing-or-invalid",
                MetricsJson(native),
                String(payload, "model"),
                c.ProviderVersion,
                Time(record),
                service
            ) with
            {
                NativeThreadId = thread,
                NativeSessionId = String(payload, "session_id"),
                NativeTurnId = String(payload, "turn_id"),
                NativeRootTurnId = String(payload, "root_turn_id"),
                NativeResponseId = response
            },
            TimeSpan.FromMilliseconds(100)
        );

        List<string> turns = [.. c.CodexTurnIds];
        string? turnId = String(payload, "turn_id");

        if (turnId is not null && !turns.Contains(turnId, StringComparer.Ordinal))
        {
            turns.Add(turnId);
        }

        if (turns.Count > 128)
        {
            turns.RemoveAt(0);
        }

        return c with
        {
            CodexTurnIds = turns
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
        string? providerVersion = null,
        string? captureIdentity = null,
        string? nativeThreadId = null,
        string? nativeTurnId = null
    )
    {
        captureIdentity ??= line is long offset
            ? source + ":line:" + Hash(session + "\n" + actor + "\n" + offset.ToString(CultureInfo.InvariantCulture))
            : null;

        service.TryRecordTokenEvent(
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
                CaptureIdentity = captureIdentity,
                NativeThreadId = nativeThreadId,
                NativeTurnId = nativeTurnId,
                ProviderVersion = providerVersion,
                AgentTraceVersion = ProductVersion()
            },
            TimeSpan.FromMilliseconds(100)
        );
    }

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
            && s.Length <= 4096
            ? s
            : null;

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

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string? CodexThreadId(string session, string actor) =>
        !session.StartsWith("codex:", StringComparison.Ordinal)
            ? null
            : actor == session
                ? session["codex:".Length..]
                : actor.StartsWith(session + ":", StringComparison.Ordinal)
                    ? actor[(session.Length + 1)..]
                    : null;

    private static bool HasPendingCoverage(
        long observedEnd,
        long durableOffset,
        bool incompleteTail,
        bool skipIncomplete
    ) =>
        observedEnd > durableOffset
            || incompleteTail
            || skipIncomplete;

    private static (List<(string Text, long EndOffset)> Lines, long CompleteOffset, long Line, bool PartialTail,
        bool SkippedOversizedLine, bool SkipIncomplete, long SkipStartOffset, bool BacklogRemains, long ObservedEnd)
        ReadLines(
            Stream stream,
            long start,
            long? endBoundary = null,
            bool skipLine = false,
            long? skipStartOffset = null,
            bool stopAfterSkippedLine = false
        )
    {
        List<(string, long)> result = new();
        using MemoryStream ms = new();
        int b;
        long position = start, line = 0;
        long skipStart = skipStartOffset ?? start;

        const long maxBytes = 262_144;
        const int maxLines = 32;

        long readLimit = Math.Min(stream.Length, endBoundary ?? stream.Length);

        while (position - start < maxBytes
            && result.Count < maxLines
            && position < readLimit
            && (b = stream.ReadByte()) >= 0)
        {
            position++;

            if (b == '\n')
            {
                if (skipLine)
                {
                    skipLine = false;
                    ms.SetLength(0);
                    skipStart = position;

                    if (stopAfterSkippedLine)
                    {
                        break;
                    }

                    continue;
                }

                result.Add((Encoding.UTF8.GetString(ms.ToArray()).TrimEnd('\r'), position));
                ms.SetLength(0);
                line++;
            }
            else
            {
                if (!skipLine && ms.Length == maxBytes)
                {
                    skipLine = true;
                    skipStart = start;
                    ms.SetLength(0);
                }

                if (!skipLine)
                {
                    ms.WriteByte((byte)b);
                }
            }
        }

        bool more = position < readLimit;

        if (more
            && !skipLine
            && ms.Length >= maxBytes)
        {
            skipLine = true;
            skipStart = start;
            ms.SetLength(0);
        }

        long complete = result.Count == 0 ? start : result[^1].Item2;

        if (skipStart > start && !skipLine)
        {
            complete = Math.Max(complete, skipStart);
        }

        if (skipLine && position > start)
        {
            complete = position;
        }

        return (result, complete, line, ms.Length != 0 || more, skipLine || (skipStart > start), skipLine,
            skipStart, more, readLimit);
    }

    private static bool HasNewlineAt(Stream stream, long offset)
    {
        if (offset < 0 || offset >= stream.Length)
        {
            return false;
        }

        long position = stream.Position;

        stream.Position = offset;

        bool result = stream.ReadByte() == '\n';

        stream.Position = position;
        return result;
    }

    private static string MetricsJson<T>(IEnumerable<KeyValuePair<string, T>> values)
    {
        JsonObject node = new();
        foreach (KeyValuePair<string, T> pair in values)
        {
            object? value = pair.Value;
            node[pair.Key] = value switch
            {
                null => null,
                string text => JsonValue.Create(text),
                long number => JsonValue.Create(number),
                int number => JsonValue.Create(number),
                bool flag => JsonValue.Create(flag),
                double number => JsonValue.Create(number),
                _ => throw new InvalidOperationException("Unsupported token metric value.")
            };
        }
        return node.ToJsonString();
    }

    private static void Save(string path, Cursor cursor)
    {
        string temp = path + ".tmp";

        File.WriteAllText(temp, JsonSerializer.Serialize(cursor, TraceJsonContext.Default.Cursor), new UTF8Encoding(false));
        File.Move(temp, path, true);
    }
}
