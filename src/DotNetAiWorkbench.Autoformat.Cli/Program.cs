using System.CommandLine;
using System.Reflection;
using System.Text.Json;
using DotNetAiWorkbench.AgentSkills;
using DotNetAiWorkbench.BuildInfo;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;
using DotNetAiWorkbench.ExecutionMetrics.CommandLine;

string toolVersion = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
var metrics = new MetricsCommandOptions("dotnet-autoformat", toolVersion, BuildInformation.SourceRevision(Assembly.GetExecutingAssembly()), BuildInformation.DeploymentId(Assembly.GetExecutingAssembly()));
var root = new RootCommand("Independent .NET source formatting tool. format and normalize mutate selected files and require a clean Git checkpoint; use a disposable checkout to inspect proposed changes.\n" + BuildInformation.HelpPointer);
metrics.AddTo(root);
var output = new Option<string>("--output") { DefaultValueFactory = _ => "text" };
var version = new Option<bool>("--version") { Description = "Show the Autoformat package version." };
root.Options.Add(version);
var buildInfo = new Option<bool>("--build-info") { Description = BuildInformation.BuildInfoDescription };
root.Options.Add(buildInfo);
var paths = new Argument<string[]>("paths") { Arity = ArgumentArity.ZeroOrMore };
foreach (string mode in new[] { "format", "normalize" })
{
    var command = mode == "format" ? new Command("format", "Apply SDK whitespace formatting only.") : new Command("normalize", "Canonicalize C# source, apply SDK style fixes, then format whitespace.");
    var noRestore = new Option<bool>("--no-restore") { Description = "Skip the SDK formatter's normal implicit dependency restore." };
    command.Arguments.Add(paths);
    command.Options.Add(noRestore);
    command.Options.Add(output);
    command.SetAction(parse => metrics.Execute(parse, mode, RepositoryOrWorkingDirectory, NoFiles, invocation => Run(() => Render(mode, parse.GetValue(paths) ?? [], parse.GetValue(noRestore), parse.GetValue(output) ?? "text", invocation.Root)), Console.Error));
    root.Subcommands.Add(command);
}
var init = new Command("init", "Establish or validate the fixed SDK mechanical formatting policy.");
init.Options.Add(output);
init.SetAction(parse => metrics.Execute(parse, "init", RepositoryOrWorkingDirectory, NoFiles, invocation => Run(() => Initialize(parse.GetValue(output) ?? "text", invocation.Root)), Console.Error));
root.Subcommands.Add(init);
var defaultPaths = new Argument<string[]>("paths") { Arity = ArgumentArity.ZeroOrMore };
var defaultNoRestore = new Option<bool>("--no-restore") { Description = "Skip the SDK formatter's normal implicit dependency restore." };
root.Arguments.Add(defaultPaths);
root.Options.Add(defaultNoRestore);
root.Options.Add(output);
root.SetAction(parse => parse.GetValue(buildInfo) ? ShowBuildInfo() : parse.GetValue(version)
    ? ShowVersion()
    : metrics.Execute(parse, "normalize", RepositoryOrWorkingDirectory, NoFiles, invocation => Run(() => Render("normalize", parse.GetValue(defaultPaths) ?? [], parse.GetValue(defaultNoRestore), parse.GetValue(output) ?? "text", invocation.Root)), Console.Error));
root.Subcommands.Add(AgentSkillCommand.Create(AgentSkillDefinition.FromEmbeddedResource(Assembly.GetExecutingAssembly(), "dotnet-autoformat.SKILL.md", "dotnet-autoformat", "dotnet-autoformat"), metrics));
return await root.Parse(args).InvokeAsync();

static int ShowVersion() { Console.WriteLine(Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0"); return 0; }
static int ShowBuildInfo() { Console.WriteLine(BuildInformation.Json("autoformat", Assembly.GetExecutingAssembly())); return 0; }
static int Run(Func<int> action) { try { return action(); } catch (Exception e) { Console.Error.WriteLine(e.Message); return 2; } }
static string[] NoFiles() => [];
static string[] RepositoryOrWorkingDirectory()
{
    try { return [FindRoot()]; }
    catch (ProductException) { return [Environment.CurrentDirectory]; }
}
static int Render(string mode, string[] paths, bool noRestore, string output, ExecutionScope scope)
{
    ValidateOutput(output);
    string repo = FindRoot();
    using (ExecutionScope policy = scope.Child("policy.managedBlock", measureResources: false))
    {
        EnsurePolicy(repo);
        policy.Finish(ExecutionOutcome.Complete);
    }
    RewriteResult result = new RewriteEngine(repo, scope).Rewrite(mode, paths, noRestore);
    var report = new { status = "complete", mode, targetCount = result.TargetCount, changedCount = result.ChangedCount, selectedPaths = result.SelectedPaths, changedPaths = result.ChangedPaths, phases = mode == "format" ? new[] { "sdk-whitespace" } : new[] { "csharp-canonicalization", "sdk-style", "sdk-whitespace", "final-csharp-layout" }, selectedRules = result.SelectedRuleIds, notices = result.Notices };
    if (output == "json")
    {
        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }
    else
    {
        Console.WriteLine($"{mode}: {result.ChangedCount} changed of {result.TargetCount} selected.");
        Console.WriteLine("phases: " + string.Join(", ", mode == "format" ? ["sdk-whitespace"] : ["csharp-canonicalization", "sdk-style", "sdk-whitespace", "final-csharp-layout"]));
        foreach (string notice in result.Notices)
        {
            Console.WriteLine("notice: " + notice);
        }
    }

    return 0;
}
static int Initialize(string output, ExecutionScope scope)
{
    ValidateOutput(output);
    string repo = FindRoot();
    // One project-aware evaluation covers create, upgrade and validate; the outcome records what actually changed.
    AutoformatPolicy.PolicyInitialization outcome;
    using (ExecutionScope policy = scope.Child("policy.initialize", measureResources: false))
    {
        outcome = AutoformatPolicy.Initialize(repo);
        policy.Finish(ExecutionOutcome.Complete);
    }
    string[] changedPaths = outcome == AutoformatPolicy.PolicyInitialization.Ready ? [] : [".editorconfig"];
    string status = outcome switch
    {
        AutoformatPolicy.PolicyInitialization.Created => "initialized",
        AutoformatPolicy.PolicyInitialization.Upgraded => "upgraded",
        _ => "ready"
    };
    if (output == "json")
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status, changedPaths }));
    }
    else
    {
        Console.WriteLine(outcome switch
        {
            AutoformatPolicy.PolicyInitialization.Created => "Initialized fixed SDK mechanical policy in .editorconfig.",
            AutoformatPolicy.PolicyInitialization.Upgraded => "Upgraded the managed Autoformat policy in .editorconfig with the current fixed settings.",
            _ => "The existing fixed SDK mechanical policy is ready for Autoformat."
        });
    }

    return 0;
}
static void EnsurePolicy(string repo)
{
    string path = Path.Combine(repo, ".editorconfig");
    string text = File.Exists(path) ? File.ReadAllText(path) : "";
    string start = AutoformatPolicy.StartMarker;
    string end = AutoformatPolicy.EndMarker;
    int a = text.IndexOf(start, StringComparison.Ordinal), b = text.IndexOf(end, StringComparison.Ordinal);
    if (a < 0 || b < a)
    {
        throw new ProductException("No supported SDK formatting policy is initialized. Run 'dotnet autoformat init' first.");
    }

    string block = text[a..(b + end.Length)];
    foreach ((string key, string value) in AutoformatPolicy.MechanicalOptions)
    {
        bool present = block.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).Any(line =>
        {
            int equals = line.IndexOf('=');
            return equals > 0 && line[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase) && line[(equals + 1)..].Trim().Equals(value, StringComparison.OrdinalIgnoreCase);
        });
        if (!present)
        {
            throw new ProductException($"The managed Autoformat policy is missing or has drifted at '{key}'. Repair .editorconfig or rerun 'dotnet autoformat init' before formatting.");
        }
    }
}
static void ValidateOutput(string output)
{
    if (output is not ("text" or "json"))
    {
        throw new ArgumentException("--output must be 'text' or 'json'.");
    }
}
static string FindRoot()
{
    var directory = new DirectoryInfo(Environment.CurrentDirectory);
    while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, ".git")) && !File.Exists(Path.Combine(directory.FullName, ".git")))
    {
        directory = directory.Parent;
    }

    return directory?.FullName ?? throw new ProductException("Current directory is not inside a Git repository.");
}
