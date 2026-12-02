namespace DotNetAiCodeHygiene.Core.Tests;

// Explicit scale verification (M0035 A4). These cases never run in ordinary, aggregate or release validation.
// Run only by name: eng/hygiene/validate.ps1 -Project Core -Class ExhaustiveAuditStressTests
[Explicit]
[Category("Stress")]
public sealed class ExhaustiveAuditStressTests
{
    [Test]
    public async Task ExhaustiveReviewMaterializationKeepsMoreThanFiftyThousandObligations()
    {
        const int populationSize = 50_001;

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
        await Assert.That(materialized.Batch.Items.Count).IsEqualTo(populationSize);
        await Assert.That(materialized.Tickets.Count).IsEqualTo(0);
        await Assert.That(materialized.Batch.Items[populationSize - 1].Id).IsEqualTo("RI-" + populationSize);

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

        HashSet<string> recorded = new(StringComparer.Ordinal);
        int workOrders = 0;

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

            if (page.Count > ReadOnlyAuditEngine.WorkBatchSize)
            {
                throw new InvalidOperationException("Synthetic audit work exceeded its batch bound.");
            }

            foreach (AuditSemanticObligation obligation in page)
            {
                if (!recorded.Add(obligation.ObligationId))
                {
                    throw new InvalidOperationException("Synthetic audit work duplicated an obligation.");
                }
            }

            workOrders++;
        }

        await Assert.That(recorded.Count).IsEqualTo(populationSize);

        await Assert.That(workOrders).IsEqualTo(
            (populationSize + ReadOnlyAuditEngine.WorkBatchSize - 1) / ReadOnlyAuditEngine.WorkBatchSize
        );
    }
}
