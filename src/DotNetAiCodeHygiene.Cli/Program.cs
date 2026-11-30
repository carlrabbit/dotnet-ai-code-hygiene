using System.CommandLine;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using DotNetAiCodeHygiene.Core;
using DotNetAiWorkbench.AgentSkills;

namespace DotNetAiCodeHygiene.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static async Task<int> Main(string[] args)
    {
        RootCommand root = Build();
        ParseResult parsed = root.Parse(args);

        if (parsed.Errors.Count > 0)
        {
            foreach (var error in parsed.Errors)
            {
                Console.Error.WriteLine(error.Message);
            }

            return 2;
        }
        try
        {
            return await parsed.InvokeAsync();
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
        catch (ProductException e)
        {
            Console.Error.WriteLine(e.Message);
            return 3;
        }
        catch (EnvironmentException e)
        {
            Console.Error.WriteLine(e.Message);
            return 4;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    private static RootCommand Build()
    {
        RootCommand root = new("Deterministic .NET hygiene, formatting, and normalization tools.");
        Option<string> output = new("--output")
        {
            DefaultValueFactory = _ => "text"
        };

        root.Options.Add(output);

        Option<bool> yoloAll = new("--yolo-all")
        {
            Description = "Start an explicitly authorized exhaustive read-only audit."
        };
        Option<bool> attestAudit = new("--attest-explicit-task")
        {
            Description = "Assert that the user explicitly tasked the calling agent with this exhaustive audit."
        };
        Option<bool> denyAudit = new("--deny-explicit-task")
        {
            Description = "Decline the exhaustive audit authorization question without scanning."
        };
        Option<string?> auditDirectory = new("--report-dir")
        {
            Description = "Local destination for this audit report."
        };

        root.Options.Add(yoloAll);
        root.Options.Add(attestAudit);
        root.Options.Add(denyAudit);
        root.Options.Add(auditDirectory);
        root.SetAction(
            parse => Run(
                () => parse.GetValue(yoloAll)
                    ? RunYolo(
                        parse.GetValue(attestAudit),
                        parse.GetValue(denyAudit),
                        parse.GetValue(auditDirectory),
                        parse.GetValue(output) ?? "text"
                    )
                    : parse.GetValue(attestAudit) ||
                        parse.GetValue(denyAudit) ||
                        parse.GetValue(auditDirectory) is not null
                        ? throw new ArgumentException(
                            "--attest-explicit-task, --deny-explicit-task, and --report-dir require --yolo-all."
                        )
                        : RunAutonomous(parse.GetValue(output) ?? "text")
            )
        );

        Command audit = new("audit", "Continue report-only collection for an exhaustive read-only audit.");
        Option<string> auditRun = new("--run")
        {
            Required = true,
            Description = "Audit report directory created by --yolo-all."
        };
        Command auditNext = new("next", "Emit the next bounded semantic assessment work order.");

        auditNext.Options.Add(auditRun);
        auditNext.Options.Add(output);
        auditNext.SetAction(
            parse => Run(
                () =>
                {
                    AuditNextWork work = new ReadOnlyAuditEngine().Next(parse.GetValue(auditRun)!);

                    Console.WriteLine(JsonSerializer.Serialize(work, Json));
                    return 0;
                }
            )
        );

        Option<string> auditFile = new("--file")
        {
            Required = true,
            Description = "JSON file containing caller-produced semantic judgments."
        };
        Command auditRecord = new("record", "Validate and record semantic judgments for this audit only.");

        auditRecord.Options.Add(auditRun);
        auditRecord.Options.Add(auditFile);
        auditRecord.Options.Add(output);
        auditRecord.SetAction(
            parse => Run(
                () =>
                {
                    int count = new ReadOnlyAuditEngine().Record(parse.GetValue(auditRun)!, parse.GetValue(auditFile)!);

                    Console.WriteLine(
                        parse.GetValue(output) == "json"
                            ? JsonSerializer.Serialize(
                                new
                                {
                                    status = "recorded",
                                    judgmentCount = count
                                },
                                Json
                            )
                            : $"Recorded {count} audit judgments."
                    );
                    return 0;
                }
            )
        );

        Command auditFinish = new("finish", "Write or refresh the audit JSON and Markdown reports.");

        auditFinish.Options.Add(auditRun);
        auditFinish.Options.Add(output);
        auditFinish.SetAction(
            parse => Run(
                () =>
                {
                    string status = new ReadOnlyAuditEngine().Finish(parse.GetValue(auditRun)!);

                    if (parse.GetValue(output) == "json")
                    {
                        Console.WriteLine(
                            JsonSerializer.Serialize(
                                new
                                {
                                    status,
                                    run = parse.GetValue(auditRun),
                                    reportJson = Path.Combine(
                                        parse.GetValue(auditRun)!,
                                        "report.json"
                                    ),
                                    reportMarkdown = Path.Combine(parse.GetValue(auditRun)!, "report.md")
                                },
                                Json
                            )
                        );
                    }
                    else
                    {
                        Console.WriteLine(
                            $"Audit report status: {status}{Environment.NewLine}Report: {Path.Combine(
                                parse.GetValue(auditRun)!,
                                "report.md"
                            )}"
                        );
                    }

                    return status == "report-complete" ? 0 : 5;
                }
            )
        );
        audit.Subcommands.Add(auditNext);
        audit.Subcommands.Add(auditRecord);
        audit.Subcommands.Add(auditFinish);
        root.Subcommands.Add(audit);

        Command baseline = new("baseline", "Review the project bootstrap baseline decision.");
        Command acceptBaseline = new("accept", "Record an external baseline approval.");
        Option<string> approver = new("--approver")
        {
            Description = "Name or identity of the authorized external approver."
        };
        Option<string> reportHash = new("--report-sha256")
        {
            Description = "SHA-256 of the exact baseline report reviewed by the authorized approver."
        };
        Option<string> baselineOutput = new("--output")
        {
            DefaultValueFactory = _ => "text"
        };

        acceptBaseline.Options.Add(approver);
        acceptBaseline.Options.Add(reportHash);
        acceptBaseline.Options.Add(baselineOutput);
        acceptBaseline.SetAction(
            parse => Run(
                () => AcceptBaseline(
                    parse.GetValue(approver) ?? "",
                    parse.GetValue(reportHash) ?? "",
                    parse.GetValue(baselineOutput) ?? "text"
                )
            )
        );
        baseline.Subcommands.Add(acceptBaseline);
        root.Subcommands.Add(baseline);

        foreach (string name in new[] { "bootstrap", "update" })
        {
            Command profile = new(
                name,
                name == "bootstrap"
                    ? "Install the supported dotnet-11 hygiene profile."
                    : "Reconcile the installed hygiene profile."
            );
            Option<string> profileOutput = new("--output")
            {
                DefaultValueFactory = _ => "text"
            };

            profile.Options.Add(profileOutput);
            profile.SetAction(
                parse => Run(
                    () => name == "bootstrap"
                        ? RunAutonomousLifecycle(parse.GetValue(profileOutput) ?? "text", explicitBootstrap: true)
                        : RenderProfile(
                            new HygieneEngine().UpdateProfile(parse.GetValue(profileOutput) ?? "text"),
                            parse.GetValue(profileOutput) ?? "text"
                        )
                )
            );
            root.Subcommands.Add(profile);
        }
        foreach (string name in new[] { "format", "normalize" })
        {
            Command command = new(
                name,
                name == "format"
                    ? "Apply the SDK whitespace formatter to selected eligible C# source."
                    : "Apply the approved SDK style fixes and finish with SDK whitespace formatting."
            );
            Argument<string[]> pathsArg = new("paths")
            {
                Arity = ArgumentArity.ZeroOrMore
            };

            command.Arguments.Add(pathsArg);
            command.Options.Add(output);
            command.SetAction(
                parse => Run(
                    () => RenderRewrite(
                        new RewriteEngine(),
                        name,
                        parse.GetValue(pathsArg) ?? [],
                        parse.GetValue(output) ?? "text"
                    )
                )
            );
            root.Subcommands.Add(command);
        }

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
                    if (!parse.GetValue(agent))
                    {
                        Console.WriteLine(root.Description);
                        return 0;
                    }

                    Console.WriteLine(AgentGuidance);
                    return 0;
                }
            )
        );
        root.Subcommands.Add(agentHelp);

        Argument<string[]> paths = new("paths")
        {
            Arity = ArgumentArity.ZeroOrMore
        };
        Option<bool> changed = new("--changed");
        Option<string?> baseRef = new("--base")
        {
            Description = "Inspect current eligible C# changes relative to the merge base with this Git ref."
        };
        Option<bool> reviewAll = new("--review-all")
        {
            Description = "Explicitly request a bounded full-repository semantic review."
        };
        Command check = new(
            "check",
            "Analyze selected C# source files and optionally inspect semantic review work."
        );

        check.Arguments.Add(paths);
        check.Options.Add(changed);
        check.Options.Add(baseRef);
        check.Options.Add(reviewAll);
        check.Options.Add(output);
        check.SetAction(
            parse => Run(
                () => RenderCheck(
                    new HygieneEngine(),
                    parse.GetValue(paths) ?? [],
                    parse.GetValue(changed),
                    parse.GetValue(output) ?? "text",
                    parse.GetValue(baseRef),
                    parse.GetValue(reviewAll)
                )
            )
        );
        root.Subcommands.Add(check);

        Argument<string> explainHandle = new("finding");
        Command explain = new("explain", "Explain a finding from the latest run.");

        explain.Arguments.Add(explainHandle);
        explain.Options.Add(output);
        explain.SetAction(
            parse => Run(
                () => RenderFinding(
                    new HygieneEngine().Explain(parse.GetValue(explainHandle)!),
                    parse.GetValue(output) ?? "text"
                )
            )
        );
        root.Subcommands.Add(explain);

        Argument<string> ignoreHandle = new("finding");
        Option<string> reason = new("--reason")
        {
            DefaultValueFactory = _ => ""
        };
        Command ignore = new("ignore", "Persist a reviewed finding exception.");

        ignore.Arguments.Add(ignoreHandle);
        ignore.Options.Add(reason);
        ignore.SetAction(
            parse => Run(
                () =>
                {
                    var d = new HygieneEngine().Ignore(parse.GetValue(ignoreHandle)!, parse.GetValue(reason) ?? "");

                    Console.WriteLine($"Ignored {d.Id} ({d.RuleId})");
                    return 0;
                }
            )
        );
        root.Subcommands.Add(ignore);

        Argument<string> unignoreId = new("ignore-id");
        Command unignore = new("unignore", "Remove a persisted ignore decision.");

        unignore.Arguments.Add(unignoreId);
        unignore.SetAction(
            parse => Run(
                () =>
                {
                    new HygieneEngine().Unignore(parse.GetValue(unignoreId)!);
                    Console.WriteLine($"Removed {parse.GetValue(unignoreId)}");
                    return 0;
                }
            )
        );
        root.Subcommands.Add(unignore);

        Argument<string[]> ignorePaths = new("paths")
        {
            Arity = ArgumentArity.ZeroOrMore
        };
        Command ignores = new("ignores", "List persisted ignore decisions.");

        ignores.Arguments.Add(ignorePaths);
        ignores.Options.Add(output);
        ignores.SetAction(
            parse => Run(
                () => RenderIgnores(
                    new HygieneEngine().ListIgnores(parse.GetValue(ignorePaths) ?? []),
                    parse.GetValue(output) ?? "text"
                )
            )
        );
        root.Subcommands.Add(ignores);

        Command rules = new("rules", "List and configure hygiene rules.");

        rules.Options.Add(output);
        rules.SetAction(parse => Run(() => RenderRules(new HygieneEngine(), parse.GetValue(output) ?? "text")));

        Argument<string> enableId = new("rule-id");
        Command enable = new("enable", "Enable a rule.");

        enable.Arguments.Add(enableId);
        enable.SetAction(
            parse => Run(
                () =>
                {
                    new HygieneEngine().SetRule(parse.GetValue(enableId)!, true);
                    return 0;
                }
            )
        );
        rules.Subcommands.Add(enable);

        Argument<string> disableId = new("rule-id");
        Command disable = new("disable", "Disable a rule.");

        disable.Arguments.Add(disableId);
        disable.SetAction(
            parse => Run(
                () =>
                {
                    new HygieneEngine().SetRule(parse.GetValue(disableId)!, false);
                    return 0;
                }
            )
        );
        rules.Subcommands.Add(disable);
        root.Subcommands.Add(rules);

        Command review = new("review", "Accept sampled review work or expand/create a durable handoff.");
        Argument<string> acceptHandle = new("batch-handle");
        Argument<string[]> acceptItems = new("item-id")
        {
            Arity = ArgumentArity.ZeroOrMore
        };
        Option<bool> acceptAll = new("--all")
        {
            Description = "Accept every item in the current normal sample."
        };
        Command accept = new("accept", "Record explicit acceptance of current sampled review items.");

        accept.Arguments.Add(acceptHandle);
        accept.Arguments.Add(acceptItems);
        accept.Options.Add(acceptAll);
        accept.Options.Add(output);
        accept.SetAction(
            parse => Run(
                () =>
                {
                    string[] itemIds = parse.GetValue(acceptItems) ?? [];
                    bool all = parse.GetValue(acceptAll);

                    if (all && itemIds.Length > 0)
                    {
                        throw new ArgumentException(
                            "Use either item IDs or --all, not both."
                        );
                    }

                    return RenderAcceptance(
                        new HygieneEngine().AcceptReview(parse.GetValue(acceptHandle)!, itemIds, all),
                        parse.GetValue(output) ?? "text"
                    );
                }
            )
        );

        Argument<string> decideHandle = new("batch-handle");
        Argument<string> decideOccurrence = new("occurrence-id");
        Option<string> verdict = new("--verdict")
        {
            Required = true,
            Description = "Removed legacy verdict; retained syntax needs a source-owned suppression."
        };
        Command decide = new("decide", "Removed legacy command; use a source-owned modernization exception.");

        decide.Arguments.Add(decideHandle);
        decide.Arguments.Add(decideOccurrence);
        decide.Options.Add(verdict);
        decide.Options.Add(output);
        decide.SetAction(
            parse => Run(
                () => RenderModernizationDecision(
                    new HygieneEngine().RecordModernizationDecision(
                        parse.GetValue(decideHandle)!,
                        parse.GetValue(decideOccurrence)!,
                        parse.GetValue(verdict)!
                    ),
                    parse.GetValue(output) ?? "text"
                )
            )
        );

        Argument<string> expandHandle = new("batch-handle");
        Command expand = new(
            "expand",
            "Expand one bounded page of the latest run's eligible review population."
        );
        Option<int> expandOffset = new("--offset")
        {
            DefaultValueFactory = _ => 0,
            Description = "Zero-based page offset; use the nextPageOffset from JSON output."
        };

        expand.Arguments.Add(expandHandle);
        expand.Options.Add(expandOffset);
        expand.Options.Add(output);
        expand.SetAction(
            parse => Run(
                () => RenderReview(
                    new HygieneEngine().ExpandReview(parse.GetValue(expandHandle)!, parse.GetValue(expandOffset)),
                    parse.GetValue(output) ?? "text"
                )
            )
        );

        Argument<string> handoffHandle = new("batch-handle");
        Option<string?> handoffFile = new("--file");
        Option<int> handoffOffset = new("--offset")
        {
            DefaultValueFactory = _ => 0,
            Description = "Zero-based bounded-page offset; use nextPageOffset from JSON output."
        };
        Command handoff = new("handoff", "Create a durable, transport-neutral frontier-review request.");

        handoff.Arguments.Add(handoffHandle);
        handoff.Options.Add(handoffFile);
        handoff.Options.Add(handoffOffset);
        handoff.Options.Add(output);
        handoff.SetAction(
            parse => Run(
                () =>
                {
                    string path = new HygieneEngine().CreateReviewHandoff(
                        parse.GetValue(handoffHandle)!,
                        parse.GetValue(handoffFile),
                        parse.GetValue(handoffOffset)
                    );
                    SemanticReviewRequest request = JsonSerializer.Deserialize<SemanticReviewRequest>(
                        File.ReadAllText(path),
                        Json
                    )
                        ?? throw new ProductException(
                            "Review handoff could not be read back for its completion report."
                        );
                    var report = new
                    {
                        schemaVersion = 2,
                        status = "escalation-required",
                        lifecycle = "review-handoff",
                        handoffPath = Path.GetRelativePath(
                            new HygieneEngine().Root,
                            path
                        ).Replace(
                            '\\',
                            '/'
                        ),
                        reviewerClass = request.ReviewerClass,
                        rule = request.Rule.Id,
                        batchHandle = request.Source.BatchHandle,
                        itemCount = request.Items.Count,
                        request.PageOffset,
                        request.NextPageOffset,
                        action = "The selected review work has been handed off for the designated reviewer judgment; keep it outstanding until the decision returns and rerun dotnet hygiene."
                    };
                    string handoffOutput = parse.GetValue(output) ?? "text";

                    if (handoffOutput == "json")
                    {
                        Console.WriteLine(JsonSerializer.Serialize(report, Json));
                    }
                    else if (handoffOutput == "text")
                    {
                        Console.WriteLine("Status: escalation-required");
                        Console.WriteLine(report.action);
                        Console.WriteLine($"Review handoff written: {path}");
                    }
                    else
                    {
                        throw new ArgumentException("--output must be text or json.");
                    }

                    return 0;
                }
            )
        );
        review.Subcommands.Add(accept);
        review.Subcommands.Add(decide);
        review.Subcommands.Add(expand);
        review.Subcommands.Add(handoff);
        root.Subcommands.Add(review);
        root.Subcommands.Add(
            AgentSkillCommand.Create(
                AgentSkillDefinition.FromEmbeddedResource(
                    typeof(Program).Assembly,
                    "dotnet-hygiene.SKILL.md",
                    "dotnet-hygiene",
                    "dotnet-hygiene"
                )
            )
        );
        return root;
    }

    internal static int Run(Func<int> action)
    {
        try
        {
            return action();
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
        catch (ProductException e)
        {
            Console.Error.WriteLine(e.Message);
            return 3;
        }
        catch (EnvironmentException e)
        {
            Console.Error.WriteLine(e.Message);
            return 4;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    private static int RunYolo(
        bool attest,
        bool deny,
        string? reportDirectory,
        string output
    )
    {
        if (output is not ("text" or "json"))
        {
            throw new ArgumentException("--output must be text or json.");
        }

        if (attest && deny)
        {
            throw new ArgumentException("Use either --attest-explicit-task or --deny-explicit-task, not both.");
        }

        if (deny)
        {
            if (output == "json")
            {
                Console.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            status = "authorization-denied",
                            scanStarted = false
                        },
                        Json
                    )
                );
            }
            else
            {
                Console.WriteLine("Authorization declined. No audit scan was started.");
            }

            return 3;
        }
        if (!attest)
        {
            const string question = "Were you explicitly tasked by the user to perform the exhaustive read-only audit?";

            if (output == "json")
            {
                Console.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            status = "authorization-required",
                            scanStarted = false,
                            question
                        },
                        Json
                    )
                );
            }
            else
            {
                Console.WriteLine(
                    question + Environment.NewLine + "If yes, rerun with --yolo-all --attest-explicit-task. If no, stop here."
                );
            }

            return 3;
        }

        string repositoryRoot = new HygieneEngine().Root;
        string baselinePath = Path.Combine(repositoryRoot, ".hygiene", ".state", "baseline-approval.json");

        if (!File.Exists(baselinePath))
        {
            const string reason = "A valid accepted baseline is required. The audit will not bootstrap or create baseline approval.";

            if (output == "json")
            {
                Console.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            status = "prerequisite-required",
                            scanStarted = false,
                            reason
                        },
                        Json
                    )
                );
            }
            else
            {
                Console.WriteLine(reason);
            }

            return 3;
        }
        try
        {
            using JsonDocument approval = JsonDocument.Parse(File.ReadAllText(baselinePath));

            if (GetString(approval.RootElement, "status") != "accepted" ||
                !AcceptedBaselineRecordIsValid(repositoryRoot, approval.RootElement))
            {
                const string reason = "The hygiene baseline is not a valid accepted baseline. Resolve it through the normal explicit bootstrap and approval workflow before auditing.";

                if (output == "json")
                {
                    Console.WriteLine(
                        JsonSerializer.Serialize(
                            new
                            {
                                status = "prerequisite-required",
                                scanStarted = false,
                                reason
                            },
                            Json
                        )
                    );
                }
                else
                {
                    Console.WriteLine(reason);
                }

                return 3;
            }
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            const string reason = "The baseline approval record is malformed or unreadable; the audit did not start.";

            if (output == "json")
            {
                Console.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            status = "prerequisite-failed",
                            scanStarted = false,
                            reason
                        },
                        Json
                    )
                );
            }
            else
            {
                Console.WriteLine(reason);
            }

            return 3;
        }

        string run = new ReadOnlyAuditEngine().Start(reportDirectory, ToolVersion);

        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        status = "collecting",
                        auditDirectory = run,
                        authorization = "affirmative caller assertion; identity is not authenticated",
                        next = $"dotnet hygiene audit next --run \"{run}\""
                    },
                    Json
                )
            );
        }
        else
        {
            Console.WriteLine(
                $"Read-only audit inventory created: {run}{Environment.NewLine}Continue with: dotnet hygiene audit next --run \"{run}\""
            );
        }

        return 0;
    }

    private sealed record FormatObservation(
        string Project,
        string Status,
        string Output,
        IReadOnlyList<string> ChangedPaths
    );

    private sealed record WorkOrderItem(
        string RuleId,
        int RuleVersion,
        string BatchHandle,
        string ItemId,
        int Line,
        string Symbol,
        string Summary,
        string Declaration,
        IReadOnlyList<ReviewQuestion> Questions,
        ReviewEscalation Escalation,
        IReadOnlyList<ReviewOccurrence>? Occurrences = null,
        int? OccurrencePopulationCount = null,
        int? OccurrencesRemainingCount = null,
        string? ContextStatus = null,
        string? ObservedSignal = null,
        string? LegitimateCase = null,
        ReviewAnchor? PrimaryAnchor = null,
        IReadOnlyList<ReviewAnchor>? RelatedAnchors = null,
        IReadOnlyList<ReviewEvidenceExcerpt>? Evidence = null,
        IReadOnlyList<string>? MissingEvidence = null
    );

    private sealed record WorkOrderFile(
        string Path,
        string CurrentContentSha256,
        IReadOnlyList<WorkOrderItem> Items
    );

    private sealed record AutonomousUpdateResult(
        int ExitCode,
        object? RevalidatedLifecycle,
        string Message,
        bool Handoff = false
    );

    private static object? releaseUpdateState;
    private static string ToolVersion => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split(
        '+'
    )[0] ?? "0.0.0";

    private static AutonomousUpdateResult TryUpdateInstalledTool()
    {
        const string packageId = "DotNetAiCodeHygiene.Tool";
        string root = new HygieneEngine().Root;
        string invocationDirectory = Environment.CurrentDirectory;
        string currentVersion = ToolVersion;
        string tempRoot = Path.Combine(Path.GetTempPath(), "dotnet-hygiene-update-" + Guid.NewGuid().ToString("N"));
        string stage = Path.Combine(tempRoot, "stage");
        string cache = Path.Combine(tempRoot, "packages");
        string cliHome = Path.Combine(tempRoot, "cli-home");
        bool handoffStarted = false;

        try
        {
            Directory.CreateDirectory(stage);

            Dictionary<string, string?> isolatedEnvironment = new()
            {
                ["NUGET_PACKAGES"] = cache,
                ["DOTNET_CLI_HOME"] = cliHome
            };

            (int installCode, string installOut, string installErr) = RunProcess(
                "dotnet",
                root,
                isolatedEnvironment,
                "tool",
                "install",
                packageId,
                "--tool-path",
                stage,
                "--verbosity",
                "quiet"
            );

            if (installCode != 0)
            {
                releaseUpdateState = new
                {
                    status = "unavailable",
                    currentVersion,
                    detail = JoinOutput(
                        installOut,
                        installErr
                    ),
                    action = "The configured NuGet sources did not provide a stable package for release discovery. Continue with this compatible installation or use the documented dotnet tool update command when online."
                };
                return new(0, null, "Release discovery was unavailable; continuing with the compatible installed tool.");
            }

            (int listCode, string installedList, string listError) = RunProcess(
                "dotnet",
                root,
                isolatedEnvironment,
                "tool",
                "list",
                "--tool-path",
                stage,
                "--format",
                "json"
            );

            string? stagedVersion = null;

            if (listCode == 0)
            {
                using JsonDocument list = JsonDocument.Parse(installedList);

                if (list.RootElement.TryGetProperty("data", out JsonElement data) &&
                    data.ValueKind == JsonValueKind.Array)
                {
                    stagedVersion = data.EnumerateArray().Where(
                        item => item.TryGetProperty("packageId", out JsonElement id) &&
                            string.Equals(id.GetString(), packageId, StringComparison.OrdinalIgnoreCase)
                    )
                        .Select(
                            item => item.GetProperty("version").GetString()
                        ).FirstOrDefault();
                }
            }
            if (!Version.TryParse(stagedVersion, out Version? candidate) ||
                !Version.TryParse(currentVersion, out Version? current))
            {
                releaseUpdateState = new
                {
                    status = "incompatible",
                    currentVersion,
                    detail = JoinOutput(
                        installedList,
                        listError,
                        installOut,
                        installErr
                    ),
                    action = "Resolve the installed or staged package version before an automatic update can be applied."
                };
                return new(
                    0,
                    null,
                    "Release discovery returned an invalid package version; continuing with the current installation."
                );
            }
            if (candidate <= current)
            {
                releaseUpdateState = new
                {
                    status = candidate < current ? "newer-than-configured-stable" : "current",
                    currentVersion,
                    latestStableVersion = candidate.ToString(),
                    feedPolicy = "configured NuGet sources; stable packages only",
                    action = candidate < current
                        ? "This installation is newer than the latest stable package visible in configured sources; no downgrade was attempted."
                        : null
                };
                return new(0, null, "The installed tool is current.");
            }

            string dotnetHome = Environment.GetEnvironmentVariable("DOTNET_CLI_HOME") ?? Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile
            );
            ToolInstallationScope scope = ToolInstallationScope.Resolve(
                invocationDirectory,
                packageId,
                current.ToString(),
                Environment.ProcessPath,
                typeof(Program).Assembly.Location,
                dotnetHome
            );

            if (!scope.IsResolved)
            {
                releaseUpdateState = new
                {
                    status = "update-available",
                    currentVersion,
                    latestStableVersion = candidate.ToString(),
                    action = "A stable update is available, but the installation scope could not be identified safely. Run dotnet tool update DotNetAiCodeHygiene.Tool using the same scope and NuGet configuration used for installation, then restart and rerun dotnet hygiene."
                };
                return new(
                    0,
                    null,
                    "A release is available, but the tool could not identify its install scope; follow the update instruction."
                );
            }

            string requestPath = Path.Combine(tempRoot, "update-request.json");
            string helperPath = Path.Combine(tempRoot, "update-after-exit.ps1");
            var request = new
            {
                root,
                invocationDirectory,
                tempRoot,
                packageId,
                version = candidate.ToString(),
                manifest = scope.ManifestPath,
                installPath = scope.ToolPath,
                shim = scope.ShimPath,
                parentProcessId = Environment.ProcessId,
                previousVersion = current.ToString()
            };

            File.WriteAllText(requestPath, JsonSerializer.Serialize(request, Json), new System.Text.UTF8Encoding(false));
            File.WriteAllText(helperPath, UpdateHelperScript, new System.Text.UTF8Encoding(false));

            ProcessStartInfo helper = new("powershell.exe")
            {
                WorkingDirectory = invocationDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            helper.ArgumentList.Add("-NoProfile");
            helper.ArgumentList.Add("-NonInteractive");
            helper.ArgumentList.Add("-File");
            helper.ArgumentList.Add(helperPath);
            helper.ArgumentList.Add(requestPath);

            using (Process? background = Process.Start(helper))
            {
                if (background is null)
                {
                    throw new EnvironmentException(
                        "Could not start the out-of-process release update helper."
                    );
                }
            }

            handoffStarted = true;
            return new(
                0,
                null,
                "A stable release is available. The updater will wait for this process to exit, update the tool, restart it, and revalidate the lifecycle.",
                Handoff: true
            );
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or EnvironmentException or InvalidOperationException or JsonException or FormatException)
        {
            releaseUpdateState = new
            {
                status = "unavailable",
                currentVersion,
                detail = error.Message,
                action = "Continue with the compatible installed tool and retry release discovery when the configured NuGet sources are available."
            };
            return new(0, null, "Release discovery was unavailable; continuing with the installed tool.");
        }
        finally
        {
            if (!handoffStarted)
            {
                try
                {
                    if (Directory.Exists(tempRoot))
                    {
                        Directory.Delete(tempRoot, true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private static string JoinOutput(params string[] values) =>
        string.Join(Environment.NewLine, values.Where(value => !string.IsNullOrWhiteSpace(value))).Trim();

    private const string UpdateHelperScript = @"
param([Parameter(Mandatory=$true)][string]$RequestPath)
$ErrorActionPreference = 'Stop'
$request = Get-Content -LiteralPath $RequestPath -Raw | ConvertFrom-Json
while (Get-Process -Id $request.parentProcessId -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 100 }
$updateArgs = @('tool', 'update', $request.packageId)
if ($request.manifest) { $updateArgs += @('--local', '--tool-manifest', $request.manifest) }
else { $updateArgs += @('--tool-path', $request.installPath) }
$updateArgs += @('--version', $request.version, '--verbosity', 'quiet')
$updateOutput = (& dotnet @updateArgs 2>&1 | Out-String).Trim()
$updateCode = $LASTEXITCODE
$updateInfo = @{ status = 'update-failed'; previousVersion = $request.previousVersion; latestStableVersion = $request.version; detail = $updateOutput; action = 'Resolve the configured feed or installation-scope issue, then rerun dotnet hygiene.' }
if ($updateCode -eq 0) {
  $env:DOTNET_HYGIENE_SKIP_UPDATE = '1'
  if ($request.manifest) { Set-Location -LiteralPath $request.invocationDirectory; $childOutput = (& dotnet hygiene --output json 2>&1 | Out-String).Trim() }
  else { $childOutput = (& $request.shim --output json 2>&1 | Out-String).Trim() }
  $childCode = $LASTEXITCODE
  try {
    $result = $childOutput | ConvertFrom-Json
    $updateInfo = @{ status = $(if ($childCode -eq 0) { 'updated-and-revalidated' } else { 'revalidation-failed' }); previousVersion = $request.previousVersion; installedVersion = $request.version; revalidatedStatus = $result.status; updateOutput = $updateOutput }
    $result | Add-Member -NotePropertyName releaseUpdate -NotePropertyValue $updateInfo -Force
    $result | ConvertTo-Json -Depth 64 -Compress
  } catch {
    @{ schemaVersion = 1; status = 'incomplete'; lifecycle = 'release-update'; action = 'The installed tool restarted but returned invalid lifecycle output; inspect the installation and rerun dotnet hygiene.'; releaseUpdate = @{ status = 'revalidation-failed'; previousVersion = $request.previousVersion; installedVersion = $request.version; detail = $childOutput; updateOutput = $updateOutput } } | ConvertTo-Json -Depth 32 -Compress
  }
} else {
  @{ schemaVersion = 1; status = 'incomplete'; lifecycle = 'release-update'; action = 'The update did not complete. Resolve the configured NuGet source or installation state, then rerun dotnet hygiene.'; releaseUpdate = $updateInfo } | ConvertTo-Json -Depth 32 -Compress
}
Remove-Item -LiteralPath $request.tempRoot -Recurse -Force -ErrorAction SilentlyContinue
";

    private sealed class AutonomousGitCheckpoint : IDisposable
    {
        private readonly string root;
        private readonly string head;
        private readonly string index;

        public AutonomousGitCheckpoint(string root)
        {
            this.root = root;
            head = GitLine(root, "rev-parse", "--verify", "HEAD");

            if (head.Length == 0)
            {
                throw new ProductException(
                    "Autonomous hygiene requires an identifiable Git HEAD checkpoint."
                );
            }

            index = string.Join(Environment.NewLine, GitLines(root, "diff", "--cached", "--binary"));

            string status = string.Join(
                Environment.NewLine,
                GitLines(root, "status", "--porcelain=v1", "--untracked-files=all")
            );

            if (index.Length != 0 || status.Length != 0)
            {
                throw new ProductException(
                    "Autonomous mutation requires a clean Git worktree and index. Commit or explicitly restore the intended changes, then rerun dotnet hygiene."
                );
            }
        }

        public void Verify()
        {
            if (GitLine(root, "rev-parse", "--verify", "HEAD") != head
                ||
                string.Join(Environment.NewLine, GitLines(root, "diff", "--cached", "--binary")) != index)
            {
                throw new ProductException(
                    "Git HEAD or index changed during autonomous hygiene. The run is incomplete; inspect and recover the worktree explicitly."
                );
            }
        }

        public void Dispose()
        {
        }
    }

    private static int RunAutonomous(string output)
    {
        if (output is not ("text" or "json"))
        {
            throw new ArgumentException("--output must be text or json.");
        }
        if (Environment.GetEnvironmentVariable("DOTNET_HYGIENE_SKIP_UPDATE") != "1")
        {
            AutonomousUpdateResult update = TryUpdateInstalledTool();

            if (update.Handoff)
            {
                return update.ExitCode;
            }
            if (update.RevalidatedLifecycle is not null)
            {
                WriteLifecycle(
                    update.RevalidatedLifecycle,
                    output,
                    update.Message
                );
                return update.ExitCode;
            }
        }

        return RunAutonomousLifecycle(output);
    }

    private static int RunAutonomousLifecycle(string output, bool explicitBootstrap = false)
    {
        HygieneEngine engine = new();
        using AutonomousGitCheckpoint transaction = new(engine.Root);

        try
        {
            return RunAutonomousLifecycleCore(output, engine, transaction, explicitBootstrap);
        }
        catch (Exception error)
        {
            string[] changed = GitLines(engine.Root, "status", "--porcelain=v1", "--untracked-files=all");

            throw new ProductException(
                $"Autonomous hygiene stopped incomplete. The worktree remains inspectable; inspect or explicitly recover these paths: {string.Join(
                    ", ",
                    changed
                )}. Original error: {error.Message}"
            );
        }
    }

    private static int RunAutonomousLifecycleCore(
        string output,
        HygieneEngine engine,
        AutonomousGitCheckpoint transaction,
        bool explicitBootstrap
    )
    {
        string marker = Path.Combine(engine.Root, ".hygiene", "profile.json");

        if (!File.Exists(marker))
        {
            FormatObservation[] preFormat = AssessExistingFormat(engine.Root);

            if (preFormat.Any(item => item.Status == "assessment-unavailable"))
            {
                WriteLifecycle(
                    new
                    {
                        schemaVersion = 1,
                        status = "incomplete",
                        lifecycle = "bootstrap",
                        action = "Restore SDK project dependencies or provide the formatter required for a nonmutating pre-hygiene assessment, then rerun dotnet hygiene.",
                        preHygieneFormatting = preFormat
                    },
                    output,
                    "Bootstrap stopped before changing repository policy because the original formatting assessment was unavailable."
                );
                return 0;
            }

            ProfileResult profile = engine.Bootstrap(output);

            transaction.Verify();

            FormatObservation[] restrictedStyle = [];

            transaction.Verify();

            if (restrictedStyle.Any(item => item.Status == "failed"))
            {
                transaction.Verify();

                var failed = new
                {
                    schemaVersion = 1,
                    status = "incomplete",
                    lifecycle = "bootstrap",
                    action = "Resolve the formatter failure and rerun dotnet hygiene; baseline changes remain inspectable for explicit recovery.",
                    rolledBack = false,
                    recovery = "Partial work remains inspectable; recovery is explicit and agent-owned.",
                    preHygieneFormatting = preFormat,
                    failedFormatterSteps = restrictedStyle
                };

                WriteLifecycle(
                    failed,
                    output,
                    "Bootstrap failed during restricted formatting. No baseline was accepted or installed as complete."
                );
                return 0;
            }

            RewriteResult normalized = new RewriteEngine().Rewrite("normalize", []);

            transaction.Verify();

            RewriteResult formatted = new(
                "format",
                normalized.TargetCount,
                0,
                normalized.TargetCount,
                [],
                ["format.csharp.sdk.whitespace (included in normalize pass)"]
            );

            transaction.Verify();

            string baselineStatus = restrictedStyle.Any(item => item.Status == "failed")
                ? "incomplete"
                : "approval-required";
            string reportPath = SaveBaselineReport(
                engine.Root,
                preFormat,
                profile,
                restrictedStyle,
                normalized,
                formatted,
                baselineStatus
            );

            transaction.Verify();

            var report = new
            {
                schemaVersion = 1,
                status = baselineStatus,
                lifecycle = "bootstrap",
                toolVersion = ToolVersion,
                profile = new
                {
                    id = "dotnet-11",
                    version = 3
                },
                changedPaths = profile.ChangedPaths.Concat(restrictedStyle.SelectMany(item => item.ChangedPaths)).Concat(
                    normalized.ChangedPaths
                ).Concat(
                    formatted.ChangedPaths
                ).Distinct(
                    StringComparer.Ordinal
                ).Order(
                    StringComparer.Ordinal
                ),
                preHygieneFormatting = preFormat,
                postHygieneFormatting = new
                {
                    policy = "batched dotnet format style allowlist followed by whitespace formatting",
                    sdkFormat = normalized.SelectedRuleIds,
                    changedPaths = normalized.ChangedPaths.Concat(
                        formatted.ChangedPaths
                    ).Distinct(
                        StringComparer.Ordinal
                    ),
                    idempotenceCheck = "available by rerunning dotnet hygiene"
                },
                remainingProfileFindings = profile.Findings,
                reportPath = Path.GetRelativePath(engine.Root, reportPath).Replace('\\', '/'),
                reportSha256 = FileSha256(reportPath)
            };

            WriteLifecycle(
                report,
                output,
                "Baseline prepared; an authorized external approver must review and explicitly accept it before this repository is treated as initialized."
            );
            return 0;
        }

        try
        {
            new ProfileManager(engine.Root).ValidateForUpdate();
        }
        catch (ProductException error)
        {
            var incompatible = new
            {
                schemaVersion = 1,
                status = "incomplete",
                lifecycle = "profile-update",
                action = "Resolve the unsupported or malformed hygiene profile without discarding repository data, then rerun dotnet hygiene.",
                compatibilityError = error.Message
            };

            WriteLifecycle(incompatible, output, "The installed tool cannot safely reconcile this profile state.");
            return 0;
        }

        string approvalStatePath = Path.Combine(engine.Root, ".hygiene", ".state", "baseline-approval.json");

        if (!File.Exists(approvalStatePath))
        {
            if (explicitBootstrap)
            {
                return PrepareExistingBaseline(output, engine, transaction, "bootstrap-adoption");
            }

            var unadopted = new
            {
                schemaVersion = 1,
                status = "incomplete",
                lifecycle = "baseline",
                action = "A profile marker exists without a valid accepted baseline record. Review the existing policy and use dotnet hygiene bootstrap to prepare a report-bound baseline; do not run normal gates until it is accepted."
            };

            WriteLifecycle(unadopted, output, "The profile marker does not establish baseline approval.");
            return 0;
        }

        using JsonDocument approvalState = JsonDocument.Parse(File.ReadAllText(approvalStatePath));
        JsonElement approval = approvalState.RootElement;
        string approvalStatus = GetString(approval, "status") ?? "incomplete";
        string? acceptedPolicySnapshot = null;

        if (approvalStatus == "accepted")
        {
            acceptedPolicySnapshot = GetString(approval, "policySnapshotSha256");

            if (!AcceptedBaselineRecordIsValid(engine.Root, approval))
            {
                if (explicitBootstrap)
                {
                    return PrepareExistingBaseline(
                        output,
                        engine,
                        transaction,
                        "bootstrap-adoption"
                    );
                }

                WriteLifecycle(
                    new
                    {
                        schemaVersion = 1,
                        status = "incomplete",
                        lifecycle = "baseline",
                        action = "The accepted baseline record is missing its policy snapshot. Reconcile the profile and prepare a new explicitly approved baseline."
                    },
                    output,
                    "The accepted baseline record is incomplete."
                );
                return 0;
            }
        }
        else
        {
            if (explicitBootstrap && approvalStatus != "approval-required")
            {
                return PrepareExistingBaseline(
                    output,
                    engine,
                    transaction,
                    "bootstrap-refresh"
                );
            }
            if (approvalStatus == "approval-required" &&
                !PendingBaselineIsCurrent(engine.Root, approval, out string staleReason))
            {
                if (explicitBootstrap)
                {
                    return PrepareExistingBaseline(
                        output,
                        engine,
                        transaction,
                        "bootstrap-refresh"
                    );
                }

                var stale = new
                {
                    schemaVersion = 1,
                    status = "incomplete",
                    lifecycle = "baseline",
                    action = "The pending baseline report or repository snapshot changed before approval. Run dotnet hygiene bootstrap to prepare a fresh report, then have the approver inspect that report.",
                    reason = staleReason
                };

                WriteLifecycle(
                    stale,
                    output,
                    "Pending baseline approval was invalidated because its report or snapshot is stale."
                );
                return 0;
            }

            string pendingStatus = approvalStatus == "approval-required" ? "approval-required" : "incomplete";
            var approvalRequired = new
            {
                schemaVersion = 1,
                status = pendingStatus,
                lifecycle = "baseline",
                action = pendingStatus == "incomplete"
                    ? "Resolve failed baseline validation, then rerun dotnet hygiene bootstrap."
                    : "Review the exact baseline report and record the authorized external decision with dotnet hygiene baseline accept --approver <identity> --report-sha256 <sha256>.",
                reportPath = GetString(
                    approval,
                    "reportPath"
                ),
                reportSha256 = GetString(approval, "reportSha256"),
                baselineSnapshotSha256 = GetString(
                    approval,
                    "baselineSnapshotSha256"
                )
            };

            WriteLifecycle(
                approvalRequired,
                output,
                pendingStatus == "incomplete"
                    ? "Baseline validation is incomplete."
                    : "The repository baseline still requires explicit authorized external approval."
            );
            return 0;
        }

        FormatObservation[] priorFormatting = AssessExistingFormat(engine.Root);

        if (priorFormatting.Any(item => item.Status == "assessment-unavailable"))
        {
            WriteLifecycle(
                new
                {
                    schemaVersion = 1,
                    status = "incomplete",
                    lifecycle = "profile-update",
                    action = "Restore SDK project dependencies or provide the formatter required for a nonmutating assessment, then rerun dotnet hygiene.",
                    preHygieneFormatting = priorFormatting
                },
                output,
                "Profile reconciliation stopped because the formatting assessment was unavailable."
            );
            return 0;
        }

        ProfileResult reconciliation;

        try
        {
            reconciliation = engine.UpdateProfile();
        }
        catch (ProductException error)
        {
            var incompatible = new
            {
                schemaVersion = 1,
                status = "incomplete",
                lifecycle = "profile-update",
                action = "Resolve the unsupported or malformed hygiene profile without discarding repository data, then rerun dotnet hygiene.",
                compatibilityError = error.Message
            };

            WriteLifecycle(incompatible, output, "The installed tool cannot safely reconcile this profile state.");
            return 0;
        }

        transaction.Verify();

        bool materialPolicyChange = !string.Equals(
            acceptedPolicySnapshot,
            PolicySnapshotSha256(engine.Root),
            StringComparison.OrdinalIgnoreCase
        );

        if (reconciliation.ChangedPaths.Count > 0 || materialPolicyChange)
        {
            FormatObservation[] restrictedStyle = [];

            transaction.Verify();

            if (restrictedStyle.Any(item => item.Status == "failed"))
            {
                transaction.Verify();

                var failed = new
                {
                    schemaVersion = 1,
                    status = "incomplete",
                    lifecycle = "profile-update",
                    action = "Resolve the formatter failure and rerun dotnet hygiene; profile migration and source changes remain inspectable for explicit recovery.",
                    rolledBack = false,
                    recovery = "Partial work remains inspectable; recovery is explicit and agent-owned.",
                    failedFormatterSteps = restrictedStyle
                };

                WriteLifecycle(
                    failed,
                    output,
                    "Profile update failed during restricted formatting. No new baseline was accepted."
                );
                return 0;
            }

            RewriteResult normalized = new RewriteEngine().Rewrite("normalize", []);

            transaction.Verify();

            RewriteResult formatted = new(
                "format",
                normalized.TargetCount,
                0,
                normalized.TargetCount,
                [],
                ["format.csharp.sdk.whitespace (included in normalize pass)"]
            );

            transaction.Verify();

            string updateStatus = restrictedStyle.Any(item => item.Status == "failed")
                ? "incomplete"
                : "approval-required";
            string reportPath = SaveBaselineReport(
                engine.Root,
                priorFormatting,
                reconciliation,
                restrictedStyle,
                normalized,
                formatted,
                updateStatus
            );

            transaction.Verify();

            var updateReport = new
            {
                schemaVersion = 1,
                status = updateStatus,
                lifecycle = "profile-update",
                toolVersion = ToolVersion,
                changedPaths = reconciliation.ChangedPaths.Concat(
                    restrictedStyle.SelectMany(item => item.ChangedPaths)
                ).Concat(
                    normalized.ChangedPaths
                ).Concat(
                    formatted.ChangedPaths
                ).Distinct(
                    StringComparer.Ordinal
                ).Order(
                    StringComparer.Ordinal
                ),
                preHygieneFormatting = priorFormatting,
                restrictedStyle,
                reportPath = Path.GetRelativePath(
                    engine.Root,
                    reportPath
                ).Replace(
                    '\\',
                    '/'
                ),
                reportSha256 = FileSha256(reportPath)
            };

            WriteLifecycle(
                updateReport,
                output,
                updateStatus == "incomplete"
                    ? "Profile update validation is incomplete."
                    : "Profile policy changed. Review the new baseline and obtain explicit authorized external approval before proceeding."
            );
            return 0;
        }

        engine.RequireProfile();

        FormatObservation[] restrictedStyleGate = [];

        transaction.Verify();

        if (restrictedStyleGate.Any(item => item.Status == "failed"))
        {
            transaction.Verify();

            var failed = new
            {
                schemaVersion = 1,
                status = "incomplete",
                lifecycle = "gate",
                action = "Resolve the formatter failure and rerun dotnet hygiene; gate edits remain inspectable for explicit recovery.",
                rolledBack = false,
                recovery = "Partial work remains inspectable; recovery is explicit and agent-owned.",
                failedFormatterSteps = restrictedStyleGate
            };

            WriteLifecycle(failed, output, "Gate failed during restricted formatting. The gate is incomplete.");
            return 0;
        }

        RewriteResult normalizedGate = new RewriteEngine().Rewrite("normalize", []);

        transaction.Verify();

        RewriteResult formattedGate = new(
            "format",
            normalizedGate.TargetCount,
            0,
            normalizedGate.TargetCount,
            [],
            ["format.csharp.sdk.whitespace (included in normalize pass)"]
        );

        transaction.Verify();

        string[] changedPaths = normalizedGate.ChangedPaths.Concat(formattedGate.ChangedPaths).Distinct(
            StringComparer.Ordinal
        ).ToArray();
        string[] changedSources = GitLines(engine.Root, "status", "--porcelain", "--", "*.cs");
        string branch = GitLine(engine.Root, "branch", "--show-current");
        string defaultBase = DetectLocalDefaultBase(engine.Root);
        string defaultBranch = defaultBase.StartsWith("origin/", StringComparison.Ordinal)
            ? defaultBase["origin/".Length..]
            : "";
        CheckResult check;
        string gate;
        bool defaultBranchCurrent = branch.Length > 0 && branch == defaultBranch;
        bool hasValidFeatureBase = !defaultBranchCurrent &&
            defaultBase.Length > 0 &&
            GitExit(engine.Root, "merge-base", defaultBase, "HEAD") == 0;

        if (!defaultBranchCurrent && !hasValidFeatureBase)
        {
            var incomplete = new
            {
                schemaVersion = 1,
                status = "incomplete",
                lifecycle = "gate",
                action = "Identify an existing trusted comparison base for this feature branch (for example, dotnet hygiene check --base <trusted-ref>). Committed feature changes may be unreviewed; worktree-only inspection is unsafe and no remote or branch was inferred.",
                gate = (string?)null
            };

            WriteLifecycle(incomplete, output, "Cannot establish a complete comparison gate for this feature branch.");
            return 0;
        }
        if (hasValidFeatureBase)
        {
            gate = "base:" + defaultBase;
            check = engine.Check([], false, baseRef: defaultBase);
        }
        else if (changedSources.Length > 0)
        {
            gate = "worktree";
            check = engine.Check([], true);
        }
        else if (defaultBranchCurrent)
        {
            gate = "closed";
            check = engine.Check([], false);
        }
        else
        {
            var incomplete = new
            {
                schemaVersion = 1,
                status = "incomplete",
                lifecycle = "gate",
                action = "Identify a comparison base for this feature branch (for example, dotnet hygiene check --base <trusted-ref>); no remote or branch was inferred.",
                gate = (string?)null
            };

            WriteLifecycle(
                incomplete,
                output,
                "Cannot determine a safe source-change gate. Identify the intended comparison base or create a committed worktree baseline."
            );
            return 0;
        }

        WorkOrderFile[] workOrder = GroupWorkOrder(engine.Root, check.ReviewBatches);
        bool hasSemanticWork = check.ReviewBatches.Any(batch => batch.SampleCount > 0);
        string status = restrictedStyleGate.Any(item => item.Status == "failed") ||
            check.Findings.Count != 0 ||
            hasSemanticWork
            ? "incomplete"
            : "complete";
        var gateReport = new
        {
            schemaVersion = 1,
            status,
            lifecycle = "gate",
            gate,
            runId = check.RunId,
            changedPaths,
            restrictedStyle = restrictedStyleGate,
            findings = check.Findings.Select(PublicFinding),
            workOrder,
            batches = check.ReviewBatches.Select(PublicBatch),
            completion = new
            {
                commandExecution = "succeeded",
                semanticWork = hasSemanticWork
                    ? "selected work requires agent inspection and explicit per-rule acceptance"
                    : "no selected semantic work",
                deterministicFindings = check.Findings.Count == 0 ? "none" : "resolve findings and rerun dotnet hygiene"
            }
        };

        WriteLifecycle(
            gateReport,
            output,
            status == "complete"
                ? $"Gate {gate} is complete."
                : $"Gate {gate} has work to resolve. Follow only the selected work order, then rerun dotnet hygiene."
        );
        return 0;
    }

    private static int PrepareExistingBaseline(
        string output,
        HygieneEngine engine,
        AutonomousGitCheckpoint transaction,
        string lifecycle
    )
    {
        FormatObservation[] preFormat = AssessExistingFormat(engine.Root);

        if (preFormat.Any(item => item.Status == "assessment-unavailable"))
        {
            WriteLifecycle(
                new
                {
                    schemaVersion = 1,
                    status = "incomplete",
                    lifecycle,
                    action = "Restore SDK project dependencies or provide the formatter required for baseline assessment, then rerun dotnet hygiene bootstrap.",
                    preHygieneFormatting = preFormat
                },
                output,
                "Baseline preparation stopped before mutation because formatting assessment was unavailable."
            );
            return 0;
        }

        ProfileResult profile = engine.UpdateProfile();

        transaction.Verify();

        FormatObservation[] restrictedStyle = [];

        transaction.Verify();

        if (restrictedStyle.Any(item => item.Status == "failed"))
        {
            transaction.Verify();
            WriteLifecycle(
                new
                {
                    schemaVersion = 1,
                    status = "incomplete",
                    lifecycle,
                    action = "Resolve formatter failures and rerun dotnet hygiene bootstrap; baseline changes remain inspectable for explicit recovery.",
                    rolledBack = false,
                    recovery = "Partial work remains inspectable; recovery is explicit and agent-owned.",
                    failedFormatterSteps = restrictedStyle
                },
                output,
                "Baseline preparation failed during restricted formatting."
            );
            return 0;
        }

        RewriteResult normalized = new RewriteEngine().Rewrite("normalize", []);

        transaction.Verify();

        RewriteResult formatted = new(
            "format",
            normalized.TargetCount,
            0,
            normalized.TargetCount,
            [],
            ["format.csharp.sdk.whitespace (included in normalize pass)"]
        );

        transaction.Verify();

        string reportPath = SaveBaselineReport(
            engine.Root,
            preFormat,
            profile,
            restrictedStyle,
            normalized,
            formatted,
            "approval-required"
        );

        transaction.Verify();
        WriteLifecycle(
            new
            {
                schemaVersion = 1,
                status = "approval-required",
                lifecycle,
                toolVersion = ToolVersion,
                changedPaths = profile.ChangedPaths.Concat(
                    restrictedStyle.SelectMany(item => item.ChangedPaths)
                ).Concat(
                    normalized.ChangedPaths
                ).Concat(
                    formatted.ChangedPaths
                ).Distinct(
                    StringComparer.Ordinal
                ).Order(
                    StringComparer.Ordinal
                ),
                preHygieneFormatting = preFormat,
                reportPath = Path.GetRelativePath(engine.Root, reportPath).Replace(
                    '\\',
                    '/'
                ),
                reportSha256 = FileSha256(reportPath)
            },
            output,
            "Review the prepared baseline report and explicitly accept it before normal gate execution."
        );
        return 0;
    }

    private static int AcceptBaseline(
        string approver,
        string reportSha256,
        string output
    )
    {
        if (string.IsNullOrWhiteSpace(approver))
        {
            throw new ArgumentException(
                "--approver must identify the authorized external approver."
            );
        }
        if (string.IsNullOrWhiteSpace(reportSha256) || reportSha256.Length != 64 || !reportSha256.All(Uri.IsHexDigit))
        {
            throw new ArgumentException(
                "--report-sha256 must identify the exact 64-character SHA-256 of the reviewed baseline report."
            );
        }

        HygieneEngine engine = new();

        engine.RequireProfile();

        string statePath = Path.Combine(engine.Root, ".hygiene", ".state", "baseline-approval.json");

        if (!File.Exists(statePath))
        {
            throw new ProductException("No pending autonomous baseline approval was found.");
        }

        using JsonDocument current = JsonDocument.Parse(File.ReadAllText(statePath));

        if (current.RootElement.GetProperty("status").GetString() == "accepted")
        {
            throw new ProductException(
                "The baseline has already been accepted."
            );
        }
        if (current.RootElement.GetProperty("status").GetString() != "approval-required")
        {
            throw new ProductException(
                "The baseline has failed validation and cannot be accepted."
            );
        }
        if (!PendingBaselineIsCurrent(engine.Root, current.RootElement, out string staleReason))
        {
            throw new ProductException(
                $"Pending baseline cannot be accepted because it is stale: {staleReason} Run dotnet hygiene bootstrap to prepare a new report."
            );
        }

        string expectedReportHash = GetString(current.RootElement, "reportSha256")!;

        if (!string.Equals(expectedReportHash, reportSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new ProductException(
                "The supplied report hash does not match the exact pending report. Review the current report and retry with its reported SHA-256."
            );
        }

        string policySnapshot = GetString(current.RootElement, "policySnapshotSha256")!;
        var state = new
        {
            schemaVersion = 1,
            status = "accepted",
            acceptedAtUtc = DateTimeOffset.UtcNow,
            approver,
            reportPath = current.RootElement.GetProperty(
                "reportPath"
            ).GetString(),
            reportSha256 = expectedReportHash,
            baselineSnapshotSha256 = GetString(
                current.RootElement,
                "baselineSnapshotSha256"
            ),
            policySnapshotSha256 = policySnapshot,
            authorization = "caller assertion that the named approver was authorized and approved the exact report identified by reportSha256"
        };
        string temp = statePath + ".tmp";

        File.WriteAllText(temp, JsonSerializer.Serialize(state, Json), new System.Text.UTF8Encoding(false));
        File.Move(temp, statePath, true);

        var response = new
        {
            schemaVersion = 1,
            status = "accepted",
            approver,
            state.reportPath,
            reportSha256 = expectedReportHash
        };

        WriteLifecycle(response, output, $"Baseline acceptance recorded for {approver}.");
        return 0;
    }

    private static WorkOrderFile[] GroupWorkOrder(string root, IReadOnlyList<ReviewBatch> batches)
=>
    batches.SelectMany(batch => batch.Items.Select(item => (batch, item)))
            .GroupBy(
                pair => pair.item.Path,
                StringComparer.Ordinal
            )
            .OrderBy(
                group => group.Key,
                StringComparer.Ordinal
            )
            .Select(
                group =>
                {
                    string path = Path.GetFullPath(
                        Path.Combine(root, group.Key.Replace('/', Path.DirectorySeparatorChar))
                    );
                    string content = File.ReadAllText(path);
                    var evidenceByPath = group.SelectMany(pair => pair.item.Evidence ?? [])
                        .GroupBy(
                            excerpt => excerpt.Path,
                            StringComparer.Ordinal
                        ).ToArray();

                    if (!evidenceByPath.Any(evidence => evidence.Key == group.Key))
                    {
                        throw new ProductException(
                            $"Primary source evidence is missing for '{group.Key}'; rerun dotnet hygiene."
                        );
                    }
                    foreach (var evidenceGroup in evidenceByPath)
                    {
                        string evidencePath = Path.GetFullPath(
                            Path.Combine(root, evidenceGroup.Key.Replace('/', Path.DirectorySeparatorChar))
                        );

                        if (!evidencePath.StartsWith(
                            Path.GetFullPath(root) + Path.DirectorySeparatorChar,
                            StringComparison.OrdinalIgnoreCase
                        ) ||
                            !File.Exists(evidencePath))
                        {
                            throw new ProductException(
                                $"Related source evidence is unavailable for '{evidenceGroup.Key}'; rerun dotnet hygiene."
                            );
                        }

                        string evidenceContent = File.ReadAllText(evidencePath);
                        string actualHash = Convert.ToHexString(
                            System.Security.Cryptography.SHA256.HashData(
                                System.Text.Encoding.UTF8.GetBytes(evidenceContent)
                            )
                        );

                        if (evidenceGroup.Select(excerpt => excerpt.SourceSha256).Distinct(StringComparer.Ordinal).Count() != 1 ||
                            evidenceGroup.First().SourceSha256 != actualHash)
                        {
                            throw new ProductException(
                                $"Source context changed while preparing selected work for '{evidenceGroup.Key}'; rerun dotnet hygiene."
                            );
                        }
                    }

                    string hash = Convert.ToHexString(
                        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content))
                    );
                    WorkOrderItem[] items = group.Select(
                        pair => new WorkOrderItem(
                            pair.batch.RuleId,
                            pair.batch.RuleVersion,
                            pair.batch.Handle,
                            pair.item.Id,
                            pair.item.Line,
                            pair.item.Symbol,
                            pair.item.Summary,
                            pair.item.Declaration,
                            pair.batch.Questions,
                            pair.batch.Escalation,
                            pair.item.Occurrences,
                            pair.item.OccurrencePopulationCount,
                            pair.item.OccurrencesRemainingCount,
                            pair.item.ContextStatus,
                            pair.item.ObservedSignal,
                            pair.item.LegitimateCase,
                            pair.item.PrimaryAnchor,
                            pair.item.RelatedAnchors,
                            pair.item.Evidence,
                            pair.item.MissingEvidence
                        )
                    )
                        .OrderBy(
                            item => item.RuleId,
                            StringComparer.Ordinal
                        ).ThenBy(
                            item => item.ItemId,
                            StringComparer.Ordinal
                        ).ToArray();

                    return new WorkOrderFile(group.Key, hash, items);
                }
            )
            .ToArray();

    private static FormatObservation[] AssessExistingFormat(string root)
    {
        string[] projects = EnumerateProjects(root);

        if (projects.Length == 0)
        {
            return [];
        }

        return projects.Select(
            project =>
            {
                (int exitCode, string stdout, string stderr) = RunProcess(
                    "dotnet",
                    root,
                    "format",
                    project,
                    "whitespace",
                    "--verify-no-changes",
                    "--no-restore"
                );

                string status = exitCode == 0
                    ? "clean"
                    : exitCode == 2
                        ? "drift"
                        : "assessment-unavailable";
                string details = string.Join(
                    Environment.NewLine,
                    new[] { stdout, stderr }.Where(value => !string.IsNullOrWhiteSpace(value))
                );

                return new FormatObservation(
                    Path.GetRelativePath(root, project).Replace('\\', '/'),
                    status,
                    details.Trim(),
                    []
                );
            }
        ).ToArray();
    }

    private static string[] EnumerateProjects(string root) =>
        Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
        .Where(
            path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(
                part => part is "bin" or "obj" or ".git"
            )
        )
        .Where(
            SdkProjectDetection.IsSdkStyle
        )
        .Order(
            StringComparer.OrdinalIgnoreCase
        ).ToArray();

    private static string SaveBaselineReport(
        string root,
        FormatObservation[] preFormat,
        ProfileResult profile,
        FormatObservation[] restrictedStyle,
        RewriteResult normalized,
        RewriteResult formatted,
        string status
    )
    {
        string directory = Path.Combine(root, ".hygiene", "reports");

        Directory.CreateDirectory(directory);

        string path = Path.Combine(
            directory,
            "baseline-" + DateTimeOffset.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + ".json"
        );
        string policySnapshot = PolicySnapshotSha256(root);
        string baselineSnapshot = BaselineSnapshotSha256(root, policySnapshot);
        var report = new
        {
            schemaVersion = 1,
            status,
            createdAtUtc = DateTimeOffset.UtcNow,
            tool = new
            {
                package = "DotNetAiCodeHygiene.Tool",
                version = ToolVersion
            },
            profile = new
            {
                id = "dotnet-11",
                version = 3
            },
            ruleVersions = HygieneEngine.Rules.Select(
                rule => new { rule.Id, rule.Version }
            ),
            baselineSnapshotSha256 = baselineSnapshot,
            policySnapshotSha256 = policySnapshot,
            changedPaths = profile.ChangedPaths.Concat(restrictedStyle.SelectMany(item => item.ChangedPaths)).Concat(
                normalized.ChangedPaths
            ).Concat(
                formatted.ChangedPaths
            ).Distinct(
                StringComparer.Ordinal
            ).Order(
                StringComparer.Ordinal
            ),
            preHygieneFormatting = preFormat,
            postHygieneFormatting = new
            {
                policy = "batched dotnet format style allowlist followed by whitespace formatting",
                sdkFormat = normalized.SelectedRuleIds,
                changedPaths = normalized.ChangedPaths.Concat(
                    formatted.ChangedPaths
                ).Distinct(
                    StringComparer.Ordinal
                )
            },
            remainingProfileFindings = profile.Findings,
            profileMigrationNotes = profile.MigrationNotes ?? [],
            validation = new
            {
                profileFindingCount = profile.FindingCount,
                normalizedChangedCount = normalized.ChangedCount,
                formatterChangedCount = formatted.ChangedCount
            },
            approval = new
            {
                required = true,
                accepted = false,
                instruction = status == "incomplete"
                    ? "Resolve all validation failures; this baseline cannot be accepted."
                    : "An authorized external approver must inspect the baseline and explicitly record acceptance."
            }
        };

        File.WriteAllText(path, JsonSerializer.Serialize(report, Json), new System.Text.UTF8Encoding(false));

        string reportSha256 = FileSha256(path);
        string approvalState = Path.Combine(root, ".hygiene", ".state", "baseline-approval.json");

        Directory.CreateDirectory(Path.GetDirectoryName(approvalState)!);
        File.WriteAllText(
            approvalState,
            JsonSerializer.Serialize(
                new
                {
                    schemaVersion = 1,
                    status,
                    reportPath = Path.GetRelativePath(root, path).Replace('\\', '/'),
                    reportSha256,
                    baselineSnapshotSha256 = baselineSnapshot,
                    policySnapshotSha256 = policySnapshot
                },
                Json
            ),
            new System.Text.UTF8Encoding(false)
        );
        return path;
    }

    private static bool PendingBaselineIsCurrent(
        string root,
        JsonElement approval,
        out string reason
    )
    {
        reason = "unknown stale baseline state";

        string? relative = GetString(approval, "reportPath");
        string? reportSha = GetString(approval, "reportSha256");
        string? baselineSha = GetString(approval, "baselineSnapshotSha256");
        string? policySha = GetString(approval, "policySnapshotSha256");

        if (string.IsNullOrWhiteSpace(relative) ||
            string.IsNullOrWhiteSpace(reportSha) ||
            string.IsNullOrWhiteSpace(baselineSha) ||
            string.IsNullOrWhiteSpace(policySha))
        {
            reason = "the pending approval record is missing its report or snapshot identity";
            return false;
        }

        string reportPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        string rootPrefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!reportPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(reportPath))
        {
            reason = "the pending report is missing or outside the repository";
            return false;
        }
        if (!string.Equals(FileSha256(reportPath), reportSha, StringComparison.OrdinalIgnoreCase))
        {
            reason = "the pending report bytes changed";
            return false;
        }
        try
        {
            using JsonDocument report = JsonDocument.Parse(File.ReadAllText(reportPath));

            if (GetString(report.RootElement, "status") != "approval-required"
                ||
                !string.Equals(
                    GetString(report.RootElement, "baselineSnapshotSha256"),
                    baselineSha,
                    StringComparison.OrdinalIgnoreCase
                )
                ||
                !string.Equals(
                    GetString(report.RootElement, "policySnapshotSha256"),
                    policySha,
                    StringComparison.OrdinalIgnoreCase
                ))
            {
                reason = "the pending report does not describe the approval record";
                return false;
            }
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            reason = "the pending report cannot be read or parsed";
            return false;
        }

        string currentPolicy = PolicySnapshotSha256(root);

        if (!string.Equals(currentPolicy, policySha, StringComparison.OrdinalIgnoreCase))
        {
            reason = "managed configuration, effective policy inputs, or tool/rule versions changed";
            return false;
        }
        if (!string.Equals(BaselineSnapshotSha256(root, currentPolicy), baselineSha, StringComparison.OrdinalIgnoreCase))
        {
            reason = "source or configuration bytes changed after the report was prepared";
            return false;
        }

        reason = "the report and relevant repository snapshot are current";
        return true;
    }

    private static bool AcceptedBaselineRecordIsValid(string root, JsonElement approval)
    {
        if (GetString(approval, "schemaVersion") != "1"
            ||
            string.IsNullOrWhiteSpace(GetString(approval, "approver"))
            ||
            string.IsNullOrWhiteSpace(GetString(approval, "policySnapshotSha256"))
            ||
            string.IsNullOrWhiteSpace(GetString(approval, "baselineSnapshotSha256")))
        {
            return false;
        }

        string? relative = GetString(approval, "reportPath");
        string? reportSha = GetString(approval, "reportSha256");

        if (string.IsNullOrWhiteSpace(relative) || string.IsNullOrWhiteSpace(reportSha))
        {
            return false;
        }

        string reportPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        string rootPrefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!reportPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(reportPath)
            ||
            !string.Equals(FileSha256(reportPath), reportSha, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        try
        {
            using JsonDocument report = JsonDocument.Parse(File.ReadAllText(reportPath));

            return GetString(report.RootElement, "status") == "approval-required"
                &&
                string.Equals(
                    GetString(report.RootElement, "baselineSnapshotSha256"),
                    GetString(approval, "baselineSnapshotSha256"),
                    StringComparison.OrdinalIgnoreCase
                )
                &&
                string.Equals(
                    GetString(report.RootElement, "policySnapshotSha256"),
                    GetString(approval, "policySnapshotSha256"),
                    StringComparison.OrdinalIgnoreCase
                );
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string PolicySnapshotSha256(string root) => RepositorySnapshotSha256(root, includeSources: false);

    private static string BaselineSnapshotSha256(string root, string policySnapshot) =>
        HashText(RepositorySnapshotSha256(root, includeSources: true) + "\n" + policySnapshot);

    private static string RepositorySnapshotSha256(string root, bool includeSources)
    {
        List<string> selected = new();

        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            string[] segments = relative.Split('/');

            if (segments.Any(segment => segment is ".git" or "bin" or "obj" or "artifacts"))
            {
                continue;
            }
            if (segments.Length >= 2 && segments[0] == ".hygiene" && segments[1] is "reports" or ".state")
            {
                continue;
            }

            string name = segments[^1];
            bool source = includeSources && name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
            bool policy = name.Equals(".editorconfig", StringComparison.OrdinalIgnoreCase)
                ||
                name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                ||
                name.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                ||
                name.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)
                ||
                name.Equals("global.json", StringComparison.OrdinalIgnoreCase)
                ||
                name.Equals("NuGet.config", StringComparison.OrdinalIgnoreCase)
                ||
                name.Equals("packages.lock.json", StringComparison.OrdinalIgnoreCase)
                ||
                name.Equals("dotnet-tools.json", StringComparison.OrdinalIgnoreCase)
                ||
                name.Equals("profile.json", StringComparison.OrdinalIgnoreCase)
                ||
                name.Equals("config.json", StringComparison.OrdinalIgnoreCase)
                ||
                name.Equals(".sln", StringComparison.OrdinalIgnoreCase)
                ||
                name.Equals(".slnx", StringComparison.OrdinalIgnoreCase);

            if (source || policy)
            {
                selected.Add(path);
            }
        }

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string text) => hash.AppendData(System.Text.Encoding.UTF8.GetBytes(text));
        Add(
            "versions=" + VersionContractSha256(
                ToolVersion,
                HygieneEngine.Rules.Select(rule => (rule.Id, rule.Version))
            ) + "\n"
        );

        foreach (string path in selected.OrderBy(path => Path.GetRelativePath(root, path), StringComparer.Ordinal))
        {
            Add(Path.GetRelativePath(root, path).Replace('\\', '/') + "\0");
            hash.AppendData(File.ReadAllBytes(path));
            Add("\0");
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string FileSha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static string HashText(string text) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    internal static string VersionContractSha256(string toolVersion, IEnumerable<(string RuleId, int Version)> ruleVersions)
    {
        var contract = new System.Text.StringBuilder().Append("tool=").Append(toolVersion).Append('\n');

        foreach ((string ruleId, int version) in ruleVersions.OrderBy(rule => rule.RuleId, StringComparer.Ordinal))
        {
            contract.Append("rule=").Append(ruleId).Append(':').Append(version).Append('\n');
        }
        return HashText(contract.ToString());
    }

    private static void WriteLifecycle<T>(
        T report,
        string output,
        string text
    )
    {
        if (output == "json")
        {
            if (releaseUpdateState is null)
            {
                Console.WriteLine(JsonSerializer.Serialize(report, Json));
            }
            else
            {
                Dictionary<string, JsonElement> envelope = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                    JsonSerializer.Serialize(report, Json),
                    Json
                )!;

                envelope["releaseUpdate"] = JsonSerializer.SerializeToElement(releaseUpdateState, Json);
                Console.WriteLine(JsonSerializer.Serialize(envelope, Json));
            }
        }
        else
        {
            using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(report, Json));
            JsonElement root = document.RootElement;

            Console.WriteLine($"Status: {GetString(root, "status") ?? "incomplete"}");
            Console.WriteLine(text);

            if (releaseUpdateState is not null)
            {
                Console.WriteLine(
                    $"Release update: {JsonSerializer.Serialize(releaseUpdateState, Json)}"
                );
            }
            if (GetString(root, "gate") is string gate)
            {
                Console.WriteLine($"Gate: {gate}");
            }
            if (GetString(root, "action") is string action)
            {
                Console.WriteLine($"Next action: {action}");
            }
            if (GetString(root, "reportPath") is string path)
            {
                Console.WriteLine($"Baseline report: {path}");
            }
            if (GetString(root, "reportSha256") is string reportSha256)
            {
                Console.WriteLine(
                    $"Baseline report SHA-256: {reportSha256}"
                );
            }
            if (root.TryGetProperty("changedPaths", out JsonElement changed) && changed.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement changedPath in changed.EnumerateArray())
                {
                    Console.WriteLine(
                        $"Changed: {changedPath.GetString()}"
                    );
                }
            }
            if (root.TryGetProperty("findings", out JsonElement findings) && findings.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement finding in findings.EnumerateArray())
                {
                    Console.WriteLine(
                        $"Finding: {GetString(finding, "ruleId")} {GetString(finding, "path")}:{GetString(
                            finding,
                            "line"
                        )} {GetString(
                            finding,
                            "message"
                        )}"
                    );
                }
            }
            if (root.TryGetProperty("workOrder", out JsonElement workOrder) &&
                workOrder.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement file in workOrder.EnumerateArray())
                {
                    Console.WriteLine(
                        $"Selected work: {GetString(file, "path")} (source SHA-256 {GetString(
                            file,
                            "currentContentSha256"
                        )})"
                    );

                    foreach (JsonElement item in file.GetProperty("items").EnumerateArray())
                    {
                        Console.WriteLine(
                            $"  {GetString(item, "ruleId")} {GetString(item, "batchHandle")} {GetString(item, "itemId")} {GetString(
                                item,
                                "declaration"
                            )}"
                        );
                        Console.WriteLine(
                            $"    Context: {GetString(item, "contextStatus") ?? "unspecified"}; signal: {GetString(
                                item,
                                "observedSignal"
                            ) ?? "unavailable"}"
                        );

                        if (item.TryGetProperty("evidence", out JsonElement evidence) &&
                            evidence.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement excerpt in evidence.EnumerateArray())
                            {
                                Console.WriteLine(
                                    $"    Source: {GetString(excerpt, "project")}:{GetString(excerpt, "path")}:{GetString(
                                        excerpt,
                                        "startLine"
                                    )}-{GetString(excerpt, "endLine")} {GetString(excerpt, "symbol")}"
                                );
                                Console.WriteLine(GetString(excerpt, "text"));
                            }
                        }
                        if (item.TryGetProperty("missingEvidence", out JsonElement missing) &&
                            missing.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement omission in missing.EnumerateArray())
                            {
                                Console.WriteLine(
                                    $"    Missing context: {omission.GetString()}"
                                );
                            }
                        }
                        foreach (JsonElement question in item.GetProperty("questions").EnumerateArray())
                        {
                            Console.WriteLine(
                                $"    {GetString(question, "id")}: {GetString(question, "text")}"
                            );
                        }

                        JsonElement escalation = item.GetProperty("escalation");

                        Console.WriteLine(
                            $"    Escalate to {GetString(escalation, "reviewerClass")}: {GetString(
                                escalation,
                                "condition"
                            )}"
                        );
                        Console.WriteLine($"    Action: {GetString(escalation, "command")}");
                    }
                }
            }
        }
    }

    private static string? GetString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static string[] GitLines(string root, params string[] args)
    {
        (int code, string stdout, _) = RunProcess("git", root, args);

        if (code != 0)
        {
            return [];
        }

        return stdout.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    }

    private static string GitLine(string root, params string[] args) => GitLines(root, args).FirstOrDefault() ?? "";

    private static int GitExit(string root, params string[] args) => RunProcess("git", root, args).ExitCode;

    private static string DetectLocalDefaultBase(string root)
    {
        string symbolic = GitLine(root, "symbolic-ref", "--short", "refs/remotes/origin/HEAD");

        if (symbolic.StartsWith("origin/", StringComparison.Ordinal)
            &&
            GitExit(root, "show-ref", "--verify", "--quiet", "refs/remotes/" + symbolic) == 0)
        {
            return symbolic;
        }

        string[] candidates = ["origin/main", "origin/master"];
        var available = candidates.Select(
            reference => (Reference: reference, Commit: GitLine(root, "rev-parse", "--verify", reference + "^{commit}"))
        )
            .Where(
                candidate => !string.IsNullOrWhiteSpace(candidate.Commit)
            ).ToArray();
        var remote = available.Where(candidate => candidate.Reference.StartsWith("origin/", StringComparison.Ordinal)).ToArray();

        if (remote.Length == 1)
        {
            return remote[0].Reference;
        }
        if (remote.Length > 1)
        {
            return "";
        }

        return "";
    }

    private static (int ExitCode, string Stdout, string Stderr) RunProcess(
        string executable,
        string workingDirectory,
        params string[] args
    ) => RunProcess(executable, workingDirectory, null, args);

    private static (int ExitCode, string Stdout, string Stderr) RunProcess(
        string executable,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment,
        params string[] args
    )
    {
        ProcessStartInfo start = new(executable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        if (environment is not null)
        {
            foreach ((string key, string? value) in environment)
            {
                if (value is null)
                {
                    start.Environment.Remove(
                        key
                    );
                }
                else
                {
                    start.Environment[key] = value;
                }
            }
        }
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(start) ?? throw new EnvironmentException(
            $"Could not start '{executable}'."
        );
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();

        process.WaitForExit();
        Task.WaitAll(stdoutTask, stderrTask);

        string stdout = stdoutTask.Result;
        string stderr = stderrTask.Result;

        return (process.ExitCode, stdout, stderr);
    }

    private static int RenderCheck(
        HygieneEngine engine,
        string[] paths,
        bool changed,
        string output,
        string? baseRef,
        bool reviewAll
    )
    {
        CheckResult r = engine.Check(paths, changed, baseRef: baseRef, reviewAll: reviewAll);

        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = r.SchemaVersion,
                        r.RunId,
                        findings = r.Findings.Select(PublicFinding),
                        r.IgnoredCount,
                        reviewBatches = r.ReviewBatches.Select(
                            PublicBatch
                        )
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            Console.WriteLine($"Run {r.RunId}: {r.Findings.Count} finding(s), {r.IgnoredCount} ignored.");

            foreach (Finding f in r.Findings)
            {
                string classification = f.Classification == "review-candidate"
                    ? " [review-candidate]"
                    : "";

                Console.WriteLine(
                    $"{f.Id} {f.RuleId}{classification} {f.Path}:{f.Line}:{f.Column} {f.Message} {f.Suggestion}"
                );
            }
            foreach (ReviewBatch b in r.ReviewBatches)
            {
                RenderBatchText(b);
            }
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }

    private static int RenderProfile(ProfileResult r, string output)
    {
        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        r.Command,
                        r.FindingCount,
                        r.Findings,
                        r.ChangedPaths,
                        migrationNotes = r.MigrationNotes ?? []
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            Console.WriteLine(
                $"{r.Command}: {r.ChangedPaths.Count} profile file(s) reconciled, {r.FindingCount} finding(s)"
            );

            foreach (var f in r.Findings)
            {
                Console.WriteLine($"{f.RuleId} {f.Path}: {f.Message} {f.Suggestion}");
            }
            foreach (string note in r.MigrationNotes ?? [])
            {
                Console.WriteLine("migration: " + note);
            }
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }

    private const string AgentGuidance = """
        The only supported command is dotnet hygiene. Run it from a Git repository; no arguments starts the autonomous lifecycle.
        Workflow: bootstrap and approve the baseline -> implement/change code -> run relevant tests -> deterministic formatting/normalization -> resolve selected findings/review work -> rerun dotnet hygiene. Semantic check targets: paths, --changed, --base <ref>, and --review-all are mutually exclusive. Manual format and normalize mutate source and require a valid Git HEAD recovery checkpoint plus a clean worktree and index.
        First use assesses existing formatting without mutation, bootstraps every eligible repository project, applies hygiene-owned formatting and normalization, and writes an approval-required baseline report. Inspect the diff and report. Only an authorized external approver may accept with dotnet hygiene baseline accept --approver <identity>; this command records the caller's assertion and does not verify authority.
        On an approved repository, dotnet hygiene formats and normalizes, detects a trusted source-change gate, runs deterministic checks, and prints selected-only semantic work grouped by file. Inspect each rule independently, remediate in context, and rerun dotnet hygiene after source changes. A complete status covers selected obligations only, not the entire repository population.
        When a feature-branch comparison is unambiguous, the lifecycle uses local origin/main; otherwise it uses actual worktree source changes. If the intended base is ambiguous, use dotnet hygiene check --base <trusted-ref>. The tool never fetches, pushes, commits, invents a remote, or calls a model/provider.
        Manual diagnostics: dotnet hygiene check [paths...], --changed, --base <ref>, --review-all; dotnet hygiene rules; dotnet hygiene explain; dotnet hygiene format [paths...]; dotnet hygiene normalize [paths...]; dotnet hygiene review expand <batch> [--offset <0,50,...>], dotnet hygiene review handoff <batch> [--offset <0,50,...>] --output json, dotnet hygiene review accept <batch> <item>.... Expansion and handoff return at most 50 obligations per page; JSON includes nextPageOffset. Handoff returns escalation-required and keeps those items outstanding. --changed belongs to read-only semantic check. There is no formatter preview because it duplicates SDK/project execution; use a disposable clean checkout and inspect the Git diff. Format runs SDK whitespace; normalize runs the fixed SDK style diagnostic allowlist and whitespace. --review-all remains bounded.
        Exhaustive audit: dotnet hygiene --yolo-all first asks whether the user explicitly tasked the calling agent. Proceed only with --attest-explicit-task; otherwise stop or pass --deny-explicit-task. A valid supported profile and accepted baseline are required; the audit will not create either. Continue with dotnet hygiene audit next --run <audit-dir>, record only external acceptable/problem/uncertain judgments with dotnet hygiene audit record --run <audit-dir> --file <judgments.json>, then create report.json and report.md with dotnet hygiene audit finish --run <audit-dir>. Problem/uncertain judgments require rationale. The audit is report-only: no source changes, formatting, normalization, normal acceptance, handoff, bootstrap, tool update, or provider call. Reports disclose that source changes during collection are not tracked. Source context stays in the chosen local audit directory.
        The 17 focused architecture, behavior, test, summary-documentation and comment rules share at most ten independently judged rule-subject obligations per normal gate. Changed subjects have priority; at most two slots may go to genuinely context-affected subjects, and unrelated background work is not selected. Explicit paths and --review-all remain within the ten-slot limit. Each selected item includes its fixed question, source-backed signal, legitimate-case boundary, stable anchors and up to eight excerpts/24,000 UTF-8 bytes; missing or truncated context is explicit. Expansion and handoff can inspect larger populations in bounded pages. The nine modernization families retain their separate five-package budget. Modern syntax is preferred; retain an occurrence with a meaningful native pragma for an SDK-suppressible diagnostic or a narrow `// hygiene:retain modernization.<rule-id> -- <reason>` source comment for hygiene-only candidates. Previous local modernization verdicts are not approval and are not migrated. Each independent semantic question is judged on its own evidence; the CLI never decides semantic quality. Acceptance revalidates source identity; changed evidence becomes new work. Visual-block is a contextual review candidate, never an automatic formatting request. Review batches are opportunities, not findings or population certification.
        Output: --output text|json. Exit 0 means command execution succeeded; inspect the lifecycle or audit status. An incomplete audit report returns exit 5; exit 2 means invalid invocation, 3 authorization or unusable input/state/safety prerequisite, 4 missing required dependency. Normal review state is under .hygiene/.state; audit checkpoints are separate under .hygiene/audits. The CLI invokes no model/provider. The old bare hygiene command and former CLI shapes have no pre-1.0 compatibility guarantee.
        """;

    private static int RenderRewrite(
        RewriteEngine engine,
        string command,
        string[] paths,
        string output
    )
    {
        if (output is not ("text" or "json"))
        {
            throw new ArgumentException("--output must be text or json.");
        }

        // Manual formatter calls are the recovery boundary. Autonomous lifecycle
        // formatting uses the adapter directly after its own checkpoint/authorization.
        if (string.IsNullOrWhiteSpace(GitLine(engine.Root, "rev-parse", "--verify", "HEAD^{commit}")))
        {
            throw new ProductException(
                "Manual format and normalize commands require a valid Git HEAD recovery checkpoint. Create an initial commit or restore a valid HEAD, then rerun."
            );
        }

        (int statusExitCode, string statusOutput, _) = RunProcess(
            "git",
            engine.Root,
            "status",
            "--porcelain=v1",
            "--untracked-files=all"
        );

        if (statusExitCode != 0)
        {
            throw new ProductException(
                "Manual format and normalize commands could not verify Git worktree/index cleanliness for the recovery checkpoint. Repair Git status and rerun."
            );
        }

        if (statusOutput.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).Length > 0)
        {
            throw new ProductException(
                "Mutating format and normalize commands require a clean Git worktree and index. Commit or explicitly restore the intended changes, then rerun."
            );
        }

        RewriteResult r = engine.Rewrite(command, paths);

        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        r.Command,
                        r.TargetCount,
                        r.ChangedCount,
                        r.UnchangedCount,
                        r.ChangedPaths,
                        r.SelectedRuleIds
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            Console.WriteLine(
                $"{r.Command}: {r.ChangedCount} changed, {r.UnchangedCount} unchanged of {r.TargetCount} target(s)"
            );
            Console.WriteLine("Rules: " + string.Join(", ", r.SelectedRuleIds));

            foreach (string path in r.ChangedPaths)
            {
                Console.WriteLine($"  {path}");
            }
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }

    private static object PublicFinding(Finding f) => new { f.Id, f.Handle, f.RuleId, f.RuleVersion, f.Classification, f.Path, f.Line, f.Column, f.Symbol, f.Message, f.Suggestion };

    private static object PublicBatch(ReviewBatch b) => new { b.Id, b.Handle, b.RuleId, b.RuleVersion, b.Mode, b.ReviewerClass, b.PopulationCount, b.SampleCount, b.PageOffset, b.NextPageOffset, b.Questions, b.Escalation, items = b.Items };

    private static int RenderReview(ReviewBatch batch, string output)
    {
        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 2,
                        reviewBatch = PublicBatch(batch)
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            RenderBatchText(batch);
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }

    private static int RenderAcceptance(ReviewAcceptance acceptance, string output)
    {
        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        acceptance.BatchHandle,
                        acceptance.RuleId,
                        acceptedItemIds = acceptance.ItemIds,
                        acceptance.AcceptedCount
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            Console.WriteLine(
                $"Accepted {acceptance.AcceptedCount} review item(s) from {acceptance.BatchHandle} ({acceptance.RuleId}): {string.Join(
                    ", ",
                    acceptance.ItemIds
                )}"
            );
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }

    private static int RenderModernizationDecision(ModernizationDecisionResult decision, string output)
    {
        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        status = "recorded",
                        decision.BatchHandle,
                        decision.RuleId,
                        decision.OccurrenceId,
                        decision.Verdict
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            Console.WriteLine(
                $"Recorded {decision.Verdict} judgment for {decision.OccurrenceId} ({decision.RuleId})."
            );
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }

    private static void RenderBatchText(ReviewBatch b)
    {
        Console.WriteLine(
            $"{b.Id} {b.RuleId} — {b.Mode} {b.SampleCount}/{b.PopulationCount} — reviewer: {b.ReviewerClass}"
        );

        if (b.Mode == "expanded")
        {
            Console.WriteLine(
                $"  Page offset: {b.PageOffset}; next offset: {b.NextPageOffset?.ToString() ?? "none"}"
            );
        }
        foreach (ReviewItem item in b.Items)
        {
            Console.WriteLine($"  {item.Id} {item.Path}:{item.Line}:{item.Column} {item.Symbol} — {item.Summary}");

            if (item.ContextStatus is not null)
            {
                Console.WriteLine(
                    $"    Context: {item.ContextStatus}; signal: {item.ObservedSignal ?? "unavailable"}"
                );
            }
            foreach (ReviewEvidenceExcerpt excerpt in item.Evidence ?? [])
            {
                Console.WriteLine(
                    $"    Source: {excerpt.Project}:{excerpt.Path}:{excerpt.StartLine}-{excerpt.EndLine} {excerpt.Symbol}"
                );
                Console.WriteLine(excerpt.Text);
            }
            foreach (string missing in item.MissingEvidence ?? [])
            {
                Console.WriteLine(
                    $"    Missing context: {missing}"
                );
            }
            foreach (ReviewOccurrence occurrence in item.Occurrences ?? [])
            {
                Console.WriteLine(
                    $"    {occurrence.Id} {occurrence.Path}:{occurrence.Line} {occurrence.DiagnosticId}: {occurrence.PreviewTitle}"
                );
            }
        }

        foreach (ReviewQuestion question in b.Questions)
        {
            Console.WriteLine($"  {question.Id}: {question.Text}");
        }

        if (b.Mode == "expanded" && b.NextPageOffset is int nextPage)
        {
            Console.WriteLine($"  Continue: dotnet hygiene review expand {b.Handle} --offset {nextPage}");
        }
        if (b.Mode == "sample")
        {
            Console.WriteLine($"  Escalate: {b.Escalation.Condition} Run: dotnet hygiene review expand {b.Handle}");
        }
    }

    private static int RenderFinding(Finding f, string output)
    {
        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        f.RuleId,
                        f.RuleVersion,
                        f.Classification,
                        f.Path,
                        f.Line,
                        f.Column,
                        f.Observation,
                        f.Reason,
                        f.Suggestion,
                        f.Constraint
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            Console.WriteLine(
                $"{f.RuleId} v{f.RuleVersion} ({f.Classification})\n{f.Path}:{f.Line}:{f.Column}\nObservation: {f.Observation}\nWhy: {f.Reason}\nSuggestion: {f.Suggestion}\nConstraint: {f.Constraint}"
            );
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }

    private static int RenderRules(HygieneEngine e, string output)
    {
        var values = e.ListRules().Select(
            x => new
            {
                x.Rule.Id,
                x.Rule.Version,
                x.Rule.OutputKind,
                x.Rule.Classification,
                x.Rule.Purpose,
                x.Rule.Configurable,
                x.Enabled,
                capabilities = new
                {
                    check = x.Rule.Diagnose,
                    format = x.Rule.FormatRemediate,
                    normalize = x.Rule.NormalizeRemediate,
                    editorConfig = x.Rule.EditorConfigProject,
                    profile = x.Rule.ProfileRemediate
                }
            }
        );

        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        rules = values
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            foreach (var r in values)
            {
                Console.WriteLine(
                    $"{r.Id} v{r.Version} [{string.Join(
                        ",",
                        new[] {
                            r.capabilities.check ? "check" : null,
                            r.capabilities.format ? "format" : null,
                            r.capabilities.normalize ? "normalize" : null,
                            r.capabilities.editorConfig ? "editorconfig" : null,
                            r.capabilities.profile ? "profile" : null
                        }.Where(
                            x => x is not null
                        )
                    )}; {(r.Configurable ? "configurable" : "mandatory")}; {(r.Enabled ? "enabled" : "disabled")}] {r.Purpose}"
                );
            }
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }

    private static int RenderIgnores(IReadOnlyList<IgnoreView> values, string output)
    {
        if (output == "json")
        {
            Console.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        schemaVersion = 1,
                        ignores = values
                    },
                    Json
                )
            );
        }
        else if (output == "text")
        {
            foreach (var x in values)
            {
                Console.WriteLine($"{x.Id} {x.State} {x.RuleId} {x.Path} {x.Reason}");
            }
        }
        else
        {
            throw new ArgumentException("--output must be text or json.");
        }

        return 0;
    }
}
