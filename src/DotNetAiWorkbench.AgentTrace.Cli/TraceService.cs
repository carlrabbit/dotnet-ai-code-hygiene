using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.AgentTrace;

internal sealed class TraceService
{
    private readonly DotNetAiWorkbench.ExecutionMetrics.ExecutionScope? scope;
    private readonly (string Root, ITraceStore Store) _repository;

    public TraceService(string? repo, DotNetAiWorkbench.ExecutionMetrics.ExecutionScope? scope = null)
    {
        this.scope = scope;

        using var open = scope?.Child("store.open");

        _repository = TraceRepository.Open(repo);
        open?.Finish(DotNetAiWorkbench.ExecutionMetrics.ExecutionOutcome.Complete);
    }

    private static DateTimeOffset Now() => DateTimeOffset.UtcNow;

    /// <summary>The configured store as reported to people: provider and full location.</summary>
    public string StoreDescription => $"{_repository.Store.Provider} store at '{_repository.Store.Location}'";

    public string TokenStateDirectory
    {
        get
        {
            string key = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(_repository.Store.Provider + "\n" + _repository.Store.Location))
            ).ToLowerInvariant();

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            if (string.IsNullOrWhiteSpace(local))
            {
                local = Path.GetTempPath();
            }

            return Path.Combine(local, "DotNetAiWorkbench", "AgentTrace", "token-state", key);
        }
    }

    public void RecordMarker(
        string session,
        string? actor,
        string type,
        string? note = null
    )
    {
        if (type is not (
            "start"
            or "stop"
            or "pause"
            or "resume"
            or "mark"
        ))
        {
            throw new TraceException($"Unknown marker type '{type}'.");
        }

        Append(
            NewEvent(session, actor, type) with
            {
                Note = note
            }
        );
    }

    public void RecordCommandStart(
        string session,
        string? actor,
        string command,
        string? label,
        bool sensitive
    )
=>
    Append(
        NewEvent(session, actor, "command-start") with
        {
            CommandText = sensitive ? null : command,
            CommandFingerprint = CommandFingerprint.Compute(command),
            Sensitive = sensitive,
            Label = label
        }
    );

    public void RecordCommandEnd(
        string session,
        string? actor,
        string command,
        string? label,
        bool sensitive,
        int? exitCode,
        string? status
    )
    {
        if (exitCode is null && string.IsNullOrWhiteSpace(status))
        {
            throw new TraceException("Command ends require --exit-code and/or --status.");
        }

        Append(
            NewEvent(session, actor, "command-end") with
            {
                CommandFingerprint = CommandFingerprint.Compute(command),
                Sensitive = sensitive,
                Label = label,
                ExitCode = exitCode,
                Status = status
            }
        );
    }

    public void RecordOperation(
        string session,
        string? actor,
        string edge,
        string kind,
        string name,
        string? label,
        string? status
    )
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            throw new TraceException("--kind must be a nonempty operation kind, such as 'external' or 'mcp'.");
        }

        if (edge == "end" && string.IsNullOrWhiteSpace(status))
        {
            throw new TraceException("Operation ends require --status.");
        }

        Append(
            NewEvent(session, actor, "operation-" + edge) with
            {
                Kind = kind,
                Name = name,
                Label = label,
                Status = status
            }
        );
    }

    /// <summary>Appends one event already normalized by a native hook adapter. Routing, keys and sensitivity are decided by the caller.</summary>
    public void RecordHookEvent(TraceEvent item)
    {
        ValidateCallerKey(item.Session, "session");

        if (item.Actor is not null)
        {
            ValidateCallerKey(item.Actor, "actor");
        }

        Append(item);
    }

    /// <summary>Best-effort native token observation append with a strict lock/write budget.</summary>
    public bool TryRecordTokenEvent(TraceEvent item, TimeSpan budget)
    {
        ValidateCallerKey(item.Session, "session");

        if (item.Actor is not null)
        {
            ValidateCallerKey(item.Actor, "actor");
        }

        var timer = System.Diagnostics.Stopwatch.StartNew();

        if (!SessionLock.TryAcquire(_repository.Store.LockDirectory, item.Session, budget, out SessionLock? held))
        {
            throw new TokenAppendDeferredException();
        }

        using (held)
        {
            TimeSpan remaining = budget - timer.Elapsed;

            if (remaining <= TimeSpan.Zero)
            {
                throw new TokenAppendDeferredException();
            }

            try
            {
                _repository.Store.TryAppend(item, remaining);
                return true;
            }
            catch (Exception ex) when (
                ex is IOException
                    or Microsoft.Data.Sqlite.SqliteException
                    or UnauthorizedAccessException
                    or TimeoutException
            )
            {
                throw new TokenAppendDeferredException(ex);
            }
        }
    }

    public IReadOnlyList<StoredEvent> Events()
    {
        using ExecutionScope? read = scope?.Child("store.read");
        IReadOnlyList<StoredEvent> events = _repository.Store.ReadAll();

        read?.Finish(ExecutionOutcome.Complete);
        return events;
    }

    /// <summary>One read of the configured store, projected once per session. Reports and SQL both start here.</summary>
    public TraceSnapshot Snapshot() => TraceSnapshot.Build(Events());

    private TraceEvent NewEvent(
        string session,
        string? actor,
        string type
    )
    {
        ValidateCallerKey(session, "--session");

        if (actor is not null)
        {
            ValidateCallerKey(actor, "--actor");
        }

        return new TraceEvent { Session = session, Actor = actor, Type = type, TimestampUtc = Now() };
    }

    private void Append(TraceEvent item)
    {
        using ExecutionScope? lockSpan = scope?.Child("store.lock");
        using SessionLock sessionLock = new(_repository.Store.LockDirectory, item.Session);

        lockSpan?.Finish(ExecutionOutcome.Complete);

        using ExecutionScope? appendSpan = scope?.Child("store.append");
        bool discarded = _repository.Store.Append(item);

        appendSpan?.Finish(ExecutionOutcome.Complete);

        if (discarded)
        {
            Console.Error.WriteLine(
                "AgentTrace warning: discarded an incomplete malformed JSONL tail before appending; prior complete records were preserved."
            );
        }
    }

    private static void ValidateCallerKey(string value, string option)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new TraceException($"{option} must be a nonempty caller-selected key.");
        }
    }

    public IReadOnlyList<TraceSessionSummary> Sessions()
=>
    Events().GroupBy(item => item.Event.Session, StringComparer.Ordinal)
            .OrderBy(
                group => group.Key,
                StringComparer.Ordinal
            )
            .Select(
                group => new TraceSessionSummary(
                    group.Key,
                    group.Select(item => item.Event.Actor).Where(actor => actor is not null).Cast<string>().Distinct(
                        StringComparer.Ordinal
                    ).Order(
                        StringComparer.Ordinal
                    ).ToArray(),
                    group.Count(),
                    group.Min(item => item.Event.TimestampUtc),
                    group.Max(item => item.Event.TimestampUtc)
                )
            ).ToArray();

    /// <summary>Projection of one session for export. An absent session is an explicit no-events error.</summary>
    private EventProjection Projection(string session)
    {
        EventProjection projection = EventProjectionBuilder.Build(Events(), session);

        if (projection.Events.Count == 0)
        {
            throw new TraceException(
                $"No recorded events for session '{session}' in the currently configured {_repository.Store.Provider} store at '{_repository.Store.Location}'."
            );
        }

        return projection;
    }

    public string ExportJson(string session)
    {
        EventProjection projection = Projection(session);

        return JsonSerializer.Serialize(
            new
            {
                schemaVersion = 1,
                session,
                store = _repository.Store.Provider,
                events = projection.Events.Select(item => item.Event).ToArray(),
                derived = Derived(projection)
            },
            new JsonSerializerOptions(TraceJson.Options) { WriteIndented = true }
        );
    }

    public string ExportJsonl(string session)
    {
        EventProjection projection = Projection(session);

        List<string> lines = [
            JsonSerializer.Serialize(
                new { schemaVersion = 1, recordType = "metadata", session, store = _repository.Store.Provider },
                TraceJson.Options
            )
        ];

        foreach (StoredEvent item in projection.Events)
        {
            lines.Add(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        recordType = "event",
                        @event = item.Event
                    },
                    TraceJson.Options
                )
            );
        }

        lines.Add(
            JsonSerializer.Serialize(
                new
                {
                    schemaVersion = 1,
                    recordType = "derived",
                    value = Derived(projection)
                },
                TraceJson.Options
            )
        );

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    private static object Derived(EventProjection projection)
    {
        IReadOnlyList<Interval> commands = TraceIntervals.Matched(projection, projection.Commands);
        IReadOnlyList<Interval> operations = TraceIntervals.Matched(projection, projection.Operations);
        IReadOnlyList<Interval> pauses = TraceIntervals.Matched(projection, projection.Pauses);

        return new
        {
            recordType = "derivedInterpretation",
            commands = projection.Commands.Select(
                pair => new
                {
                    startIndex = pair.StartIndex,
                    endIndex = pair.EndIndex,
                    durationMilliseconds = pair.DurationMilliseconds,
                    pair.Ambiguous,
                    pair.ClockInvalid,
                    sensitive = projection.Events[pair.StartIndex].Event.Sensitive
                        || projection.Events[pair.EndIndex].Event.Sensitive
                }
            ),
            unmatchedCommandStarts = projection.UnmatchedCommandStarts,
            unmatchedCommandEnds = projection.UnmatchedCommandEnds,
            repeatedCommands = RepeatedCommands(projection),
            operations = projection.Operations.Select(
                pair => new { startIndex = pair.StartIndex, endIndex = pair.EndIndex, durationMilliseconds = pair.DurationMilliseconds, pair.Ambiguous, pair.ClockInvalid }
            ),
            unmatchedOperationStarts = projection.UnmatchedOperationStarts,
            unmatchedOperationEnds = projection.UnmatchedOperationEnds,
            pauses = projection.Pauses.Select(
                pair => new { startIndex = pair.StartIndex, endIndex = pair.EndIndex, durationMilliseconds = pair.DurationMilliseconds, pair.Ambiguous, pair.ClockInvalid }
            ),
            unmatchedPauses = projection.UnmatchedPauses,
            unmatchedResumes = projection.UnmatchedResumes,
            actorCoverageMilliseconds = ActorCoverage(projection, commands, operations, pauses),
            commandUnionMilliseconds = TraceIntervals.Union(TraceIntervals.WithActorPauses(commands, pauses)),
            declaredOperationUnionMilliseconds = TraceIntervals.Union(
                TraceIntervals.WithActorPauses(operations, pauses)
            ),
            crossActorCommandOverlaps = CrossActorOverlaps(projection, commands)
        };
    }

    private static object ActorCoverage(
        EventProjection projection,
        IReadOnlyList<Interval> commands,
        IReadOnlyList<Interval> operations,
        IReadOnlyList<Interval> pauses
    )
=>
    projection.Events.Select(item => item.Event.Actor).Distinct(StringComparer.Ordinal).OrderBy(
        actor => actor,
        StringComparer.Ordinal
    ).Select(
        actor => new
        {
            actor = actor ?? "(unspecified)",
            commandCoverageMilliseconds = TraceIntervals.Union(
                TraceIntervals.WithActorPauses(commands.Where(interval => interval.Actor == actor), pauses)
            ),
            operationCoverageMilliseconds = TraceIntervals.Union(
                TraceIntervals.WithActorPauses(operations.Where(interval => interval.Actor == actor), pauses)
            ),
            pausedMilliseconds = TraceIntervals.Union(
                TraceIntervals.PausesFor(pauses, actor).Select(interval => interval with { Pauses = [] })
            )
        }
    ).ToArray();

    private static IReadOnlyList<object> CrossActorOverlaps(EventProjection projection, IReadOnlyList<Interval> commands)
    {
        List<object> overlaps = new();

        for (int i = 0; i < commands.Count; i++)
        {
            for (int j = i + 1; j < commands.Count; j++)
            {
                Interval left = commands[i], right = commands[j];

                if (left.Actor == right.Actor
                    || left.Start >= right.End
                    || right.Start >= left.End)
                {
                    continue;
                }

                overlaps.Add(
                    new
                    {
                        firstStartIndex = left.StartIndex,
                        secondStartIndex = right.StartIndex,
                        firstActor = left.Actor,
                        secondActor = right.Actor,
                        overlapMilliseconds = (Math.Min(left.End.UtcTicks, right.End.UtcTicks) - Math.Max(
                            left.Start.UtcTicks,
                            right.Start.UtcTicks
                        )) / TimeSpan.TicksPerMillisecond
                    }
                );
            }
        }

        return overlaps;
    }

    private static IReadOnlyList<RepeatedCommand> RepeatedCommands(EventProjection projection)
=>
    projection.Commands
            .GroupBy(
                pair =>
                {
                    TraceEvent start = projection.Events[pair.StartIndex].Event;

                    return (start.CommandFingerprint, start.Actor, start.Label);
                }
            )
            .Where(
                group => group.Count() > 1
            )
            .Select(
                group =>
                {
                    TraceEvent start = projection.Events[group.First().StartIndex].Event;

                    double knownDuration = group.Where(
                        pair => !pair.ClockInvalid && pair.DurationMilliseconds is not null
                    ).Sum(
                        pair => pair.DurationMilliseconds!.Value
                    );

                    return new RepeatedCommand(
                        CommandDisplay.Of(start.CommandText, start.CommandFingerprint, start.Sensitive),
                        group.Count(),
                        knownDuration,
                        start.Actor,
                        start.Label
                    );
                }
            )
            .ToArray();

    private sealed record RepeatedCommand(
        string Identity,
        int Count,
        double DurationMilliseconds,
        string? Actor,
        string? Label
    );
}

internal sealed class TokenAppendDeferredException(Exception? inner = null) : Exception(
    "Token observation append exceeded its bounded attempt.",
    inner
);
