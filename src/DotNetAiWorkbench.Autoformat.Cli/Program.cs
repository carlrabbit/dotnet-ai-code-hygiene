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
var root = new RootCommand("Independent .NET source formatting tool. format and normalize mutate selected files and require a clean Git checkpoint; use a disposable checkout to inspect proposed changes. C# sources are always handled; Biome-supported frontend and document sources (JS/TS, JSON, CSS/SCSS, HTML, Markdown, YAML) are handled only after `init --biome` and a project-local Biome 2.6.10 install. `.razor` components get structural layout through the consumer's installed .NET SDK Razor parser; `.cshtml` is not formatted, and a Razor file with a parser error is skipped.\n" + BuildInformation.HelpPointer);
metrics.AddTo(root);
var output = new Option<string>("--output") { DefaultValueFactory = _ => "text" };
var version = new Option<bool>("--version") { Description = "Show the Autoformat package version." };
root.Options.Add(version);
var buildInfo = new Option<bool>("--build-info") { Description = BuildInformation.BuildInfoDescription };
root.Options.Add(buildInfo);
var paths = new Argument<string[]>("paths") { Arity = ArgumentArity.ZeroOrMore };
foreach (string mode in new[] { "format", "normalize" })
{
    var command = mode == "format" ? new Command("format", "Apply SDK whitespace formatting to C# sources, the built-in Razor layout to .razor components (from the consumer root's SDK; no init needed), and Biome formatting to Biome-supported sources (Biome only after init --biome).") : new Command("normalize", "Canonicalize C# source, then apply SDK whitespace and approved style fixes in one combined SDK pass, then the readability layout; .razor components get the built-in Razor layout after the C# phases; Biome-supported sources (Biome only after init --biome) run last under the fixed Biome policy.");
    var noRestore = new Option<bool>("--no-restore") { Description = "Skip the SDK formatter's implicit dependency restore for C# phases only; Biome has no restore step." };
    command.Arguments.Add(paths);
    command.Options.Add(noRestore);
    command.Options.Add(output);
    command.SetAction(parse => metrics.Execute(parse, mode, RepositoryOrWorkingDirectory, NoFiles, invocation => Run(() => Render(mode, parse.GetValue(paths) ?? [], parse.GetValue(noRestore), parse.GetValue(output) ?? "text", invocation.Root)), Console.Error));
    root.Subcommands.Add(command);
}
var init = new Command("init", "Create the default C# formatting .editorconfig only when none exists; an existing root .editorconfig is preserved unchanged. With --biome, create the initial Biome template biome.json only when no root Biome configuration exists.");
var biomeInit = new Option<bool>("--biome") { Description = "Opt in to Biome at the repository root. Creates the initial template biome.json only when neither biome.json nor biome.jsonc exists; an existing single root configuration is project-owned and unchanged. Two root configurations are refused. No .editorconfig, project evaluation or dependency install." };
init.Options.Add(output);
init.Options.Add(biomeInit);
init.SetAction(parse => metrics.Execute(parse, "init", RepositoryOrWorkingDirectory, NoFiles, invocation => Run(() => parse.GetValue(biomeInit) ? InitializeBiome(parse.GetValue(output) ?? "text", invocation.Root) : Initialize(parse.GetValue(output) ?? "text", invocation.Root)), Console.Error));
root.Subcommands.Add(init);
var defaultPaths = new Argument<string[]>("paths") { Arity = ArgumentArity.ZeroOrMore };
var defaultNoRestore = new Option<bool>("--no-restore") { Description = "Skip the SDK formatter's implicit dependency restore for C# phases only; Biome has no restore step." };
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
    // The coordinator resolves the selection, checks the C# compatibility preflight before any write, and dispatches.
    RewriteResult result = AutoformatCoordinator.Run(repo, mode, paths, noRestore, scope);
    if (output == "json")
    {
        var report = new { status = "complete", mode, changedPaths = result.ChangedPaths, notices = result.Notices };
        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }
    else
    {
        Console.WriteLine($"{mode}: {result.ChangedPaths.Count} changed.");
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
    // The Git line-ending preflight refuses a violating repository before any seed is written.
    LineEndingPolicy.Require(scope, repo);
    // The seed is created only when no root .editorconfig exists; an existing one is never read, repaired or replaced.
    AutoformatPolicy.PolicyInitialization outcome;
    using (ExecutionScope policy = scope.Child("policy.initialize", measureResources: false))
    {
        outcome = AutoformatPolicy.Initialize(repo);
        policy.Finish(ExecutionOutcome.Complete);
    }

    string[] changedPaths = outcome == AutoformatPolicy.PolicyInitialization.Created ? [".editorconfig"] : [];
    string status = outcome == AutoformatPolicy.PolicyInitialization.Created ? "initialized" : "ready";
    if (output == "json")
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status, changedPaths }));
    }
    else
    {
        Console.WriteLine(outcome == AutoformatPolicy.PolicyInitialization.Created
            ? "Created the default C# formatting .editorconfig."
            : "The existing root .editorconfig is preserved unchanged.");
    }

    return 0;
}
static int InitializeBiome(string output, ExecutionScope scope)
{
    ValidateOutput(output);
    string repo = FindRoot();
    LineEndingPolicy.Require(scope, repo);
    BiomePolicy.BiomeInitOutcome outcome;
    using (ExecutionScope policy = scope.Child("policy.biome", measureResources: false))
    {
        outcome = BiomePolicy.InitializeWithOutcome(repo);
        policy.Finish(ExecutionOutcome.Complete);
    }

    string[] changedPaths = outcome.Changed ? [BiomePolicy.ConfigFileName] : [];
    if (output == "json")
    {
        Console.WriteLine(JsonSerializer.Serialize(new { status = outcome.Status, changedPaths }));
    }
    else
    {
        Console.WriteLine(BiomeInitMessage(outcome));
    }

    return 0;
}

static string BiomeInitMessage(BiomePolicy.BiomeInitOutcome outcome) => outcome.State switch
{
    BiomePolicy.BiomeInitState.Created => "Created the initial Biome template biome.json. Install the exact dependency with: " + BiomePolicy.InstallInstruction,
    _ => "The existing root Biome configuration is project-owned and is unchanged.",
};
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
