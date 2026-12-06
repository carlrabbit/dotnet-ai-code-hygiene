using System.CommandLine;
using System.CommandLine.Parsing;
using System.Reflection;
using System.Text.Json;
using DotNetAiWorkbench.AgentSkills;
using DotNetAiWorkbench.ExecutionMetrics.CommandLine;
using DotNetAiWorkbench.AgentTrace;
using DotNetAiWorkbench.BuildInfo;

var root = new RootCommand("Local append-only event recorder for agent sessions. It never executes recorded commands. Use caller-selected session and optional actor keys.\n" + BuildInformation.HelpPointer);
var version = new Option<bool>("--version") { Description = "Show AgentTrace version." };
var buildInfo = new Option<bool>("--build-info") { Description = BuildInformation.BuildInfoDescription };
root.Options.Add(version);
root.Options.Add(buildInfo);
root.SetAction(parse => parse.GetValue(buildInfo) ? ShowBuildInfo() : parse.GetValue(version) ? ShowVersion() : 0);
var metrics = new MetricsCommandOptions("agenttrace", ProductVersion(), BuildInformation.SourceRevision(Assembly.GetExecutingAssembly()), BuildInformation.DeploymentId(Assembly.GetExecutingAssembly()));
metrics.AddTo(root);

Option<string> Session() => new("--session") { Required = true, Description = "Caller-selected session key." };
Option<string?> Actor() => new("--actor") { Description = "Optional caller-selected actor key." };
Option<string?> Repo() => ProtectedOptions.Repo;
Option<string?> Optional(string name, string description) => new(name) { Description = description };
Option<string> Required(string name, string description) => new(name) { Required = true, Description = description };
DotNetAiWorkbench.ExecutionMetrics.ExecutionScope? activeScope = null;
TraceService Service(string? repo) => new TraceService(repo, activeScope);
void Handle(Command command, Func<ParseResult, Task<int>> action) => command.SetAction(parse => metrics.ExecuteAsync(
    parse,
    OperationName(parse),
    () => ForbiddenDirectories(parse),
    () => ForbiddenFiles(parse),
    invocation =>
    {
        activeScope = invocation.Root;
        return Catch(() => action(parse));
    },
    Console.Error));
void AddLifecycle(string name, string description)
{
    var command = new Command(name, description);
    var session = Session(); var actor = Actor(); var repo = Repo();
    command.Options.Add(session); command.Options.Add(actor); command.Options.Add(repo);
    if (name == "mark")
    {
        var note = Required("--note", "Marker note."); command.Options.Add(note);
        Handle(command, p => Record(() => Service(p.GetValue(repo)).RecordMarker(p.GetValue(session)!, p.GetValue(actor), name, p.GetValue(note)!)));
    }
    else
    {
        var note = Optional("--note", "Optional lifecycle annotation."); command.Options.Add(note);
        Handle(command, p => Record(() => Service(p.GetValue(repo)).RecordMarker(p.GetValue(session)!, p.GetValue(actor), name, p.GetValue(note))));
    }

    root.Subcommands.Add(command);
}

AddLifecycle("start", "Append a session-start annotation. Does not register or gate a session.");
AddLifecycle("pause", "Append an actor-specific or session-level pause annotation.");
AddLifecycle("resume", "Append an actor-specific or session-level resume annotation.");
AddLifecycle("stop", "Append a session-stop annotation. Recording remains available afterwards.");
AddLifecycle("mark", "Append a timestamped note.");

var commandGroup = new Command("command", "Record commands executed independently by the agent.");
var commandStart = new Command("start", "Append the exact command text and its deterministic content fingerprint.");
{
    var session = Session(); var actor = Actor(); var repo = Repo();
    var text = Required("--command", "Exact full command text; this command is recorded but never executed.");
    var label = Optional("--label", "Optional safe disambiguating label, repeated on the matching end.");
    var sensitive = new Option<bool>("--sensitive") { Description = "Store only the unkeyed SHA-256 fingerprint and sensitivity flag; --label is optional." };
    commandStart.Options.Add(session); commandStart.Options.Add(actor); commandStart.Options.Add(repo); commandStart.Options.Add(text); commandStart.Options.Add(label); commandStart.Options.Add(sensitive);
    Handle(commandStart, p => Record(() => Service(p.GetValue(repo)).RecordCommandStart(p.GetValue(session)!, p.GetValue(actor), p.GetValue(text)!, p.GetValue(label), p.GetValue(sensitive))));
}
var commandEnd = new Command("end", "Append a command result and correlate by exact text fingerprint, actor and optional label.");
{
    var session = Session(); var actor = Actor(); var repo = Repo();
    var text = Required("--command", "Exact full command text used for fingerprint correlation; it is not stored on the end event.");
    var label = Optional("--label", "Optional label supplied at command start.");
    var sensitive = new Option<bool>("--sensitive") { Description = "Flag the fingerprint as sensitive; command text is never stored on end events." };
    var exitCode = new Option<int?>("--exit-code") { Description = "Reported command exit code." };
    var status = Optional("--status", "Reported completion status, such as complete, failed, interrupted, or incomplete.");
    commandEnd.Options.Add(session); commandEnd.Options.Add(actor); commandEnd.Options.Add(repo); commandEnd.Options.Add(text); commandEnd.Options.Add(label); commandEnd.Options.Add(sensitive); commandEnd.Options.Add(exitCode); commandEnd.Options.Add(status);
    Handle(commandEnd, p => Record(() => Service(p.GetValue(repo)).RecordCommandEnd(p.GetValue(session)!, p.GetValue(actor), p.GetValue(text)!, p.GetValue(label), p.GetValue(sensitive), p.GetValue(exitCode), p.GetValue(status))));
}
commandGroup.Subcommands.Add(commandStart); commandGroup.Subcommands.Add(commandEnd); root.Subcommands.Add(commandGroup);

var operationGroup = new Command("operation", "Record agent-declared operations (external, mcp, or another caller-selected kind).");
foreach (string edge in new[] { "start", "end" })
{
    var command = new Command(edge, edge == "start" ? "Append a declared operation start." : "Append a declared operation end; no operation ID is generated.");
    var session = Session(); var actor = Actor(); var repo = Repo();
    var kind = Required("--kind", "Nonempty operation kind, such as external or mcp."); var name = Required("--name", "Caller-supplied operation name."); var label = Optional("--label", "Optional safe FIFO disambiguating label.");
    command.Options.Add(session); command.Options.Add(actor); command.Options.Add(repo); command.Options.Add(kind); command.Options.Add(name); command.Options.Add(label);
    Option<string?> status = Optional("--status", "Agent-reported operation outcome.");
    if (edge == "end")
    {
        command.Options.Add(status);
    }

    Handle(command, p => Record(() => Service(p.GetValue(repo)).RecordOperation(p.GetValue(session)!, p.GetValue(actor), edge, p.GetValue(kind)!, p.GetValue(name)!, p.GetValue(label), edge == "end" ? p.GetValue(status) : null)));
    operationGroup.Subcommands.Add(command);
}
root.Subcommands.Add(operationGroup);

var sessions = new Command("sessions", "Discover session keys in the selected store.");
var sessionsRepo = Repo(); var sessionsFormat = new Option<string>("--format") { DefaultValueFactory = _ => "text", Description = "text or json." };
sessions.Options.Add(sessionsRepo); sessions.Options.Add(sessionsFormat);
Handle(sessions, p => Task.FromResult(WriteSessions(Service(p.GetValue(sessionsRepo)).Sessions(), p.GetValue(sessionsFormat) ?? "text")));
root.Subcommands.Add(sessions);

foreach (string mode in new[] { "report", "export" })
{
    var read = new Command(mode, mode == "report" ? "Render a human chronological report." : "Export raw versioned events and labeled derived interpretations.");
    var session = Session(); var repo = Repo();
    var format = new Option<string>("--format") { DefaultValueFactory = _ => mode == "report" ? "text" : "json", Description = mode == "report" ? "text or markdown." : "json or jsonl." };
    var output = Optional("--out", "Write to a file instead of stdout.");
    ProtectedOptions.Output = output;
    read.Options.Add(session); read.Options.Add(repo); read.Options.Add(format); read.Options.Add(output);
    Handle(read, p => Task.FromResult(Render(mode, Service(p.GetValue(repo)), p.GetValue(session)!, p.GetValue(format) ?? (mode == "report" ? "text" : "json"), p.GetValue(output))));
    root.Subcommands.Add(read);
}

// Native hook ingestion: one documented payload on stdin, no stdout, never exit 2, never blocking. Deliberately bypasses the
// metrics wrapper and the generic Catch so that no metrics are enabled implicitly and only exit 0 or 1 is returned.
var ingest = new Command("ingest", "Record one native runtime hook payload from stdin. Used by registered hooks; not for manual recording.");
foreach (string source in new[] { "claude", "codex" })
{
    var ingestSource = new Command(source, $"Read one {source} hook JSON payload from stdin. Prints nothing on success or skip; exits 1 with a sanitized message on malformed supported input.");
    ingestSource.SetAction(_ => IngestHookPayload(source));
    ingest.Subcommands.Add(ingestSource);
}

root.Subcommands.Add(ingest);

var hookGroup = new Command("hooks", "Explicitly install, inspect or remove user-level AgentTrace hook registration for Claude Code or Codex.");
foreach (string action in new[] { "install", "status", "uninstall" })
{
    var actionCommand = new Command(action, $"{char.ToUpperInvariant(action[0]) + action[1..]} the AgentTrace hook registration for a runtime.");
    foreach (string runtime in new[] { "claude", "codex" })
    {
        var target = new Command(runtime, $"Target the {runtime} user-level hook configuration.");
        var config = Optional("--config", "Absolute hook configuration file; overrides the default user location for disposable fixtures or non-default setups.");
        target.Options.Add(config);
        target.SetAction(parse => NativeHookRegistration.Run(action, runtime, parse.GetValue(config)));
        actionCommand.Subcommands.Add(target);
    }

    hookGroup.Subcommands.Add(actionCommand);
}

root.Subcommands.Add(hookGroup);

root.Subcommands.Add(AgentSkillCommand.Create(AgentSkillDefinition.FromEmbeddedResource(Assembly.GetExecutingAssembly(), "agenttrace.SKILL.md", "agenttrace", "dotnet-agenttrace"), metrics));
return await root.Parse(args).InvokeAsync();

static int ShowVersion() { Console.WriteLine(ProductVersion()); return 0; }
static string ProductVersion() => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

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
    var directories = new List<string> { Path.GetFullPath(cwd) };
    var files = new List<string>();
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
        if (worktree is not null) { directories.Add(worktree); }
        if (!string.IsNullOrWhiteSpace(repo)) { directories.Add(Path.GetFullPath(repo)); }
    }

    if (ProtectedOptions.Output is not null && parse.GetValue(ProtectedOptions.Output) is string output) { files.Add(Path.GetFullPath(output, cwd)); }
    return (directories.ToArray(), files.ToArray());
}
static string? StringOption(ParseResult parse, string name) => parse.CommandResult.Command.Options.FirstOrDefault(option => option.Name == name) is Option<string?> typed ? parse.GetValue(typed) : null;
static string OperationName(ParseResult parse)
{
    var names = new List<string>();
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

static int IngestHookPayload(string source)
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
        NativeHookRecorder.Ingest(source, payload);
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
        Console.Error.WriteLine($"AgentTrace ingest {source}: recorder failure ({ex.GetType().Name}); event not recorded.");
        return 1;
    }
}

static Task<int> Catch(Func<Task<int>> action) => CatchAsync(action);
static async Task<int> CatchAsync(Func<Task<int>> action)
{
    try { return await action().ConfigureAwait(false); }
    catch (Exception ex) { Console.Error.WriteLine(ex is TraceException ? ex.Message : $"AgentTrace error: {ex.Message}"); return 2; }
}
static int WriteSessions(IReadOnlyList<TraceSessionSummary> sessions, string format)
{
    if (format == "json")
    {
        Console.WriteLine(JsonSerializer.Serialize(new { schemaVersion = 1, sessions }, new JsonSerializerOptions(TraceJson.Options) { WriteIndented = true }));
    }
    else if (format == "text")
    {
        foreach (TraceSessionSummary item in sessions)
        {
            Console.WriteLine($"{item.Session}\tactors={string.Join(',', item.Actors)}\tevents={item.EventCount}\twindow={item.FirstEventUtc:O}..{item.LastEventUtc:O}");
        }
    }
    else
    {
        throw new TraceException("sessions --format must be text or json.");
    }

    return 0;
}
static int Render(string mode, TraceService service, string session, string format, string? output)
{
    string content = mode == "report" ? format switch { "text" => service.Report(session, false), "markdown" => service.Report(session, true), _ => throw new TraceException("report --format must be text or markdown.") } : format switch { "json" => service.ExportJson(session), "jsonl" => service.ExportJsonl(session), _ => throw new TraceException("export --format must be json or jsonl.") };
    if (string.IsNullOrWhiteSpace(output))
    {
        Console.Write(content);
    }
    else
    {
        File.WriteAllText(Path.GetFullPath(output), content, new System.Text.UTF8Encoding(false));
    }

    return 0;
}
