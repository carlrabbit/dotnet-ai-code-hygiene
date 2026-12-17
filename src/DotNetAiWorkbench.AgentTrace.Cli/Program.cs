using System.CommandLine;
using System.CommandLine.Parsing;
using System.Reflection;
using System.Text.Json;
using DotNetAiWorkbench.AgentSkills;
using DotNetAiWorkbench.AgentTrace;
using DotNetAiWorkbench.BuildInfo;
using DotNetAiWorkbench.ExecutionMetrics.CommandLine;

var root = new RootCommand(
    "Local append-only event recorder for agent sessions. It never executes recorded commands. Use caller-selected session and optional actor keys.\n" + BuildInformation.HelpPointer
);

Option<bool> version = new Option<bool>("--version") { Description = "Show AgentTrace version." };
Option<bool> buildInfo = new Option<bool>("--build-info") { Description = BuildInformation.BuildInfoDescription };

root.Options.Add(version);
root.Options.Add(buildInfo);

root.SetAction(
    parse => parse.GetValue(buildInfo)
        ? ShowBuildInfo()
        : parse.GetValue(version)
            ? ShowVersion()
            : 0
);

MetricsCommandOptions metrics = new(
    "agenttrace",
    ProductVersion(),
    BuildInformation.SourceRevision(Assembly.GetExecutingAssembly()),
    BuildInformation.DeploymentId(Assembly.GetExecutingAssembly())
);

metrics.AddTo(root);

Option<string> Session() => new("--session") { Required = true, Description = "Caller-selected session key." };

Option<string?> Actor() => new("--actor") { Description = "Optional caller-selected actor key." };

Option<string?> Repo() => ProtectedOptions.Repo;

Option<string?> Optional(string name, string description) => new(name) { Description = description };

Option<string> Required(string name, string description) => new(name) { Required = true, Description = description };

DotNetAiWorkbench.ExecutionMetrics.ExecutionScope? activeScope = null;

TraceService Service(string? repo) => new(repo, activeScope);

void Handle(Command command, Func<ParseResult, Task<int>> action) =>
    command.SetAction(
        parse => metrics.ExecuteAsync(
            parse,
            OperationName(parse),
            () => ForbiddenDirectories(parse),
            () => ForbiddenFiles(parse),
            invocation =>
            {
                activeScope = invocation.Root;
                return Catch(() => action(parse));
            },
            Console.Error
        )
    );

void AddLifecycle(string name, string description)
{
    Command command = new Command(name, description);
    var session = Session();
    var actor = Actor();
    var repo = Repo();

    command.Options.Add(session);
    command.Options.Add(actor);
    command.Options.Add(repo);

    if (name == "mark")
    {
        var note = Required("--note", "Marker note.");

        command.Options.Add(note);

        Handle(
            command,
            p => Record(
                () => Service(p.GetValue(repo)).RecordMarker(
                    p.GetValue(session)!,
                    p.GetValue(actor),
                    name,
                    p.GetValue(note)!
                )
            )
        );
    }
    else
    {
        var note = Optional("--note", "Optional lifecycle annotation.");

        command.Options.Add(note);

        Handle(
            command,
            p => Record(
                () => Service(p.GetValue(repo)).RecordMarker(
                    p.GetValue(session)!,
                    p.GetValue(actor),
                    name,
                    p.GetValue(note)
                )
            )
        );
    }

    root.Subcommands.Add(command);
}

AddLifecycle("start", "Append a session-start annotation. Does not register or gate a session.");
AddLifecycle("pause", "Append an actor-specific or session-level pause annotation.");
AddLifecycle("resume", "Append an actor-specific or session-level resume annotation.");
AddLifecycle("stop", "Append a session-stop annotation. Recording remains available afterwards.");
AddLifecycle("mark", "Append a timestamped note.");

Command commandGroup = new Command("command", "Record commands executed independently by the agent.");
Command commandStart = new Command("start", "Append the exact command text and its deterministic content fingerprint.");

{
    var session = Session();
    var actor = Actor();
    var repo = Repo();
    var text = Required("--command", "Exact full command text; this command is recorded but never executed.");
    var label = Optional("--label", "Optional safe disambiguating label, repeated on the matching end.");

    Option<bool> sensitive = new Option<bool>("--sensitive")
    {
        Description = "Store only the unkeyed SHA-256 fingerprint and sensitivity flag; --label is optional."
    };

    commandStart.Options.Add(session);
    commandStart.Options.Add(actor);
    commandStart.Options.Add(repo);
    commandStart.Options.Add(text);
    commandStart.Options.Add(label);
    commandStart.Options.Add(sensitive);

    Handle(
        commandStart,
        p => Record(
            () => Service(p.GetValue(repo)).RecordCommandStart(
                p.GetValue(session)!,
                p.GetValue(actor),
                p.GetValue(text)!,
                p.GetValue(label),
                p.GetValue(sensitive)
            )
        )
    );
}

Command commandEnd = new Command(
    "end",
    "Append a command result and correlate by exact text fingerprint, actor and optional label."
);

{
    var session = Session();
    var actor = Actor();
    var repo = Repo();

    var text = Required(
        "--command",
        "Exact full command text used for fingerprint correlation; it is not stored on the end event."
    );

    var label = Optional("--label", "Optional label supplied at command start.");

    Option<bool> sensitive = new Option<bool>("--sensitive")
    {
        Description = "Flag the fingerprint as sensitive; command text is never stored on end events."
    };

    Option<int?> exitCode = new Option<int?>("--exit-code") { Description = "Reported command exit code." };

    var status = Optional(
        "--status",
        "Reported completion status, such as complete, failed, interrupted, or incomplete."
    );

    commandEnd.Options.Add(session);
    commandEnd.Options.Add(actor);
    commandEnd.Options.Add(repo);
    commandEnd.Options.Add(text);
    commandEnd.Options.Add(label);
    commandEnd.Options.Add(sensitive);
    commandEnd.Options.Add(exitCode);
    commandEnd.Options.Add(status);

    Handle(
        commandEnd,
        p => Record(
            () => Service(p.GetValue(repo)).RecordCommandEnd(
                p.GetValue(session)!,
                p.GetValue(actor),
                p.GetValue(text)!,
                p.GetValue(label),
                p.GetValue(sensitive),
                p.GetValue(exitCode),
                p.GetValue(status)
            )
        )
    );
}

commandGroup.Subcommands.Add(commandStart);
commandGroup.Subcommands.Add(commandEnd);
root.Subcommands.Add(commandGroup);

Command operationGroup = new Command(
    "operation",
    "Record agent-declared operations (external, mcp, or another caller-selected kind)."
);

foreach (string edge in new[] { "start", "end" })
{
    Command command = new Command(
        edge,
        edge == "start"
            ? "Append a declared operation start."
            : "Append a declared operation end; no operation ID is generated."
    );

    var session = Session();
    var actor = Actor();
    var repo = Repo();
    var kind = Required("--kind", "Nonempty operation kind, such as external or mcp.");
    var name = Required("--name", "Caller-supplied operation name.");
    var label = Optional("--label", "Optional safe FIFO disambiguating label.");

    command.Options.Add(session);
    command.Options.Add(actor);
    command.Options.Add(repo);
    command.Options.Add(kind);
    command.Options.Add(name);
    command.Options.Add(label);

    Option<string?> status = Optional(
        "--status",
        "Required on operation end: the agent-reported outcome, such as complete or failed."
    );

    if (edge == "end")
    {
        command.Options.Add(status);
    }

    Handle(
        command,
        p => Record(
            () => Service(p.GetValue(repo)).RecordOperation(
                p.GetValue(session)!,
                p.GetValue(actor),
                edge,
                p.GetValue(kind)!,
                p.GetValue(name)!,
                p.GetValue(label),
                edge == "end" ? p.GetValue(status) : null
            )
        )
    );

    operationGroup.Subcommands.Add(command);
}

root.Subcommands.Add(operationGroup);

var sessions = new Command("sessions", "Discover session keys in the selected store.");
var sessionsRepo = Repo();

Option<string> sessionsFormat = new Option<string>("--format")
{
    DefaultValueFactory = _ => "text",
    Description = "text or json."
};

sessions.Options.Add(sessionsRepo);
sessions.Options.Add(sessionsFormat);

Handle(
    sessions,
    p => Task.FromResult(
        WriteSessions(Service(p.GetValue(sessionsRepo)).Sessions(), p.GetValue(sessionsFormat) ?? "text")
    )
);

root.Subcommands.Add(sessions);

Command reportCommand = new Command(
    "report",
    "Analytical report over selected sessions: summary (default), commands, operations, timeline, failures, sessions, gaps, raw or provider-native tokens. Default: most recently active session; a time window without an explicit session selector searches all sessions. Use --format json for structured analysis." + Environment.NewLine + ReportPlanner.DescribeOptions()
);

{
    Argument<string?> reportName = new Argument<string?>("report")
    {
        Arity = ArgumentArity.ZeroOrOne,
        Description = "summary (default), commands, operations, timeline, failures, sessions, gaps, raw or tokens."
    };

    var repo = Repo();

    var session = Optional(
        "--session",
        "Exact session key, as listed by 'sessions'. Mutually exclusive with --last and --all."
    );

    Option<string?> last = new Option<string?>("--last")
    {
        Arity = ArgumentArity.ZeroOrOne,
        Description = "The N most recently active sessions (positive integer; default 1 when no value is given). Mutually exclusive with --session and --all."
    };

    Option<bool> all = new Option<bool>("--all")
    {
        Description = "Every session in the store. Mutually exclusive with --session and --last."
    };

    Option<bool> today = new Option<bool>("--today")
    {
        Description = "Local calendar day today (local timezone rules). Half-open window; excludes --since and --until."
    };

    Option<bool> yesterday = new Option<bool>("--yesterday")
    {
        Description = "Local calendar day yesterday. Excludes --today, --since and --until."
    };

    var since = Optional(
        "--since",
        "Window start, inclusive: ISO date or time (offsetless times are local; an explicit offset or Z is honored), or a duration such as 7d, 12h, 30m, 10s or 500ms before now."
    );

    var until = Optional("--until", "Window end, exclusive: ISO date or time, with the same interpretation as --since.");

    var actor = Optional(
        "--actor",
        "Exact actor key. Selects that actor's activity and its own pauses; it does not change which session is latest."
    );

    var source = Optional("--source", "claude, codex or manual. A missing stored source is manual.");

    var command = Optional(
        "--command",
        "Case-insensitive substring of captured command text. Fingerprint-only and sensitive commands never match."
    );

    var kind = Optional("--kind", "Exact operation kind, such as external, mcp or file-read.");

    var status = Optional(
        "--status",
        "Exact effective status: the recorded status, or reported success or reported failure from the exit code when no status was recorded."
    );

    var minDuration = Optional(
        "--min-duration",
        "Known matched execution duration threshold, such as 10s or 500ms. Unmatched and invalid-clock rows never satisfy it. Does not filter raw event counts or contextual coverage."
    );

    var top = Optional(
        "--top",
        "Positive limit on ranked rows. Applies to summary, commands and operations; the timeline is never truncated."
    );

    Option<bool> detailed = new Option<bool>("--detailed")
    {
        Description = "Summary only: add the timeline, repeated identities, anomalies and gaps."
    };

    Option<string> format = new Option<string>("--format")
    {
        DefaultValueFactory = _ => "text",
        Description = "text, markdown, json or csv."
    };

    var output = Optional("--out", "Write to a file instead of stdout.");

    ProtectedOptions.Outputs[reportCommand.Name] = output;
    reportCommand.Arguments.Add(reportName);

    foreach (Option option in new Option[] {
        repo,
        session,
        last,
        all,
        today,
        yesterday,
        since,
        until,
        actor,
        source,
        command,
        kind,
        status,
        minDuration,
        top,
        detailed,
        format,
        output
    })
    {
        reportCommand.Options.Add(option);
    }

    Handle(
        reportCommand,
        p =>
        {
            ReportRequest request = new(
                p.GetValue(reportName),
                p.GetValue(session),
                p.GetValue(last),
                p.GetValue(all),
                p.GetValue(today),
                p.GetValue(yesterday),
                p.GetValue(since),
                p.GetValue(until),
                p.GetValue(actor),
                p.GetValue(source),
                p.GetValue(command),
                p.GetValue(kind),
                p.GetValue(status),
                p.GetValue(minDuration),
                p.GetValue(top),
                p.GetValue(detailed),
                p.GetValue(format),
                GivenOptions(
                    p,
                    ("--session", session),
                    ("--last", last),
                    ("--all", all),
                    ("--today", today),
                    ("--yesterday", yesterday),
                    ("--since", since),
                    ("--until", until),
                    ("--actor", actor),
                    ("--source", source),
                    ("--command", command),
                    ("--kind", kind),
                    ("--status", status),
                    ("--min-duration", minDuration),
                    ("--top", top),
                    ("--detailed", detailed),
                    ("--format", format)
                )
            );

            return Task.FromResult(RenderReport(request, () => Service(p.GetValue(repo)), p.GetValue(output)));
        }
    );

    root.Subcommands.Add(reportCommand);
}

Command sqlCommand = new Command(
    "sql",
    "Run SQLite SQL over a transient in-memory copy of the configured store, including provider-native claude_usage and response-level codex_usage facts and token_captures quality records. Codex additive values come only from token_usage_record.payload.usage; cumulative counters and legacy token_count events are not consumption. Use one SQL argument, --file, or --schema. Discover exact columns with --schema --format json. Effective usage tables are safe to sum; raw events retain snapshots. AgentTrace does not attach or write back to the persistent store. Trusted SQL is not sandboxed and explicit SQLite operations may access external files. contains_text(text, pattern) performs Unicode-aware case-insensitive substring matching."
);

{
    Argument<string?> query = new Argument<string?>("sql")
    {
        Arity = ArgumentArity.ZeroOrOne,
        Description = "SQL text to execute (quote it). One or more statements."
    };

    var file = Optional("--file", "SQL file to execute, resolved from the working directory.");

    Option<bool> schema = new Option<bool>("--schema")
    {
        Description = "List the analytical tables and columns with their meaning and types. Works on an empty store."
    };

    var repo = Repo();

    Option<string> format = new Option<string>("--format")
    {
        DefaultValueFactory = _ => "text",
        Description = "text, markdown, json or csv."
    };

    var output = Optional("--out", "Write to a file instead of stdout.");

    ProtectedOptions.Outputs[sqlCommand.Name] = output;
    sqlCommand.Arguments.Add(query);

    foreach (Option option in new Option[] { file, schema, repo, format, output })
    {
        sqlCommand.Options.Add(option);
    }

    Handle(
        sqlCommand,
        p => Task.FromResult(
            RunSql(
                () => Service(p.GetValue(repo)),
                p.GetValue(query),
                p.GetValue(file),
                p.GetValue(schema),
                p.GetValue(format) ?? "text",
                p.GetValue(output)
            )
        )
    );

    root.Subcommands.Add(sqlCommand);
}

Command exportCommand = new Command(
    "export",
    "Export raw versioned events, including token observations and sanitized capture diagnostics, plus labeled derived interpretations for one session."
);

{
    var session = Session();
    var repo = Repo();

    Option<string> format = new Option<string>("--format")
    {
        DefaultValueFactory = _ => "json",
        Description = "json or jsonl."
    };

    var output = Optional("--out", "Write to a file instead of stdout.");

    ProtectedOptions.Outputs[exportCommand.Name] = output;
    exportCommand.Options.Add(session);
    exportCommand.Options.Add(repo);
    exportCommand.Options.Add(format);
    exportCommand.Options.Add(output);

    Handle(
        exportCommand,
        p => Task.FromResult(
            RenderExport(
                Service(p.GetValue(repo)),
                p.GetValue(session)!,
                p.GetValue(format) ?? "json",
                p.GetValue(output)
            )
        )
    );

    root.Subcommands.Add(exportCommand);
}

// Operator-local policy. Command capture is the only setting; it lives outside every repository (see CommandCapturePolicy).
Command configCommand = new Command(
    "config",
    "Show or set operator-local AgentTrace policy. Only command capture is configurable."
);

{
    Command capture = new Command(
        "capture",
        "Show the effective command-capture mode for a repository, or set it with --mode. Full capture is operator-only."
    );

    var mode = Optional("--mode", "full or fingerprint. Omit to show the effective mode without changing anything.");
    var repo = Repo();

    var settings = Optional(
        "--settings",
        "Absolute operator settings file for disposable administration; default is the OS LocalApplicationData file."
    );

    capture.Options.Add(mode);
    capture.Options.Add(repo);
    capture.Options.Add(settings);
    Handle(capture, p => Task.FromResult(RunCaptureConfig(p.GetValue(mode), p.GetValue(repo), p.GetValue(settings))));
    configCommand.Subcommands.Add(capture);
}

root.Subcommands.Add(configCommand);

// Native hook ingestion: one documented payload on stdin, no stdout, never exit 2, never blocking. Deliberately bypasses the
// metrics wrapper and the generic Catch so that no metrics are enabled implicitly and only exit 0 or 1 is returned.
Command ingest = new Command(
    "ingest",
    "Record one native runtime hook payload from stdin. Used by registered hooks; not for manual recording."
);

foreach (string source in new[] { "claude", "codex" })
{
    Command ingestSource = new Command(
        source,
        $"Read one {source} hook JSON payload from stdin. Prints nothing on success or skip; exits 1 with a sanitized message on malformed supported input."
    );

    // Test seam only: registered hooks never pass it, so the installed default operator settings file is used.
    Option<string?> settings = new Option<string?>("--settings")
    {
        Description = "Absolute operator settings file (disposable test seam).",
        Hidden = true
    };

    ingestSource.Options.Add(settings);
    ingestSource.SetAction(parse => IngestHookPayload(source, parse.GetValue(settings)));
    ingest.Subcommands.Add(ingestSource);
}

root.Subcommands.Add(ingest);

Command hookGroup = new Command(
    "hooks",
    "Explicitly install, inspect or remove user-level AgentTrace hook registration for Claude Code or Codex."
);

foreach (string action in new[] { "install", "status", "uninstall" })
{
    Command actionCommand = new Command(
        action,
        $"{char.ToUpperInvariant(action[0]) + action[1..]} the AgentTrace hook registration for a runtime."
    );

    foreach (string runtime in new[] { "claude", "codex" })
    {
        Command target = new Command(runtime, $"Target the {runtime} user-level hook configuration.");

        var config = Optional(
            "--config",
            "Absolute hook configuration file; overrides the default user location for disposable fixtures or non-default setups."
        );

        target.Options.Add(config);
        target.SetAction(parse => NativeHookRegistration.Run(action, runtime, parse.GetValue(config)));
        actionCommand.Subcommands.Add(target);
    }

    hookGroup.Subcommands.Add(actionCommand);
}

root.Subcommands.Add(hookGroup);

root.Subcommands.Add(
    AgentSkillCommand.Create(
        AgentSkillDefinition.FromEmbeddedResource(
            Assembly.GetExecutingAssembly(),
            "agenttrace.SKILL.md",
            "agenttrace",
            "dotnet-agenttrace"
        ),
        metrics
    )
);

return await root.Parse(args).InvokeAsync();

static int ShowVersion() { Console.WriteLine(ProductVersion()); return 0; }

static string ProductVersion() => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split(
    '+'
)[0] ?? "0.0.0";

// The report must never land in the repository whose store is written (including .agenttrace and .git), nor in the
// explicit --out target. Without --repo the invocation directory is the conservative boundary.
// The metrics destination is refused before the action when it would land in the repository, the configured store or its lock.
static string[] ForbiddenDirectories(ParseResult parse) => TraceProtection(parse).Directories;

static string[] ForbiddenFiles(ParseResult parse) => TraceProtection(parse).Files;

// Protected locations for --metrics, from the resolved trace repository (no store is opened or created here): the working
// directory, the resolved repository root, the configured store and lock, and the explicit --out file.
static (string[] Directories, string[] Files) TraceProtection(ParseResult parse)
{
    string cwd = Environment.CurrentDirectory;
    string? repo = parse.GetValue(ProtectedOptions.Repo);
    List<string> directories = [Path.GetFullPath(cwd)];
    List<string> files = new();

    try
    {
        ResolvedTrace resolved = TraceRepository.Resolve(repo);

        directories.Add(resolved.Root);
        (string[] storeDirectories, string[] storeFiles) = TraceRepository.ProtectedStoragePaths(resolved);
        directories.AddRange(storeDirectories);
        files.AddRange(storeFiles);
    }
    catch (TraceException)
    {
        // Unresolvable configuration: protect the actual worktree and any explicit repository; the command reports the real error.
        string? worktree = DotNetAiWorkbench.ExecutionMetrics.ExecutionReportDestination.WorktreeRootOf(cwd);

        if (worktree is not null)
        {
            directories.Add(worktree);
        }

        if (!string.IsNullOrWhiteSpace(repo))
        {
            directories.Add(Path.GetFullPath(repo));
        }
    }

    if (ProtectedOptions.Outputs.TryGetValue(parse.CommandResult.Command.Name, out Option<string?>? outputOption)
        && parse.GetValue(outputOption) is string output)
    {
        files.Add(Path.GetFullPath(output, cwd));
    }

    return (directories.ToArray(), files.ToArray());
}

static string OperationName(ParseResult parse)
{
    List<string> names = new();
    CommandResult? current = parse.CommandResult;

    while (current is not null && current.Parent is not null)
    {
        names.Insert(0, current.Command.Name);
        current = current.Parent as CommandResult;
    }

    return names.Count == 0 ? "root" : string.Join('.', names);
}

static int ShowBuildInfo() { Console.WriteLine(BuildInformation.Json("agenttrace", Assembly.GetExecutingAssembly())); return 0; }

static Task<int> Record(Action action) { action(); return Task.FromResult(0); }

static int IngestHookPayload(string source, string? settingsArgument)
{
    string payload;

    try
    {
        payload = Console.In.ReadToEnd();
    }
    catch (Exception ex) when (ex is IOException or InvalidOperationException)
    {
        payload = string.Empty;
    }

    try
    {
        string? settingsPath = null;

        if (!string.IsNullOrWhiteSpace(settingsArgument))
        {
            if (!Path.IsPathFullyQualified(settingsArgument))
            {
                throw new HookIngestException("--settings must be an absolute file path.");
            }

            settingsPath = Path.GetFullPath(settingsArgument);
        }

        HookIngestOutcome outcome = NativeHookRecorder.Ingest(source, payload, settingsPath);

        if (outcome.Warning is not null)
        {
            Console.Error.WriteLine(NativeHookRecorder.WarningLine(source, outcome.Warning));
        }

        return 0;
    }
    catch (HookIngestException ex)
    {
        Console.Error.WriteLine($"AgentTrace ingest {source}: {ex.Message} Event not recorded.");
        return 1;
    }
    catch (TraceException ex)
    {
        Console.Error.WriteLine($"AgentTrace ingest {source}: {ex.Message} Event not recorded.");
        return 1;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(
            $"AgentTrace ingest {source}: recorder failure ({ex.GetType().Name}); event not recorded."
        );

        return 1;
    }
}

static Task<int> Catch(Func<Task<int>> action) => CatchAsync(action);

static async Task<int> CatchAsync(Func<Task<int>> action)
{
    try
    {
        return await action().ConfigureAwait(false);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex is TraceException ? ex.Message : $"AgentTrace error: {ex.Message}");
        return 2;
    }
}

static int WriteSessions(IReadOnlyList<TraceSessionSummary> sessions, string format)
{
    if (format == "json")
    {
        Console.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    schemaVersion = 1,
                    sessions
                },
                new JsonSerializerOptions(TraceJson.Options) { WriteIndented = true }
            )
        );
    }
    else if (format == "text")
    {
        foreach (TraceSessionSummary item in sessions)
        {
            Console.WriteLine(
                $"{item.Session}\tactors={string.Join(',', item.Actors)}\tevents={item.EventCount}\twindow={item.FirstEventUtc:O}..{item.LastEventUtc:O}"
            );
        }
    }
    else
    {
        throw new TraceException("sessions --format must be text or json.");
    }

    return 0;
}

// report: validated selection first (no store is opened for a refused request), then one store read and one snapshot.
static int RenderReport(
    ReportRequest request,
    Func<TraceService> service,
    string? output
)
{
    ReportSelection selection = ReportPlanner.Plan(request, DateTimeOffset.UtcNow, TimeZoneInfo.Local);
    TraceService store = service();

    ReportDocument document = TraceReports.Build(
        request.Report ?? ReportPlanner.Summary,
        store.Snapshot(),
        selection,
        store.StoreDescription
    );

    WriteContent(ReportRenderer.Render(document, request.Format ?? "text"), output);
    return 0;
}

// Explicitly named options that were given on the command line. Presence, not value, decides whether a report accepts an option.
static IReadOnlySet<string> GivenOptions(ParseResult parse, params (string Name, Option Option)[] options)
    =>
        options.Where(entry => parse.GetResult(entry.Option) is { Implicit: false }).Select(entry => entry.Name).ToHashSet(
            StringComparer.Ordinal
        );

// sql: exactly one input mode. The analytical database is transient; the persistent store is read once, never attached.
static int RunSql(
    Func<TraceService> service,
    string? query,
    string? file,
    bool schema,
    string format,
    string? output
)
{
    int modes = (query is null ? 0 : 1) + (file is null ? 0 : 1) + (schema ? 1 : 0);

    if (modes != 1)
    {
        throw new TraceException("sql requires exactly one input: a SQL argument, --file <path> or --schema.");
    }

    if (!ReportPlanner.Formats.Contains(format, StringComparer.Ordinal))
    {
        throw new TraceException("sql --format must be text, markdown, json or csv.");
    }

    string sql = string.Empty;

    if (file is not null)
    {
        string path = Path.GetFullPath(file);

        if (!File.Exists(path))
        {
            throw new TraceException($"SQL file '{path}' does not exist.");
        }

        sql = File.ReadAllText(path, new System.Text.UTF8Encoding(false, true));
    }
    else if (query is not null)
    {
        sql = query;
    }

    if (!schema && string.IsNullOrWhiteSpace(sql))
    {
        throw new TraceException("sql text is empty.");
    }

    TraceService store = service();
    using AnalyticalDatabase database = new(store.Snapshot());

    ReportDocument document = schema
        ? new ReportDocument("AgentTrace SQL schema", [], database.Schema(), SchemaNotes())
        : new ReportDocument(string.Empty, [], database.Execute(sql), []);

    WriteContent(ReportRenderer.Render(document, format), output);
    return 0;
}

static string[] SchemaNotes() =>
[
    "The database is transient: it holds one copy of every configured event for this invocation. UPDATE, DELETE and DROP change only that copy, which disappears when the command ends.",
    "Timestamps are fixed-width UTC text, yyyy-MM-ddTHH:mm:ss.fffffffZ, so they sort and compare as time. Durations are milliseconds. Booleans are 0 or 1.",
    "Rows cover the whole store, independent of report selection. Report-style filters are not applied; SQL applies its own WHERE clauses.",
    "Coverage and gap columns are interval unions with actor pauses excluded. Unattributed gaps are not idle time and not model thinking time.",
    "This is trusted local SQL, not a sandbox: SQLite facilities such as ATTACH or file functions run with your privileges. Do not run it against data you do not trust."
];

static int RenderExport(
    TraceService service,
    string session,
    string format,
    string? output
)
{
    string content = format switch
    {
        "json" => service.ExportJson(session),
        "jsonl" => service.ExportJsonl(session),
        _ => throw new TraceException("export --format must be json or jsonl.")
    };

    WriteContent(content, output);
    return 0;
}

static void WriteContent(string content, string? output)
{
    if (string.IsNullOrWhiteSpace(output))
    {
        Console.Write(content);
    }
    else
    {
        File.WriteAllText(Path.GetFullPath(output), content, new System.Text.UTF8Encoding(false));
    }
}

// config capture: read-only without --mode (creates nothing); with --mode, adopted repositories only, serialized and atomic.
static int RunCaptureConfig(
    string? mode,
    string? repo,
    string? settings
)
{
    string settingsPath = SettingsPath(settings);
    string root = CaptureRepository(repo);

    if (mode is null)
    {
        try
        {
            CommandCapturePolicy.Load(settingsPath);
        }
        catch (TraceException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        (CommandCaptureMode effective, _) = CommandCapturePolicy.Effective(settingsPath, root);

        Console.WriteLine(
            $"command capture: {(effective == CommandCaptureMode.Full ? "full" : "fingerprint")} for {root}"
        );

        Console.WriteLine(
            $"settings: {settingsPath} ({(File.Exists(settingsPath) ? "present" : "absent; fingerprint is the default")})"
        );

        Console.WriteLine(
            effective == CommandCaptureMode.Full
                ? "Full mode stores exact command text on hook command starts only; it can contain sensitive values."
                : "Fingerprint mode stores a SHA-256 fingerprint and sensitivity flag, never command text."
        );

        return 0;
    }

    if (mode is not ("full" or "fingerprint"))
    {
        throw new TraceException("config capture --mode must be full or fingerprint.");
    }

    try
    {
        if (!NativeHookRecorder.IsAdopted(root))
        {
            throw new TraceException(
                $"Repository '{root}' is not adopted by AgentTrace; add .agenttrace.json or the .gitignore entry first. Nothing was changed."
            );
        }
    }
    catch (HookIngestException ex)
    {
        throw new TraceException(ex.Message);
    }

    bool changed = CommandCapturePolicy.Set(
        settingsPath,
        root,
        mode == "full" ? CommandCaptureMode.Full : CommandCaptureMode.Fingerprint
    );

    Console.WriteLine(
        changed
            ? $"command capture set to {mode} for {root}."
            : $"command capture is already {mode} for {root}; no change."
    );

    Console.WriteLine($"settings: {settingsPath}");

    if (mode == "full")
    {
        Console.WriteLine(
            "Full capture stores exact command text on hook command starts for this repository. It is operator-only: ordinary agents must not enable it, and commands carrying secrets are then stored as written."
        );
    }

    return 0;
}

static string SettingsPath(string? settings)
{
    if (string.IsNullOrWhiteSpace(settings))
    {
        return CommandCapturePolicy.DefaultPath();
    }

    if (!Path.IsPathFullyQualified(settings))
    {
        throw new TraceException("--settings must be an absolute file path.");
    }

    return Path.GetFullPath(settings);
}

static string CaptureRepository(string? repo)
{
    if (!string.IsNullOrWhiteSpace(repo))
    {
        string target = Path.GetFullPath(repo);

        if (Directory.Exists(Path.Combine(target, ".git")) || File.Exists(Path.Combine(target, ".git")))
        {
            return target;
        }

        throw new TraceException("--repo must be the root of a Git repository.");
    }

    DirectoryInfo? directory = new(Environment.CurrentDirectory);

    while (directory is not null
        && !Directory.Exists(Path.Combine(directory.FullName, ".git"))
        && !File.Exists(Path.Combine(directory.FullName, ".git")))
    {
        directory = directory.Parent;
    }

    return directory?.FullName ?? throw new TraceException(
        "Current directory is not inside a Git repository. Supply --repo <path>."
    );
}
