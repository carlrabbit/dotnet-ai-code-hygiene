using System.CommandLine;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotNetAiCodeHygiene.Core;
using DotNetAiWorkbench.AgentSkills;
using DotNetAiWorkbench.BuildInfo;
using DotNetAiWorkbench.ExecutionMetrics;
using DotNetAiWorkbench.ExecutionMetrics.CommandLine;

namespace DotNetAiCodeHygiene.Cli;

/// <summary>Process entry point: the only place that binds the real host to the command line.</summary>
internal static class Program
{
    public static Task<int> Main(string[] args) => HygieneCommandLine.InvokeAsync(args, CliInvocation.Host());
}

/// <summary>
/// Command-line composition for one invocation. Handlers take output, directory and dependencies from the invocation record.
/// The tool is read-only: it never formats, normalizes, accepts, bootstraps or persists anything.
/// </summary>
internal sealed class HygieneCommandLine(CliInvocation invocation)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private TextWriter Out => invocation.Out;

    private TextWriter Error => invocation.Error;

    internal static Task<int> InvokeAsync(string[] args, CliInvocation invocation) =>
        new HygieneCommandLine(invocation).RunAsync(args);

    private sealed class TextOutputAction(Func<string> text, TextWriter output) : SynchronousCommandLineAction
    {
        public override int Invoke(ParseResult parseResult)
        {
            output.WriteLine(text());
            return 0;
        }
    }

    private readonly MetricsCommandOptions metrics = new(
        "dotnet-hygiene",
        ProductVersion(),
        BuildInformation.SourceRevision(typeof(Program).Assembly),
        BuildInformation.DeploymentId(typeof(Program).Assembly)
    );

    private ExecutionScope? metricsScope;
    private Option<string>? skillTargetOption;

    private string ToolVersion => ProductVersion();

    private static string ProductVersion() => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split(
        '+'
    )[0] ?? "0.0.0";

    private async Task<int> RunAsync(string[] args)
    {
        RootCommand root = Build();
        ParseResult parsed = root.Parse(args);

        if (parsed.Errors.Count > 0)
        {
            foreach (var error in parsed.Errors)
            {
                Error.WriteLine(error.Message);
            }

            return 2;
        }

        // One command-scoped boundary: the exit mapping runs inside it, so the recorded exit is the actual mapped exit.
        return await metrics.ExecuteAsync(
            parsed,
            OperationName(parsed),
            () => ProtectedDirectories(parsed),
            () => [],
            metricsInvocation =>
            {
                metricsScope = metricsInvocation.Root;
                return InvokeMappedAsync(parsed);
            },
            Error
        );
    }

    /// <summary>Protected locations for --metrics: the working directory, its Git worktree root and the skill target root.</summary>
    private string[] ProtectedDirectories(ParseResult parsed)
    {
        string cwd = invocation.WorkingDirectory;
        List<string> directories = [Path.GetFullPath(cwd)];
        string? worktree = ExecutionReportDestination.WorktreeRootOf(cwd);

        if (worktree is not null)
        {
            directories.Add(worktree);
        }

        if (skillTargetOption is not null && parsed.GetValue(skillTargetOption) is string target)
        {
            directories.Add(Path.GetFullPath(target, cwd));
        }

        return directories.ToArray();
    }

    private async Task<int> InvokeMappedAsync(ParseResult parsed)
    {
        try
        {
            return await parsed.InvokeAsync(new InvocationConfiguration { Output = Out, Error = Error });
        }
        catch (Exception e)
        {
            return Map(e);
        }
    }

    /// <summary>Exit mapping: 2 invalid invocation, 3 product/state/ref error, 4 missing Git or dependency, 1 anything unexpected.</summary>
    private int Map(Exception e)
    {
        Error.WriteLine(e.Message);

        return e switch
        {
            ArgumentException => 2,
            ProductException => 3,
            EnvironmentException => 4,
            _ => 1
        };
    }

    private int Run(Func<int> action)
    {
        try
        {
            return action();
        }
        catch (Exception e)
        {
            return Map(e);
        }
    }

    /// <summary>Stable dotted command path (for example skill.install), never the raw command line.</summary>
    private static string OperationName(ParseResult parsed)
    {
        List<string> names = new();
        CommandResult? current = parsed.CommandResult;

        while (current is not null && current.Parent is not null)
        {
            names.Insert(0, current.Command.Name);
            current = current.Parent as CommandResult;
        }

        return names.Count == 0 ? "root" : string.Join('.', names);
    }

    private RootCommand Build()
    {
        RootCommand root = new(
            "Read-only .NET hygiene checks: deterministic findings and review candidates for explicit rules.\n" + BuildInformation.HelpPointer
        );

        metrics.AddTo(root);

        if (!root.Options.OfType<VersionOption>().Any())
        {
            root.Options.Add(new VersionOption("--version"));
        }

        foreach (VersionOption version in root.Options.OfType<VersionOption>())
        {
            version.Action = new TextOutputAction(() => ToolVersion, Out);
        }

        Option<bool> buildInfo = new("--build-info")
        {
            Description = BuildInformation.BuildInfoDescription
        };

        buildInfo.Action = new TextOutputAction(() => BuildInformation.Json("hygiene", typeof(Program).Assembly), Out);
        root.Options.Add(buildInfo);

        root.SetAction(
            _ =>
            {
                Out.WriteLine(root.Description);
                Out.WriteLine("Run 'dotnet hygiene check --help' or 'dotnet hygiene help --agent'.");
                return 0;
            }
        );

        Option<string> output = new("--output")
        {
            Description = "Output format: text or json.",
            DefaultValueFactory = _ => "text"
        };

        Command check = new(
            "check",
            "Scan eligible C# source read-only: the whole repository, or the net change since an exact commit."
        );

        Option<string?> baseOption = new("--base")
        {
            Description = "Compare the exact resolved local commit with the working tree (staged, unstaged and untracked eligible files). No merge-base, no network, no fallback to a full scan."
        };

        Option<string[]> ruleOption = new("--rule")
        {
            Description = "Run only this rule ID; repeat to select several. Selecting the optional German rule enables it.",
            AllowMultipleArgumentsPerToken = false
        };

        check.Options.Add(baseOption);
        check.Options.Add(ruleOption);
        check.Options.Add(output);

        check.SetAction(
            parse => Run(
                () => Check(
                    parse.GetValue(baseOption),
                    parse.GetValue(ruleOption) ?? [],
                    parse.GetValue(output) ?? "text"
                )
            )
        );

        root.Subcommands.Add(check);

        Command rules = new("rules", "List the retained rules and whether the repository configuration enables them.");

        rules.Options.Add(output);
        rules.SetAction(parse => Run(() => RenderRules(parse.GetValue(output) ?? "text")));
        root.Subcommands.Add(rules);

        Command agentHelp = new("help", "Show coding-agent workflow guidance.");

        Option<bool> agent = new("--agent")
        {
            Description = "Show stable coding-agent guidance."
        };

        agentHelp.Options.Add(agent);

        agentHelp.SetAction(
            parse => Run(
                () =>
                {
                    Out.WriteLine(parse.GetValue(agent) ? AgentGuidance : root.Description);
                    return 0;
                }
            )
        );

        root.Subcommands.Add(agentHelp);

        // The root wrapper owns the single metrics reservation for skill commands too, so the group receives no wrapper of its own.
        AgentSkillCommandGroup skills = AgentSkillCommand.CreateGroup(
            AgentSkillDefinition.FromEmbeddedResource(
                typeof(Program).Assembly,
                "dotnet-hygiene.SKILL.md",
                "dotnet-hygiene",
                "dotnet-hygiene"
            ),
            metrics: null
        );

        skillTargetOption = skills.TargetOption;
        root.Subcommands.Add(skills.Command);
        return root;
    }

    private HygieneScanner Scanner() => new(
        invocation.WorkingDirectory,
        null,
        invocation.Dependencies with
        {
            Metrics = metricsScope
        }
    );

    private static void ValidateOutput(string output)
    {
        if (output is not ("text" or "json"))
        {
            throw new ArgumentException("--output must be text or json.");
        }
    }

    private int Check(
        string? baseRef,
        string[] ruleIds,
        string output
    )
    {
        ValidateOutput(output);

        ScanResult result = Scanner().Check(baseRef, ruleIds);

        if (output == "json")
        {
            Out.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        result.Mode,
                        result.BaseCommit,
                        result.Complete,
                        result.IncompleteReasons,
                        result.Notes,
                        ExecutedRules = result.ExecutedRules.Select(
                            rule => new { rule.Id, rule.Version }
                        ),
                        result.Findings,
                        result.Candidates
                    },
                    Json
                )
            );
        }
        else
        {
            RenderText(result);
        }

        // Findings and candidates never change the exit code; an analysis that could not cover its scope must not read as clean.
        return result.Complete ? 0 : 5;
    }

    private void RenderText(ScanResult result)
    {
        Out.WriteLine(
            result.Mode == "full"
                ? "hygiene check: full scan"
                : $"hygiene check: differential scan against {result.BaseCommit}"
        );

        foreach (string note in result.Notes)
        {
            Out.WriteLine("note: " + note);
        }

        foreach (string reason in result.IncompleteReasons)
        {
            Out.WriteLine("INCOMPLETE: " + reason);
        }

        foreach (Finding finding in result.Findings)
        {
            Out.WriteLine($"{finding.Path}({finding.Line},{finding.Column}): {finding.RuleId}: {finding.Message}");

            if (finding.Suggestion.Length > 0)
            {
                Out.WriteLine("    suggestion: " + finding.Suggestion);
            }
        }

        foreach (ReviewCandidate candidate in result.Candidates)
        {
            ReviewItem item = candidate.Item;

            Out.WriteLine($"{item.Path}({item.Line},{item.Column}): review {candidate.RuleId}: {item.Symbol}");

            foreach (ReviewQuestion question in candidate.Questions)
            {
                Out.WriteLine("    question: " + question.Text);
            }

            if (item.ObservedSignal is not null)
            {
                Out.WriteLine("    signal: " + item.ObservedSignal);
            }

            if (item.LegitimateCase is not null)
            {
                Out.WriteLine("    legitimate case: " + item.LegitimateCase);
            }

            if (item.LocalityReason is not null)
            {
                Out.WriteLine("    in scope: " + item.LocalityReason);
            }

            Out.WriteLine(
                $"    context: {item.ContextStatus}, {item.Evidence?.Count ?? 0} excerpt(s); use --output json for the excerpts"
            );
        }

        Out.WriteLine(
            $"{result.Findings.Count} finding(s), {result.Candidates.Count} review candidate(s); analysis {(result.Complete
                ? "complete"
                : "incomplete")}."
        );
    }

    private int RenderRules(string output)
    {
        ValidateOutput(output);

        var rows = Scanner().ListRules();

        if (output == "json")
        {
            Out.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        rules = rows.Select(
                            row => new { row.Rule.Id, row.Rule.Version, kind = row.Rule.OutputKind, row.Rule.Purpose, defaultEnabled = row.Rule.DefaultEnabled, enabled = row.Enabled }
                        )
                    },
                    Json
                )
            );

            return 0;
        }

        foreach (var (rule, enabled) in rows)
        {
            Out.WriteLine($"{(enabled ? "on " : "off")} {rule.Id} v{rule.Version} [{rule.OutputKind}] {rule.Purpose}");
        }

        return 0;
    }

    private const string AgentGuidance = """
        dotnet hygiene is a read-only check. Run it from inside a Git repository. It never edits source, formats, normalizes, bootstraps, accepts, ignores or persists state, and it calls no model or provider.
        Commands: dotnet hygiene check [--base <commit>] [--rule <id> ...] [--output json|text]; dotnet hygiene rules [--output json|text]; dotnet hygiene help --agent.
        Full scan: a bare check analyzes all eligible C# source of every SDK project, with no diff acquired. Differential scan: --base <commit> resolves that exact local commit (no merge-base, no fetch, no fallback to a full scan for an invalid ref) and compares it with the working tree, including staged, unstaged and untracked eligible files. Renames are not detected: a rename is a delete plus an added file, so the new path is treated as added. A clean delta returns nothing. Options and rule selection are validated before any Git work.
        Locality: a differential scan reports only a subject whose own rule-relevant syntax is new or changed relative to the old commit , or that a related change affects through a relationship its rule establishes (an unchanged forwarder whose callee contract changed; an abstraction whose implementation list gained or lost an entry, including through a deleted file), not every subject in a touched file. A deleted C# file is not skipped: it can end a relationship of a surviving subject, and relationships no rule can attribute are disclosed in the notes (a deleted file's project is inferred from directories only when one plausible owner exists; ambiguity declines attribution and is disclosed). Where the old text cannot be reconciled exactly the analysis reports itself incomplete and falls back to line overlap.
        Results: deterministic findings are rule violations to fix. Review candidates are questions for you to judge from the cited evidence (signal, legitimate case, anchors, bounded excerpts); they are not verdicts. Every candidate is reported; nothing is sampled or capped, and a long list means a broad change, not a hidden remainder.
        Rules: the 20 retained rules cover documentation, architecture, behavior, tests and comments. The optional German summary rule is off by default; enable it in .hygiene/config.json (enabledRules) or select it with --rule. Optional read-only config: .hygiene/config.json {"schemaVersion":1,"disabledRules":[],"enabledRules":[]}.
        Output and exit codes: --output text|json. Exit 0 means the analysis completed (findings do not change it); 2 invalid invocation; 3 unusable product input, configuration or ref; 4 Git or a required dependency is missing; 5 the analysis was incomplete and must not be read as clean (see incompleteReasons).
        Provenance: dotnet hygiene --build-info prints the running tool's JSON identity. The tool never updates itself. --metrics writes an opt-in execution report.
        """;
}
