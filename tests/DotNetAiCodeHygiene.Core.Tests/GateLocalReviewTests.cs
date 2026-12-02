using System.Text.Json;

namespace DotNetAiCodeHygiene.Core.Tests;

[Category("Unit")]
public sealed class GateLocalReviewTests
{
    [Test]
    public async Task InvalidGateReviewStateFailsWithoutReplacingIt()
    {
        string repository = Path.Combine(Path.GetTempPath(), "hygiene-gate-invalid-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repository, ".hygiene", ".state"));

        try
        {
            string path = Path.Combine(repository, ".hygiene", ".state", "gate-reviews.json");

            await File.WriteAllTextAsync(path, "{broken");

            bool rejected = false;

            try
            {
                _ = new GateLocalReviewStore(repository);
            }
            catch (ProductException)
            {
                rejected = true;
            }

            await Assert.That(rejected).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo("{broken");
        }
        finally
        {
            RemoveFixture(repository);
        }
    }

    [Test]
    public async Task AcceptedObservationWriteIsAtomicAndRejectsConcurrentStateChanges()
    {
        string repository = Path.Combine(Path.GetTempPath(), "hygiene-gate-atomic-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repository);

        try
        {
            ReviewSubject subject = new(
                "project\0Api.cs\0T:Api",
                "summary",
                new ReviewItem("", "Api.cs", 1, 1, "Api", "Summary", "Api")
            );

            Rule rule = new(
                DocumentationSummaryQualityReviewRuleModule.RuleId,
                7,
                "review-batch",
                "review-batch",
                "",
                true
            );

            GateTicket ticket = new GateLocalReviewStore(repository).Select(
                "gate",
                rule,
                [subject],
                new HashSet<string>(),
                "all"
            ).Single().GateTicket!;

            GateLocalReviewStore interrupted = new(
                repository,
                () => throw new IOException("injected before replacement")
            );

            await Assert.That(interrupted.AcceptTicket(ticket)).IsTrue();

            bool failed = false;

            try
            {
                interrupted.Commit();
            }
            catch (IOException)
            {
                failed = true;
            }

            await Assert.That(failed).IsTrue();

            string statePath = Path.Combine(repository, ".hygiene", ".state", "gate-reviews.json");

            await Assert.That(File.Exists(statePath)).IsFalse();

            GateLocalReviewStore winner = new(repository);
            GateLocalReviewStore concurrent = new(repository);

            await Assert.That(winner.AcceptTicket(ticket)).IsTrue();
            winner.Commit();

            bool conflict = false;

            try
            {
                concurrent.Commit();
            }
            catch (ProductException)
            {
                conflict = true;
            }

            await Assert.That(conflict).IsTrue();

            using JsonDocument saved = JsonDocument.Parse(await File.ReadAllTextAsync(statePath));

            await Assert.That(saved.RootElement.GetProperty("observations").GetArrayLength()).IsEqualTo(1);
        }
        finally
        {
            RemoveFixture(repository);
        }
    }

    [Test]
    public async Task ExhaustiveReviewMaterializationPagesEverySubjectOnceInPopulationOrder()
    {
        // Small deterministic population: 41 subjects, of which three are recorded up front (non-prefix identities),
        // so the remaining 38 pending subjects are paged as 20 and 18. The 50,000-boundary
        // scale check lives in ExhaustiveAuditStressTests and is run only by explicit request.
        const int populationSize = 41;

        ReviewSubject[] subjects = Enumerable.Range(0, populationSize).Select(
            index => new ReviewSubject(
                "project\0Api.cs\0T:Api" + index,
                "content-" + index,
                new ReviewItem("", "Api.cs", index + 1, 1, "Api" + index, "Summary", "Api")
            )
        ).ToArray();

        Rule rule = new(DocumentationSummaryQualityReviewRuleModule.RuleId, 7, "review-batch", "review-batch", "", true);

        ReviewBatchMaterialization materialized = HygieneEngine.BuildReviewBatch(
            "A-SYNTHETIC",
            rule,
            1,
            subjects,
            subjects,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["Api.cs"] = "public sealed class Api { }" },
            [new ReviewQuestion("Q1", "Inspect the contract.")],
            "No automatic escalation.",
            "frontier",
            "implementer",
            createTickets: false
        );

        await Assert.That(materialized.Batch.PopulationCount).IsEqualTo(populationSize);
        await Assert.That(materialized.Batch.SampleCount).IsEqualTo(populationSize);
        await Assert.That(materialized.Tickets.Count).IsEqualTo(0);

        string[] expectedIds = Enumerable.Range(1, populationSize).Select(n => "RI-" + n).ToArray();

        await Assert.That(materialized.Batch.Items.Select(item => item.Id).SequenceEqual(expectedIds)).IsTrue();

        AuditSemanticObligation[] obligations = materialized.Batch.Items.Select(
            item => new AuditSemanticObligation(
                rule.Id + "/" + item.Id,
                rule.Id,
                rule.Version,
                item.Id,
                [],
                item,
                item.Path
            )
        ).ToArray();

        // Recorded identities are not a prefix of the population; they must be omitted wherever they sit.
        HashSet<string> recorded = new(StringComparer.Ordinal) {
            obligations[5].ObligationId,
            obligations[17].ObligationId,
            obligations[40].ObligationId
        };

        var expectedPending = obligations.Where(o => !recorded.Contains(o.ObligationId)).Select(o => o.ObligationId).ToArray();

        List<int> pageSizes = new();
        List<string> visited = new();

        while (true)
        {
            IReadOnlyList<AuditSemanticObligation> page = ReadOnlyAuditEngine.SelectNextObligations(
                obligations,
                recorded
            );

            if (page.Count == 0)
            {
                break;
            }

            pageSizes.Add(page.Count);

            foreach (AuditSemanticObligation obligation in page)
            {
                visited.Add(obligation.ObligationId);
                recorded.Add(obligation.ObligationId);
            }
        }

        await Assert.That(pageSizes.SequenceEqual(new[] { 20, 18 })).IsTrue();
        await Assert.That(visited.SequenceEqual(expectedPending)).IsTrue();
        await Assert.That(visited.Distinct(StringComparer.Ordinal).Count()).IsEqualTo(expectedPending.Length);
        await Assert.That(recorded.Count).IsEqualTo(populationSize);
        await Assert.That(ReadOnlyAuditEngine.SelectNextObligations(obligations, recorded).Count).IsEqualTo(0);
    }

    [Test]
    public async Task ReviewBatchSelectionKeepsPopulationNumberingAndRejectsOutsideIdentities()
    {
        const int populationSize = 41;

        ReviewSubject[] subjects = Enumerable.Range(0, populationSize).Select(
            index => new ReviewSubject(
                "project\0Api.cs\0T:Api" + index,
                "content-" + index,
                new ReviewItem("", "Api.cs", index + 1, 1, "Api" + index, "Summary", "Api")
            )
        ).ToArray();

        Rule rule = new(DocumentationSummaryQualityReviewRuleModule.RuleId, 7, "review-batch", "review-batch", "", true);

        Dictionary<string, string> sources = new(StringComparer.Ordinal)
        {
            ["Api.cs"] = "public sealed class Api { }"
        };

        var questions = new[] { new ReviewQuestion("Q1", "Inspect the contract.") };

        // Selection order deliberately differs from population order; identities keep population numbering.
        ReviewSubject[] selected = [subjects[39], subjects[0], subjects[25]];

        ReviewBatchMaterialization materialized = HygieneEngine.BuildReviewBatch(
            "A-SYNTHETIC",
            rule,
            1,
            subjects,
            selected,
            sources,
            questions,
            "No automatic escalation.",
            "frontier",
            "implementer",
            createTickets: false
        );

        await Assert.That(
            materialized.Batch.Items.Select(item => item.Id).SequenceEqual(new[] { "RI-40", "RI-1", "RI-26" })
        ).IsTrue();

        await Assert.That(materialized.Batch.PopulationItems!.Count).IsEqualTo(populationSize);

        await Assert.That(
            materialized.Batch.PopulationItems!.Select(item => item.Id).SequenceEqual(
                Enumerable.Range(1, populationSize).Select(n => "RI-" + n)
            )
        ).IsTrue();

        // A selected subject outside the eligible population is rejected, not silently mapped.
        ReviewSubject outside = new(
            "project\0Api.cs\0T:Missing",
            "content-missing",
            new ReviewItem("", "Api.cs", 1, 1, "Missing", "Summary", "Api")
        );

        await Assert.That(
            () => HygieneEngine.BuildReviewBatch(
                "A-SYNTHETIC",
                rule,
                1,
                subjects,
                [outside],
                sources,
                questions,
                "No automatic escalation.",
                "frontier",
                "implementer",
                createTickets: false
            )
        ).Throws<ProductException>();
    }

    [Test]
    public async Task AuditDeterministicCoverageSeparatesFindingsApproximationAndDisabledZeroPopulation()
    {
        Rule configurable = new("sample.deterministic", 1, "finding", "finding", "fixture rule", true);

        AuditRuleFact withFindings = ReadOnlyAuditEngine.CreateRuleFact(
            configurable,
            enabled: true,
            supportedSourceDocuments: 3,
            projects: 2,
            deterministicFindings: 2
        );

        AuditRuleFact withoutFindings = ReadOnlyAuditEngine.CreateRuleFact(
            configurable,
            enabled: true,
            supportedSourceDocuments: 3,
            projects: 2,
            deterministicFindings: 0
        );

        AuditRuleFact zeroPopulation = ReadOnlyAuditEngine.CreateRuleFact(
            configurable,
            enabled: true,
            supportedSourceDocuments: 0,
            projects: 0,
            deterministicFindings: 0
        );

        AuditRuleFact disabled = ReadOnlyAuditEngine.CreateRuleFact(
            configurable,
            enabled: false,
            supportedSourceDocuments: 3,
            projects: 2,
            deterministicFindings: 0
        );

        AuditRuleFact mandatory = ReadOnlyAuditEngine.CreateRuleFact(
            new Rule("sample.mandatory", 1, "finding", "finding", "fixture mandatory rule", false),
            enabled: true,
            supportedSourceDocuments: 3,
            projects: 2,
            deterministicFindings: 1
        );

        AuditRuleFact projectScoped = ReadOnlyAuditEngine.CreateRuleFact(
            new Rule("profile.sample", 1, "finding", "finding", "fixture project rule", false),
            enabled: true,
            supportedSourceDocuments: 9,
            projects: 2,
            deterministicFindings: 0
        );

        await Assert.That(withFindings.EvaluationKind).IsEqualTo("deterministic-evaluation");
        await Assert.That(withFindings.ApproximateApplicableCount).IsEqualTo(3);
        await Assert.That(withFindings.MeasuredEvaluations).IsNull();
        await Assert.That(withFindings.Eligible).IsNull();
        await Assert.That(withFindings.DeterministicFindings).IsEqualTo(2);
        await Assert.That(withoutFindings.DeterministicFindings).IsEqualTo(0);
        await Assert.That(zeroPopulation.ApproximateApplicableCount).IsEqualTo(0);
        await Assert.That(zeroPopulation.DeterministicFindings).IsEqualTo(0);
        await Assert.That(disabled.Enabled).IsFalse();
        await Assert.That(disabled.Participation).IsEqualTo("disabled");
        await Assert.That(disabled.ApproximateApplicableCount).IsNull();
        await Assert.That(disabled.DeterministicFindings).IsNull();
        await Assert.That(mandatory.Enabled).IsTrue();
        await Assert.That(mandatory.Participation).IsEqualTo("mandatory");
        await Assert.That(projectScoped.CheckUnit).IsEqualTo("supported SDK projects");
        await Assert.That(projectScoped.ApproximateApplicableCount).IsEqualTo(2);
        await Assert.That(projectScoped.Participation).IsEqualTo("mandatory");
    }

    private static void RemoveFixture(string repository)
    {
        if (!Directory.Exists(repository))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(repository, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(repository, true);
    }
}
