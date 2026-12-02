using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

public sealed record Rule(
    string Id,
    int Version,
    string OutputKind,
    string Classification,
    string Purpose,
    bool Configurable = true,
    bool Diagnose = true,
    bool FormatRemediate = false,
    bool NormalizeRemediate = false,
    bool EditorConfigProject = false,
    bool ProfileRemediate = false
);

public sealed record Finding(
    string Id,
    string Handle,
    string RuleId,
    int RuleVersion,
    string Classification,
    string Path,
    int Line,
    int Column,
    string? Symbol,
    string Message,
    string Suggestion,
    string Observation,
    string Reason,
    string Constraint,
    string Anchor,
    string Fingerprint,
    string? Discriminator = null
);

public sealed record ReviewQuestion(string Id, string Text);

public sealed record ReviewItem(
    string Id,
    string Path,
    int Line,
    int Column,
    string Symbol,
    string Summary,
    string Declaration,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<ReviewOccurrence>? Occurrences = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? OccurrencePopulationCount = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int? OccurrencesRemainingCount = null,
    string? Question = null,
    string? LegitimateCase = null,
    string? ObservedSignal = null,
    string? ContextStatus = null,
    ReviewAnchor? PrimaryAnchor = null,
    IReadOnlyList<ReviewAnchor>? RelatedAnchors = null,
    IReadOnlyList<ReviewEvidenceExcerpt>? Evidence = null,
    IReadOnlyList<string>? MissingEvidence = null
);

public sealed record ReviewAnchor(
    string Project,
    string Path,
    int Line,
    int Column,
    string Symbol,
    string Relation
);

public sealed record ReviewEvidenceExcerpt(
    string Project,
    string Path,
    int StartLine,
    int EndLine,
    string Symbol,
    string Text,
    string SourceSha256
);

public sealed record ReviewOccurrence(
    string Id,
    string DiagnosticId,
    string Path,
    int Line,
    int Column,
    string Owner,
    string OriginalSyntax,
    string Context,
    string PreviewTitle,
    string Preview,
    string Question,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? SourceExceptionReason = null
)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal Microsoft.CodeAnalysis.Text.TextSpan? CandidateSpan
    {
        get; init;
    }
}

public sealed record ModernizationDecisionResult(
    string BatchHandle,
    string RuleId,
    string OccurrenceId,
    string Verdict
);

public sealed record ReviewEscalation(
    string Condition,
    string Command,
    string ReviewerClass
);

public sealed record ReviewSource(string Path, string Content);

public sealed record ReviewAcceptance(
    string BatchHandle,
    string RuleId,
    IReadOnlyList<string> ItemIds
)
{
    public int AcceptedCount => ItemIds.Count;
}

public sealed record ReviewBatch(
    string Id,
    string Handle,
    string RuleId,
    int RuleVersion,
    string Mode,
    string ReviewerClass,
    int PopulationCount,
    int SampleCount,
    IReadOnlyList<ReviewQuestion> Questions,
    ReviewEscalation Escalation,
    IReadOnlyList<ReviewItem> Items,
    string PopulationFingerprint,
    IReadOnlyList<ReviewItem>? PopulationItems = null,
    IReadOnlyList<ReviewSource>? SourceContents = null,
    int PageOffset = 0,
    int? NextPageOffset = null
);

public sealed record ReviewRequestSource(string RunId, string BatchHandle);

public sealed record ReviewRequestRule(string Id, int Version);

public sealed record SemanticReviewRequest(
    int SchemaVersion,
    string Kind,
    string HandoffId,
    string CreatedAtUtc,
    ReviewRequestSource Source,
    ReviewRequestRule Rule,
    string Mode,
    string ReviewerClass,
    int PopulationCount,
    IReadOnlyList<ReviewQuestion> Questions,
    IReadOnlyList<ReviewItem> Items,
    IReadOnlyList<ReviewSource> Sources,
    int PageOffset = 0,
    int? NextPageOffset = null
);

public sealed record CheckResult(
    int SchemaVersion,
    string RunId,
    IReadOnlyList<Finding> Findings,
    int IgnoredCount,
    IReadOnlyList<ReviewBatch> ReviewBatches
);

public sealed record IgnoreDecision(
    string Id,
    string RuleId,
    int RuleVersion,
    string Path,
    string Anchor,
    string Fingerprint,
    string Reason,
    DateTimeOffset CreatedAt,
    string? Discriminator = null
);

public sealed record IgnoreView(
    string Id,
    string RuleId,
    string Path,
    string State,
    string Reason
);

public sealed class ProductException(string message) : Exception(message);

public sealed class EnvironmentException(string message) : Exception(message);

public sealed class HygieneEngine
{
    public static readonly Rule[] Rules = RuleCatalog.All.ToArray();
    private readonly string root;
    private readonly string hygiene;
    private readonly Action? beforeAtomicReplace;
    private readonly HygieneDependencies dependencies;
    private readonly RuleModuleRunner ruleRunner;

    private readonly JsonSerializerOptions json = new() {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false
    };

    public HygieneEngine(string? cwd = null) : this(cwd, null, null, HygieneDependencies.Production) { }

    internal HygieneEngine(string? cwd, Action? beforeAtomicReplace) : this(
        cwd,
        beforeAtomicReplace,
        null,
        HygieneDependencies.Production
    ) { }

    internal HygieneEngine(
        string? cwd,
        Action? beforeAtomicReplace,
        IReadOnlyList<IRuleModule>? modules
    ) : this(cwd, beforeAtomicReplace, modules, HygieneDependencies.Production) { }

    internal HygieneEngine(
        string? cwd,
        Action? beforeAtomicReplace,
        IReadOnlyList<IRuleModule>? modules,
        HygieneDependencies dependencies
    )
    {
        this.beforeAtomicReplace = beforeAtomicReplace;
        this.dependencies = dependencies;
        ruleRunner = new RuleModuleRunner(modules ?? RuleCatalog.Modules);

        string dir = RepositorySession.FindRoot(cwd);

        root = dir;
        hygiene = Path.Combine(root, ".hygiene");
    }

    public string Root => root;

    private ProfileManager Profile => new(root, null, dependencies.EffectiveFor(root));

    public ProfileResult Bootstrap(string output = "text") => Profile.Bootstrap(output);

    public ProfileResult UpdateProfile(string output = "text") => Profile.Update(output);

    public void RequireProfile() => Profile.RequireCurrent();

    public IReadOnlyList<ProfileFinding> AnalyzeProfile() => Profile.Analyze();

    private T Read<T>(string path, T fallback)
    {
        if (!File.Exists(path))
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), json) ?? throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            throw new ProductException($"Invalid state file '{Path.GetRelativePath(root, path)}'.");
        }
    }

    private static string? Snapshot(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    private void WriteAtomic(
        string path,
        string content,
        string? expected = null,
        bool verifyExpected = false
    )
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        string? original = verifyExpected ? expected : Snapshot(path);

        if (Snapshot(path) != original)
        {
            throw new ProductException("State changed concurrently; retry the command.");
        }

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            beforeAtomicReplace?.Invoke();

            if (Snapshot(path) != original)
            {
                throw new ProductException("State changed concurrently; retry the command.");
            }

            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private string ConfigPath => Path.Combine(hygiene, "config.json");

    private string DecisionsPath => Path.Combine(hygiene, "decisions.json");

    private string LatestPath => Path.Combine(hygiene, ".state", "latest-run.json");

    private string[] Disabled
    {
        get
        {
            Config value = Read(ConfigPath, new Config(1, []));

            if (value.SchemaVersion != 1
                || value.DisabledRules is null
                || value.DisabledRules.Distinct(StringComparer.Ordinal).Count() != value.DisabledRules.Length)
            {
                throw new ProductException(
                    "Invalid or unsupported .hygiene/config.json; no repository files were changed."
                );
            }

            string[] unsupported = value.DisabledRules.Where(id => !Rules.Any(r => r.Id == id && r.Configurable)).Order(
                StringComparer.Ordinal
            ).ToArray();

            if (unsupported.Length > 0)
            {
                throw new ProductException(
                    "Unsupported .hygiene/config.json: these rule identifiers are not configurable in this product (" + string.Join(
                        ", ",
                        unsupported
                    ) +
                        "). Historical configuration is not migrated; explicitly archive or resolve it, then rerun. No repository files were changed."
                );
            }

            return value.DisabledRules;
        }
    }

    private DecisionFile ReadDecisions()
    {
        DecisionFile value = Read(DecisionsPath, new DecisionFile(1, []));

        if (value.SchemaVersion != 1
            || value.Decisions is null
            || value.Decisions.Any(
                d => d is null
                    || string.IsNullOrEmpty(d.Id)
                    || d.Id.Length < 3
                    || !d.Id.StartsWith("I-", StringComparison.Ordinal)
                    || !Rules.Any(r => r.Id == d.RuleId && r.Configurable)
                    || d.RuleVersion < 1
                    || string.IsNullOrEmpty(d.Fingerprint)
                    || d.Fingerprint.Length != 64
            )
            || value.Decisions.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count() != value.Decisions.Length)
        {
            throw new ProductException("Invalid or unsupported .hygiene/decisions.json.");
        }

        return value;
    }

    private sealed record Config(int SchemaVersion, string[] DisabledRules);

    private sealed record RunSnapshot(
        int SchemaVersion,
        string RunId,
        Finding[] Findings,
        int IgnoredCount,
        ReviewBatch[]? ReviewBatches = null,
        string[]? TargetPaths = null,
        bool ChangedScope = false,
        string[]? InputPaths = null,
        ReviewTicketAssociation[]? ReviewTickets = null,
        string? BaseRef = null,
        bool ReviewAll = false,
        string? GateIdentity = null
    );

    private sealed record DecisionFile(int SchemaVersion, IgnoreDecision[] Decisions);

    public void SetRule(string id, bool enabled)
    {
        Rule rule = Rules.SingleOrDefault(r => r.Id == id) ?? throw new ProductException($"Unknown rule ID '{id}'.");

        if (!rule.Configurable)
        {
            throw new ProductException($"Rule '{id}' is mandatory and cannot be enabled or disabled.");
        }

        string[] current = Disabled;
        string? original = Snapshot(ConfigPath);

        string[] next = enabled
            ? current.Where(x => x != id).ToArray()
            : current.Append(id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        string updated = JsonSerializer.Serialize(new Config(1, next), json);

        Profile.ReconcileRuleToggle(updated, next, original, beforeAtomicReplace);
    }

    public IReadOnlyList<(Rule Rule, bool Enabled)> ListRules() =>
        Rules.Select(r => (r, !r.Configurable || !Disabled.Contains(r.Id, StringComparer.Ordinal))).ToArray();

    internal string[] ResolveTargets(string[] paths, bool changed)
    {
        using RepositorySession session = new(root, dependencies);

        return session.ResolveTargets(paths, changed);
    }

    public CheckResult Check(
        string[] paths,
        bool changed,
        bool applyIgnores = true,
        bool includeDisabled = false,
        bool publishLatest = true,
        string? baseRef = null,
        bool reviewAll = false
    ) =>
        CheckCore(paths, changed, applyIgnores, includeDisabled, publishLatest, baseRef: baseRef, reviewAll: reviewAll);

    /// <summary>Runs the complete enabled rule population without publishing normal review state.</summary>
    internal (CheckResult Result, int SourceDocuments, int Projects) CheckExhaustiveAuditSnapshot()
    {
        int documents = 0;
        int projects = 0;

        CheckResult result = CheckCore(
            [],
            false,
            false,
            false,
            false,
            reviewAll: true,
            exhaustiveAudit: true,
            auditScopeSink: (documentCount, projectCount) =>
            {
                documents = documentCount;
                projects = projectCount;
            }
        );

        return (result, documents, projects);
    }

    private CheckResult CheckCore(
        string[] paths,
        bool changed,
        bool applyIgnores,
        bool includeDisabled,
        bool publishLatest,
        List<ReviewTicketAssociation>? ticketSink = null,
        string? baseRef = null,
        bool reviewAll = false,
        Action<string>? gateIdentitySink = null,
        bool exhaustiveAudit = false,
        Action<int, int>? auditScopeSink = null,
        string? expandRuleId = null,
        int expandPageOffset = 0,
        bool createReviewTickets = true
    )
    {
        RequireProfile();

        using RepositorySession session = new(root, dependencies);

        if (reviewAll
            && (
                baseRef is not null
                || changed
                || paths.Length > 0
            ))
        {
            throw new ArgumentException("--review-all is incompatible with --base, --changed, and explicit paths.");
        }

        string[] targets = session.ResolveTargets(paths, changed, baseRef);
        string[] changedPaths = session.ChangedPaths(changed, baseRef);

        string mode = baseRef is not null
            ? (changedPaths.Length == 0
                ? "closed"
                : "base")
            : changed
                ? (changedPaths.Length == 0
                    ? "closed"
                    : "changed")
                : paths.Length > 0
                    ? "paths"
                    : reviewAll
                        ? "all"
                        : "closed";

        string inspectionMode = baseRef is not null
            ? "base"
            : changed
                ? "changed"
                : paths.Length > 0
                    ? "paths"
                    : reviewAll
                        ? "all"
                        : "full";

        if (mode == "paths")
        {
            changedPaths = targets.Select(session.Relative).ToArray();
        }

        Dictionary<string, HashSet<int>> changedLines = mode == "paths"
            ? targets.ToDictionary(
                session.Relative,
                path => Enumerable.Range(1, File.ReadAllLines(path).Length).ToHashSet(),
                StringComparer.Ordinal
            )
            : changed || baseRef is not null
                ? session.ChangedLineNumbers(changedPaths, changed, baseRef)
                : new(StringComparer.Ordinal);

        string resolvedBase = baseRef is not null ? session.MergeBase(baseRef) : "";
        string head;

        try
        {
            head = session.HeadId();
        }
        catch (EnvironmentException) when (!changed && baseRef is null)
        {
            head = "NO-GIT-HEAD";
        }

        if (!changed
            && baseRef is null
            && head == "UNBORN")
        {
            head = "NO-GIT-HEAD";
        }

        string gateData = string.Join(
            "\n",
            new[] { root, mode, resolvedBase, head }.Concat(
                targets.Select(
                    path => session.Relative(path) + "\0" + GateLocalReviewStore.Fingerprint(File.ReadAllText(path))
                ).Order(
                    StringComparer.Ordinal
                )
            )
        );

        string gateId = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(gateData))
        );

        Dictionary<string, (Project Project, Document Document)> projectsByTarget = session.AssignTargets(
            targets,
            paths
        );

        string[] disabled = includeDisabled ? [] : Disabled;
        IgnoreDecision[] decisions = ReadDecisions().Decisions;

        Document[] reportingDocuments = projectsByTarget.Values.Select(value => value.Document).DistinctBy(
            document => document.Id
        ).ToArray();

        auditScopeSink?.Invoke(reportingDocuments.Length, session.Projects.Count);

        RuleContext ruleContext = new(
            session,
            reportingDocuments,
            new GateSelectionContext(
                gateId,
                exhaustiveAudit ? "exhaustive" : mode,
                changedPaths.ToHashSet(StringComparer.Ordinal),
                changedLines,
                expandRuleId,
                expandPageOffset
            ),
            exhaustiveAudit
        );

        IReadOnlyList<RuleModuleExecution> executions = SharedModernizationBudget.SelectExecutions(
            ruleRunner.Run(ruleContext, disabled.ToHashSet(StringComparer.Ordinal)),
            ruleContext
        );

        executions = GeneralSemanticBudget.SelectExecutions(executions, ruleContext);

        string completeGateIdentity = GateLocalReviewStore.GateIdentity(
            gateId,
            inspectionMode,
            resolvedBase,
            head,
            targets.Select(session.Relative),
            executions.Where(
                execution => RuleCatalog.SemanticReviewModules.Any(
                    module => module.Descriptor.Id == execution.Descriptor.Id
                )
            )
                .Select(
                    execution => (execution.Descriptor.Id, execution.Descriptor.Version, (IEnumerable<ReviewSubject>)execution.Result.ReviewSubjects)
                )
        );

        gateIdentitySink?.Invoke(completeGateIdentity);

        var candidates = executions.SelectMany(execution => execution.Result.Findings).ToList();

        var active = candidates.Where(c => !applyIgnores || !decisions.Any(d => Same(d, c))).OrderBy(
            c => Array.FindIndex(Rules, r => r.Id == c.RuleId)
        ).ThenBy(
            c => c.Path,
            StringComparer.Ordinal
        ).ThenBy(
            c => c.Line
        ).ThenBy(
            c => c.Column
        ).ThenBy(
            c => c.Fingerprint,
            StringComparer.Ordinal
        ).ToArray();

        string run = "R-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5))[..8];

        for (int i = 0; i < active.Length; i++)
        {
            string id = "F-" + (i + 1);

            active[i] = active[i] with
            {
                Id = id,
                Handle = run + "/" + id
            };
        }

        int ignored = candidates.Count - active.Length;

        SemanticReviewMaterialization review = RuleCatalog.SemanticReviewRunner.BuildBatches(
            run,
            executions,
            createTickets: createReviewTickets && !exhaustiveAudit,
            includeSourceContents: exhaustiveAudit || expandRuleId is not null
        );

        ticketSink?.AddRange(review.Tickets);

        ReviewBatch[] batches = review.Batches;
        CheckResult result = new(2, run, active, ignored, batches);

        if (publishLatest)
        {
            string[] storedTargets = targets.Select(p => Path.GetRelativePath(root, p).Replace('\\', '/')).ToArray();

            string[] storedInputs = changed || baseRef is not null
                ? []
                : paths.Select(p => Path.GetFullPath(Path.IsPathRooted(p)
                    ? p
                    : Path.Combine(root, p)))
                .Select(
                    p => Path.GetRelativePath(root, p).Replace('\\', '/')
                ).ToArray();

            ReviewBatch[] storedBatches = batches.Select(
                batch => batch with
                {
                    Items = batch.Items.Select(item => item with { Evidence = null }).ToArray(),
                    PopulationItems = batch.PopulationItems?.Select(item => item with { Evidence = null }).ToArray(),
                    SourceContents = null
                }
            ).ToArray();

            string latest = JsonSerializer.Serialize(
                new RunSnapshot(
                    2,
                    run,
                    active,
                    ignored,
                    storedBatches,
                    storedTargets,
                    changed || baseRef is not null,
                    storedInputs,
                    review.Tickets,
                    baseRef,
                    reviewAll,
                    completeGateIdentity
                ),
                json
            );

            WriteAtomic(LatestPath, latest);
        }

        return result;
    }

    internal static ReviewBatchMaterialization BuildReviewBatch(
        string run,
        Rule rule,
        int batchNumber,
        IReadOnlyList<ReviewSubject> subjects,
        IReadOnlyList<ReviewSubject> selectedSubjects,
        Dictionary<string, string> sourceContents,
        IReadOnlyList<ReviewQuestion> questions,
        string escalationCondition,
        string escalatedReviewerClass,
        string reviewerClass,
        bool createTickets = true,
        bool includeSourceContents = false
    )
    {
        var ordered = subjects.GroupBy(s => s.Identity, StringComparer.Ordinal).Select(g => g.First())
            .OrderBy(
                s => s.Item.Path,
                StringComparer.Ordinal
            ).ThenBy(
                s => s.Item.Line
            ).ThenBy(
                s => s.Identity,
                StringComparer.Ordinal
            )
            .Select(
                s => (Subject: s, s.Identity, s.Content, s.Item, ContentFingerprint: GateLocalReviewStore.CandidateFingerprint(
                    s
                ))
            )
            .ToArray();

        string populationData = string.Join("\n", ordered.Select(s => s.Identity + "\0" + s.ContentFingerprint));

        string population = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(rule.Id + "\0" + rule.Version + "\0" + populationData))
        );

        string? question = questions.Count == 1 ? questions[0].Text : null;

        ReviewItem CreateItem(
            (ReviewSubject Subject, string Identity, string Content, ReviewItem Item, string ContentFingerprint) s,
            int index,
            bool selected
        )
        {
            string project = s.Identity.Split('\0', 2)[0];

            ReviewAnchor primary = s.Subject.PrimaryAnchor ?? new ReviewAnchor(
                project,
                s.Item.Path,
                s.Item.Line,
                s.Item.Column,
                s.Item.Symbol,
                "primary"
            );

            ReviewAnchor[] related = s.Subject.RelatedAnchors?.ToArray() ?? [];

            ReviewItem item = s.Item with
            {
                Id = "RI-" + (index + 1),
                Question = question,
                LegitimateCase = s.Subject.LegitimateCase,
                ObservedSignal = s.Subject.ObservedSignal,
                PrimaryAnchor = primary,
                RelatedAnchors = related
            };

            if (!selected)
            {
                return item;
            }

            return ReviewEvidenceBuilder.Build(
                item,
                primary,
                related,
                sourceContents,
                question,
                s.Subject.LegitimateCase,
                s.Subject.ObservedSignal,
                s.Subject.EvidenceLimitation
            ).Item;
        }

        ReviewItem[] all = ordered.Select((s, i) => CreateItem(s, i, false)).ToArray();

        var ids = ordered.Select((s, i) => (s.Identity, Id: "RI-" + (i + 1))).ToDictionary(
            x => x.Identity,
            x => x.Id,
            StringComparer.Ordinal
        );

        // Identity-to-position lookup built once from the ordered, deduplicated population (A4: replaces a per-selection linear scan).
        Dictionary<string, int> positions = new(ordered.Length, StringComparer.Ordinal);

        for (int i = 0; i < ordered.Length; i++)
        {
            positions[ordered[i].Identity] = i;
        }

        ReviewItem[] sample = selectedSubjects.Select(
            s =>
            {
                if (!positions.TryGetValue(s.Identity, out int index))
                {
                    throw new ProductException("A rule selected review work outside its eligible population.");
                }

                var candidate = ordered[index];

                return CreateItem(
                    (s, candidate.Identity, candidate.Content, candidate.Item, candidate.ContentFingerprint),
                    index,
                    true
                );
            }
        ).ToArray();

        // Ordinary selected items keep context in their per-obligation bounded package.
        // Explicit expansion/handoff and exhaustive audit may also materialize supporting
        // source files for the caller's declared broader review scope.
        ReviewSource[] sources = includeSourceContents
            ? sourceContents.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(
                pair => new ReviewSource(pair.Key, pair.Value)
            ).ToArray()
            : [];

        string batchId = "B-" + batchNumber;

        ReviewBatch batch = new(
            batchId,
            run + "/" + batchId,
            rule.Id,
            rule.Version,
            "sample",
            reviewerClass,
            ordered.Length,
            sample.Length,
            questions,
            new ReviewEscalation(
                escalationCondition,
                "dotnet hygiene review expand " + run + "/" + batchId,
                escalatedReviewerClass
            ),
            sample,
            population,
            all,
            sources
        );

        var tickets = createTickets
            ? selectedSubjects.Select(
                s => new ReviewTicketAssociation(
                    batchId,
                    ids[s.Identity],
                    s.GateTicket ?? throw new ProductException("A selected review subject has no current gate ticket.")
                )
            ).ToArray()
            : [];

        return new(batch, tickets);
    }

    public ReviewBatch ExpandReview(string handle, int pageOffset = 0)
    {
        const int pageSize = 50;

        if (pageOffset < 0 || pageOffset % pageSize != 0)
        {
            throw new ProductException($"Expansion offset must be a nonnegative multiple of {pageSize}.");
        }

        RunSnapshot snapshot = Read(LatestPath, new RunSnapshot(0, "", [], 0));

        if (snapshot.SchemaVersion != 2
            || string.IsNullOrWhiteSpace(snapshot.RunId)
            || snapshot.ReviewBatches is null
            || snapshot.TargetPaths is null
            || string.IsNullOrWhiteSpace(snapshot.GateIdentity))
        {
            throw new ProductException("Review batch is unavailable; run check again.");
        }

        string batchId = handle;

        if (handle.Contains('/'))
        {
            string[] parts = handle.Split('/');

            if (parts.Length != 2 || parts[0] != snapshot.RunId)
            {
                throw new ProductException("Review batch handle does not refer to the latest available run.");
            }

            batchId = parts[1];
        }

        ReviewBatch stored = snapshot.ReviewBatches.SingleOrDefault(b => b.Id == batchId) ?? throw new ProductException(
            $"Review batch '{handle}' was not found in the latest run."
        );

        if (stored.RuleId.StartsWith("modernization.", StringComparison.Ordinal))
        {
            throw new ProductException(
                "Modernization packages remain bounded by the shared review budget. Apply the preferred syntax, add a justified source-owned suppression to retain it, or leave uncertain work outstanding; no durable local verdict is available."
            );
        }

        CheckResult fresh;
        string[] revalidationPaths = snapshot.ChangedScope ? [] : snapshot.InputPaths ?? snapshot.TargetPaths;
        string? freshGateIdentity = null;

        try
        {
            fresh = CheckCore(
                revalidationPaths,
                snapshot.ChangedScope && snapshot.BaseRef is null,
                true,
                false,
                false,
                baseRef: snapshot.BaseRef,
                reviewAll: snapshot.ReviewAll,
                gateIdentitySink: value => freshGateIdentity = value,
                expandRuleId: stored.RuleId,
                expandPageOffset: pageOffset,
                createReviewTickets: false
            );
        }
        catch (ProductException e)
        {
            throw new ProductException("Review population cannot be revalidated; rerun hygiene check. " + e.Message);
        }

        if (!StringComparer.Ordinal.Equals(snapshot.GateIdentity, freshGateIdentity))
        {
            throw new ProductException("Review gate changed; rerun hygiene check.");
        }

        ReviewBatch current = fresh.ReviewBatches.SingleOrDefault(b => b.RuleId == stored.RuleId) ?? throw new ProductException(
            "Review population changed; rerun hygiene check."
        );

        if (!StringComparer.Ordinal.Equals(stored.PopulationFingerprint, current.PopulationFingerprint))
        {
            throw new ProductException("Review population changed; rerun hygiene check.");
        }

        if (pageOffset > current.PopulationCount)
        {
            throw new ProductException(
                $"Expansion offset {pageOffset} exceeds the eligible population of {current.PopulationCount}."
            );
        }

        return stored with
        {
            Mode = "expanded",
            ReviewerClass = stored.Escalation.ReviewerClass,
            PopulationCount = current.PopulationCount,
            SampleCount = current.SampleCount,
            Items = current.Items,
            PopulationItems = current.PopulationItems,
            SourceContents = current.SourceContents,
            PageOffset = pageOffset,
            NextPageOffset = pageOffset + current.SampleCount < current.PopulationCount
                ? pageOffset + current.SampleCount
                : null
        };
    }

    public string CreateReviewHandoff(
        string handle,
        string? filePath = null,
        int pageOffset = 0
    )
    {
        ReviewBatch expanded = ExpandReview(handle, pageOffset);
        string[] sourceHandle = expanded.Handle.Split('/');
        string runId = sourceHandle[0];
        string runToken = runId.StartsWith("R-", StringComparison.Ordinal) ? runId[2..] : runId;
        string batchToken = expanded.Id.Replace("-", "", StringComparison.Ordinal);

        if (expanded.PageOffset > 0)
        {
            batchToken += "P" + expanded.PageOffset.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        string handoffId = "HR-" + Regex.Replace(runToken, "[^A-Za-z0-9]", "", RegexOptions.CultureInvariant).ToUpperInvariant() + "-" + Regex.Replace(
            batchToken,
            "[^A-Za-z0-9]",
            "",
            RegexOptions.CultureInvariant
        ).ToUpperInvariant();

        SemanticReviewRequest request = new(
            2,
            "semantic-review-request",
            handoffId,
            DateTimeOffset.UtcNow.ToString("O"),
            new ReviewRequestSource(runId, expanded.Handle),
            new ReviewRequestRule(expanded.RuleId, expanded.RuleVersion),
            "expanded",
            expanded.ReviewerClass,
            expanded.PopulationCount,
            expanded.Questions,
            expanded.Items,
            expanded.SourceContents ?? [],
            expanded.PageOffset,
            expanded.NextPageOffset
        );

        string destination = Path.GetFullPath(
            string.IsNullOrWhiteSpace(filePath)
                ? Path.Combine(root, ".hygiene", "reviews", handoffId, "request.json")
                : Path.IsPathRooted(filePath)
                    ? filePath
                    : Path.Combine(root, filePath)
        );

        WriteNewAtomic(destination, JsonSerializer.Serialize(request, json));
        return destination;
    }

    public ReviewAcceptance AcceptReview(
        string handle,
        string[] itemIds,
        bool acceptAll = false
    )
    {
        string? initialLatest = Snapshot(LatestPath);
        RunSnapshot snapshot = Read(LatestPath, new RunSnapshot(0, "", [], 0));

        if (snapshot.SchemaVersion != 2
            || string.IsNullOrWhiteSpace(snapshot.RunId)
            || snapshot.ReviewBatches is null
            || snapshot.TargetPaths is null
            || string.IsNullOrWhiteSpace(snapshot.GateIdentity))
        {
            throw new ProductException("Review batch is unavailable; run check again.");
        }

        string batchId = ResolveBatchId(handle, snapshot);

        ReviewBatch stored = snapshot.ReviewBatches.SingleOrDefault(b => b.Id == batchId) ?? throw new ProductException(
            $"Review batch '{handle}' was not found in the latest run."
        );

        if (stored.RuleId.StartsWith("modernization.", StringComparison.Ordinal))
        {
            throw new ProductException(
                "Modernization candidates require independent occurrence decisions; item-level review acceptance is not valid for this batch."
            );
        }

        if (acceptAll)
        {
            itemIds = stored.Items.Select(item => item.Id).ToArray();
        }

        if (itemIds.Length == 0 && !acceptAll)
        {
            throw new ArgumentException("Provide one or more sampled item IDs or use --all.");
        }

        if (itemIds.Distinct(StringComparer.Ordinal).Count() != itemIds.Length)
        {
            throw new ProductException("Review acceptance contains a duplicate item ID; rerun hygiene check.");
        }

        var storedItems = stored.Items.ToDictionary(item => item.Id, StringComparer.Ordinal);
        ReviewTicketAssociation[] tickets = snapshot.ReviewTickets ?? [];
        List<ReviewTicketAssociation> associations = new(itemIds.Length);

        foreach (string id in itemIds)
        {
            if (!storedItems.ContainsKey(id))
            {
                throw new ProductException(
                    $"Review item '{id}' was not in the current normal sample; rerun hygiene check."
                );
            }

            ReviewTicketAssociation association = tickets.SingleOrDefault(x => x.BatchId == batchId && x.ItemId == id)
                ?? throw new ProductException(
                    $"Review item '{id}' has no current sampling ticket; rerun hygiene check."
                );

            associations.Add(association);
        }

        string[] revalidationPaths = snapshot.ChangedScope ? [] : snapshot.InputPaths ?? snapshot.TargetPaths;
        CheckResult fresh;
        string? freshGateIdentity = null;
        List<ReviewTicketAssociation> freshTickets = new();

        try
        {
            fresh = CheckCore(
                revalidationPaths,
                snapshot.ChangedScope && snapshot.BaseRef is null,
                true,
                false,
                false,
                freshTickets,
                snapshot.BaseRef,
                snapshot.ReviewAll,
                value => freshGateIdentity = value
            );
        }
        catch (ProductException)
        {
            throw new ProductException("Review population cannot be revalidated; rerun hygiene check.");
        }

        if (!StringComparer.Ordinal.Equals(snapshot.GateIdentity, freshGateIdentity))
        {
            throw new ProductException("Review gate changed; rerun hygiene check.");
        }

        ReviewBatch current = fresh.ReviewBatches.SingleOrDefault(b => b.RuleId == stored.RuleId)
            ?? throw new ProductException("Review population changed; rerun hygiene check.");

        if (!StringComparer.Ordinal.Equals(stored.PopulationFingerprint, current.PopulationFingerprint))
        {
            throw new ProductException("Review population changed; rerun hygiene check.");
        }

        foreach (ReviewTicketAssociation association in associations)
        {
            if (!freshTickets.Contains(association))
            {
                throw new ProductException(
                    "A sampled review ticket is stale or no longer selected; rerun hygiene check."
                );
            }
        }

        if (associations.Count == 0)
        {
            return new(stored.Handle, stored.RuleId, []);
        }

        GateLocalReviewStore gateReviews = new(root, beforeAtomicReplace);

        foreach (ReviewTicketAssociation association in associations)
        {
            GateTicket ticket = association.GateTicket;

            if (ticket.RuleId != stored.RuleId
                || ticket.RuleVersion != stored.RuleVersion
                || !freshTickets.Contains(association)
                || !gateReviews.AcceptTicket(ticket))
            {
                throw new ProductException(
                    "A sampled review ticket is stale, incompatible, or already accepted; rerun hygiene check."
                );
            }
        }

        if (!StringComparer.Ordinal.Equals(Snapshot(LatestPath), initialLatest))
        {
            throw new ProductException("Latest review run changed concurrently; rerun hygiene check.");
        }

        gateReviews.Commit();
        return new(stored.Handle, stored.RuleId, itemIds);
    }

    public ModernizationDecisionResult RecordModernizationDecision(
        string handle,
        string occurrenceId,
        string verdict
    )
    {
        throw new ProductException(
            "Modernization verdicts are no longer durable acceptance. Apply the preferred idiomatic change, add a justified source-local suppression to retain legacy syntax, or leave uncertain work outstanding."
        );
    }

    private static string ResolveBatchId(string handle, RunSnapshot snapshot)
    {
        if (!handle.Contains('/'))
        {
            return handle;
        }

        string[] parts = handle.Split('/');

        if (parts.Length != 2 || parts[0] != snapshot.RunId)
        {
            throw new ProductException("Review batch handle does not refer to the latest available run.");
        }

        return parts[1];
    }

    private void WriteNewAtomic(string path, string content)
    {
        string directory = Path.GetDirectoryName(path)!;

        Directory.CreateDirectory(directory);

        if (File.Exists(path))
        {
            throw new ProductException(
                $"Review handoff destination already exists: '{path}'. Choose a new --file path or remove the existing request explicitly."
            );
        }

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
                writer.Flush();
                stream.Flush(true);
            }

            beforeAtomicReplace?.Invoke();

            try
            {
                File.Move(temp, path, false);
            }
            catch (IOException) when (File.Exists(path))
            {
                throw new ProductException(
                    $"Review handoff destination already exists: '{path}'. Choose a new --file path or remove the existing request explicitly."
                );
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    /// <inheritdoc/>
    internal static bool IsControl(StatementSyntax s) =>
        s is IfStatementSyntax
            or SwitchStatementSyntax
            or ForStatementSyntax
            or ForEachStatementSyntax
            or ForEachVariableStatementSyntax
            or WhileStatementSyntax
            or DoStatementSyntax
            or TryStatementSyntax
            or UsingStatementSyntax
            or LockStatementSyntax;

    private static bool Same(IgnoreDecision d, Finding f) =>
        d.RuleId == f.RuleId
            && d.RuleVersion == f.RuleVersion
            && d.Path == f.Path
            && d.Anchor == f.Anchor
            && d.Fingerprint == f.Fingerprint
            && d.Discriminator == f.Discriminator;

    /// <inheritdoc/>
    internal static string NextDiscriminator(
        Dictionary<string, int> counts,
        Rule rule,
        string anchor,
        string evidence
    )
    {
        string key = rule.Id + "\0" + anchor + "\0" + evidence;

        counts.TryGetValue(key, out int occurrence);
        counts[key] = occurrence + 1;
        return "occurrence:" + occurrence;
    }

    /// <inheritdoc/>
    internal static void SourceTextLines(string s, Action<string, int, int> action)
    {
        int start = 0, number = 1;

        for (int i = 0; i <= s.Length; i++)
        {
            if (i < s.Length && s[i] is not ('\r' or '\n'))
            {
                continue;
            }

            action(s[start..i], number++, start);

            if (i == s.Length)
            {
                break;
            }

            if (s[i] == '\r'
                && i + 1 < s.Length
                && s[i + 1] == '\n')
            {
                i++;
            }

            start = i + 1;
        }
    }

    /// <inheritdoc/>
    internal static Finding Make(
        Rule r,
        string path,
        SyntaxTree tree,
        int offset,
        string? symbol,
        string msg,
        string suggestion,
        string observation,
        string constraint,
        string anchor,
        string evidence,
        string? discriminator = null
    )
    {
        var pos = tree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(offset, 0)).StartLinePosition;
        string fp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(evidence)));

        return new Finding(
            "",
            "",
            r.Id,
            r.Version,
            r.Classification,
            path,
            pos.Line + 1,
            pos.Character + 1,
            symbol,
            msg,
            suggestion,
            observation,
            msg,
            constraint,
            anchor,
            fp,
            discriminator
        );
    }

    public Finding Explain(string handle)
    {
        RunSnapshot snapshot = Read(LatestPath, new RunSnapshot(0, "", [], 0));

        if (snapshot.SchemaVersion != 2
            || string.IsNullOrWhiteSpace(snapshot.RunId)
            || snapshot.Findings is null
            || snapshot.IgnoredCount < 0
            || snapshot.Findings.Any(
                f => f is null
                    || string.IsNullOrEmpty(f.Id)
                    || string.IsNullOrEmpty(f.RuleId)
            )
            || snapshot.Findings.Select(f => f.Id).Distinct(StringComparer.Ordinal).Count() != snapshot.Findings.Length)
        {
            throw new ProductException("Latest run state is unavailable or malformed; run check again.");
        }

        string id = handle;

        if (handle.Contains('/'))
        {
            string[] parts = handle.Split('/');

            if (parts.Length != 2 || parts[0] != snapshot.RunId)
            {
                throw new ProductException("Finding handle does not refer to the latest available run.");
            }

            id = parts[1];
        }

        return snapshot.Findings.SingleOrDefault(f => f.Id == id) ?? throw new ProductException(
            $"Finding '{handle}' was not found in the latest run."
        );
    }

    public IgnoreDecision Ignore(string handle, string reason)
    {
        Finding reference = Explain(handle);

        if (!Rules.Single(r => r.Id == reference.RuleId).Configurable)
        {
            throw new ProductException($"Mandatory profile finding '{reference.RuleId}' cannot be ignored.");
        }

        CheckResult fresh = CheckCore([reference.Path], false, false, true, false);

        Finding? current = fresh.Findings.FirstOrDefault(
            f => Same(
                new IgnoreDecision(
                    "",
                    reference.RuleId,
                    reference.RuleVersion,
                    reference.Path,
                    reference.Anchor,
                    reference.Fingerprint,
                    "",
                    default,
                    reference.Discriminator
                ),
                f
            )
        );

        if (current is null)
        {
            throw new ProductException("Finding is stale; run check again before ignoring it.");
        }

        string? original = Snapshot(DecisionsPath);
        DecisionFile file = ReadDecisions();

        IgnoreDecision decision = new(
            "I-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)),
            current.RuleId,
            current.RuleVersion,
            current.Path,
            current.Anchor,
            current.Fingerprint,
            reason,
            DateTimeOffset.UtcNow,
            current.Discriminator
        );

        WriteAtomic(
            DecisionsPath,
            JsonSerializer.Serialize(new DecisionFile(1, file.Decisions.Append(decision).ToArray()), json),
            original,
            true
        );

        return decision;
    }

    public void Unignore(string id)
    {
        string? original = Snapshot(DecisionsPath);
        DecisionFile file = ReadDecisions();
        IgnoreDecision[] next = file.Decisions.Where(d => d.Id != id).ToArray();

        if (next.Length == file.Decisions.Length)
        {
            throw new ProductException($"Ignore decision '{id}' was not found.");
        }

        WriteAtomic(DecisionsPath, JsonSerializer.Serialize(new DecisionFile(1, next), json), original, true);
    }

    public IReadOnlyList<IgnoreView> ListIgnores(string[] paths)
    {
        DecisionFile file = ReadDecisions();

        var filters = paths.Select(
            p =>
            {
                string full = Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(root, p));

                if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    && full != root)
                {
                    throw new ProductException("Ignore filter is outside the repository.");
                }

                return (Path: Path.GetRelativePath(root, full).Replace('\\', '/').TrimEnd('/'), Directory: Directory.Exists(
                    full
                ));
            }
        ).ToArray();

        var scoped = filters.Length == 0
            ? file.Decisions
            : file.Decisions.Where(
                d => filters.Any(
                    f => d.Path == f.Path
                        || (f.Directory && d.Path.StartsWith(f.Path + "/", StringComparison.Ordinal))
                )
            );

        return scoped.Select(
            d =>
            {
                bool active = false;

                try
                {
                    active = CheckCore([d.Path], false, false, true, false).Findings.Any(f => Same(d, f));
                }
                catch (ProductException)
                {
                }

                return new IgnoreView(d.Id, d.RuleId, d.Path, active ? "active" : "stale", d.Reason);
            }
        ).ToArray();
    }
}
