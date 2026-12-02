namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Base-gate, changed-merge-base and exhaustive-population workflows on real files with independently scripted repository
/// facts (<see cref="ScriptedRepository"/>) and controlled SDK evaluation. Base selection, changed-line attribution, stale
/// identity and population rules are the product's; the Git facts they consume are declared here from each scenario's
/// own history. Real Git semantics are verified by <c>GitInteropTests</c>.
/// </summary>
[Category("Unit")]
public sealed class GateScriptedTests
{
    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>";

    [Test]
    public async Task ChangedMergeBaseRejectsOldExpansionHandoffAndAcceptanceWithSamePopulation()
    {
        string repository = ControlledDependencies.CreateRepository("hygiene-gate-base-stale");

        try
        {
            string sourcePath = Path.Combine(repository, "src", "Api.cs");

            ScriptedRepository git = await InitializeReviewRepository(
                repository,
                sourcePath,
                "/// <summary>Describes a stable API.</summary>\npublic class Api { public int Run() => 1; }"
            );

            // main advances without changing C#; the feature branch then changes Api.cs from that main commit.
            await File.WriteAllTextAsync(Path.Combine(repository, "README.md"), "second commit changes docs only");
            git.Checkpoint("c2");
            git.Related("main");
            git.OnBranch("feature");

            await File.WriteAllTextAsync(
                sourcePath,
                "/// <summary>Describes a stable API.</summary>\npublic class Api { public int Run() => 2; }"
            );

            git.Checkpoint("c3");
            git.ChangedSince("main", "src/Api.cs").Hunk("main", "src/Api.cs", new ChangedHunk(2, 1));

            HygieneEngine engine = new(repository, null, null, ControlledDependencies.Scripted(git));
            CheckResult checkedRun = engine.Check([], false, baseRef: "main");

            ReviewBatch batch = checkedRun.ReviewBatches.Single(
                item => item.RuleId == DocumentationSummaryQualityReviewRuleModule.RuleId
            );

            await Assert.That(batch.SampleCount).IsEqualTo(1);

            string itemId = batch.Items.Single().Id;

            // main moves back to the initial commit: the merge base changes, and every review identity from the first run is stale.
            git.Reference("main", "c1");
            git.ChangedSince("main", "README.md", "src/Api.cs").Hunk("main", "src/Api.cs", new ChangedHunk(2, 1));

            CheckResult changedBase = engine.Check([], false, publishLatest: false, baseRef: "main");
            ReviewBatch samePopulation = changedBase.ReviewBatches.Single(item => item.RuleId == batch.RuleId);

            await Assert.That(samePopulation.PopulationFingerprint).IsEqualTo(batch.PopulationFingerprint);

            bool expandRejected = false;

            try
            {
                _ = engine.ExpandReview(batch.Handle);
            }
            catch (ProductException)
            {
                expandRejected = true;
            }

            await Assert.That(expandRejected).IsTrue();

            string handoffPath = Path.Combine(repository, "stale-handoff.json");
            bool handoffRejected = false;

            try
            {
                _ = engine.CreateReviewHandoff(batch.Handle, handoffPath);
            }
            catch (ProductException)
            {
                handoffRejected = true;
            }

            await Assert.That(handoffRejected).IsTrue();
            await Assert.That(File.Exists(handoffPath)).IsFalse();

            bool acceptanceRejected = false;

            try
            {
                _ = engine.AcceptReview(batch.Handle, [itemId]);
            }
            catch (ProductException)
            {
                acceptanceRejected = true;
            }

            await Assert.That(acceptanceRejected).IsTrue();
        }
        finally
        {
            RemoveFixture(repository);
        }
    }

    [Test]
    public async Task BaseGateAdmitsCurrentSourceChangesAndPersistsAcceptanceAcrossRestart()
    {
        string repository = ControlledDependencies.CreateRepository("hygiene-gate-base");

        try
        {
            string sourcePath = Path.Combine(repository, "Api.cs");
            string source = "/// <summary>Provides useful behavior for API 0.</summary>\npublic sealed class Api0\n{\n    public int Value => 0;\n}";

            string unrelated = string.Join(
                "\n",
                Enumerable.Range(1, 7).Select(
                    i => $"/// <summary>Provides useful behavior for API {i}.</summary>\npublic sealed class Api{i} {{ public int Value => {i}; }}"
                )
            );

            await File.WriteAllTextAsync(Path.Combine(repository, "Other.cs"), unrelated);

            ScriptedRepository git = await InitializeReviewRepository(repository, sourcePath, source);
            string baseCommit = git.Head;

            git.Reference(baseCommit, baseCommit).Related(baseCommit);

            string changed = source.Replace(
                "Provides useful behavior for API 0",
                "Provides updated useful behavior for API 0",
                StringComparison.Ordinal
            )
                .Replace(
                    "Value => 0",
                    "Value => 42",
                    StringComparison.Ordinal
                );

            await File.WriteAllTextAsync(sourcePath, changed);
            git.Checkpoint("c2");
            git.ChangedSince(baseCommit, "Api.cs").Hunk(baseCommit, "Api.cs", LineHunks(source, changed));

            HygieneEngine engine = new(repository, null, null, ControlledDependencies.Scripted(git));
            CheckResult bare = engine.Check([], false);

            await Assert.That(bare.ReviewBatches.All(x => x.SampleCount == 0)).IsTrue();

            ReviewBatch fullReview = engine.Check([], false, reviewAll: true).ReviewBatches.Single(
                x => x.RuleId == DocumentationSummaryQualityReviewRuleModule.RuleId
            );

            await Assert.That(fullReview.PopulationItems!.Any(item => item.Path == "Other.cs")).IsTrue();
            await Assert.That(fullReview.SampleCount).IsLessThanOrEqualTo(10);

            CheckResult pr = engine.Check([], false, baseRef: baseCommit);

            ReviewBatch quality = pr.ReviewBatches.Single(
                x => x.RuleId == DocumentationSummaryQualityReviewRuleModule.RuleId
            );

            await Assert.That(quality.PopulationCount).IsEqualTo(1);
            await Assert.That(quality.SampleCount).IsEqualTo(1);
            await Assert.That(quality.Items.Any(item => item.Symbol == "Api0")).IsTrue();
            await Assert.That(quality.PopulationItems!.Any(item => item.Symbol == quality.Items.Single().Symbol)).IsTrue();

            CheckResult repeated = new HygieneEngine(repository, null, null, ControlledDependencies.Scripted(git)).Check(
                [],
                false,
                baseRef: baseCommit
            );

            ReviewBatch repeatedQuality = repeated.ReviewBatches.Single(x => x.RuleId == quality.RuleId);

            await Assert.That(repeatedQuality.Items.Select(x => x.Id).ToArray()).IsEquivalentTo(
                quality.Items.Select(x => x.Id).ToArray()
            );

            string acceptedId = repeatedQuality.Items.Single().Id;

            ReviewAcceptance accepted = new HygieneEngine(repository, null, null, ControlledDependencies.Scripted(git)).AcceptReview(
                repeatedQuality.Handle,
                [acceptedId]
            );

            await Assert.That(accepted.AcceptedCount).IsEqualTo(1);

            CheckResult afterRestart = new HygieneEngine(repository, null, null, ControlledDependencies.Scripted(git)).Check(
                [],
                false,
                baseRef: baseCommit
            );

            await Assert.That(afterRestart.ReviewBatches.Single(x => x.RuleId == quality.RuleId).SampleCount).IsEqualTo(
                0
            );

            await Assert.That(File.Exists(Path.Combine(repository, ".hygiene", ".state", "gate-reviews.json"))).IsTrue();

            // A documentation-only worktree change against the current checkpoint admits no general review sample.
            string docsBase = git.Head;

            git.Reference(docsBase, docsBase).Related(docsBase);
            await File.WriteAllTextAsync(Path.Combine(repository, "README.md"), "documentation-only change");
            git.AddUntracked("README.md");

            CheckResult docsOnly = new HygieneEngine(repository, null, null, ControlledDependencies.Scripted(git)).Check(
                [],
                false,
                baseRef: docsBase
            );

            await Assert.That(docsOnly.ReviewBatches.All(x => x.SampleCount == 0)).IsTrue();
        }
        finally
        {
            RemoveFixture(repository);
        }
    }

    [Test]
    public async Task ExhaustiveAuditBypassesNormalSampleAndAcceptedObservationWithoutPublishingNormalState()
    {
        string repository = ControlledDependencies.CreateRepository("hygiene-audit-population");

        try
        {
            string sourcePath = Path.Combine(repository, "Api.cs");

            string source = string.Join(
                "\n",
                Enumerable.Range(0, 8).Select(
                    i => $"/// <summary>Provides a stable caller-facing purpose for API {i}.</summary>\npublic sealed class Api{i} {{ // rationale for API {i}\n    public int Value => {i};\n}}"
                )
            );

            ScriptedRepository git = await InitializeReviewRepository(repository, sourcePath, source);
            string sourceBase = git.Head;

            git.Reference(sourceBase, sourceBase).Related(sourceBase);

            string changed = source.Replace("Provides a stable", "Provides an updated", StringComparison.Ordinal)
                .Replace(
                    "Value => 0",
                    "Value => 42",
                    StringComparison.Ordinal
                );

            await File.WriteAllTextAsync(sourcePath, changed);
            git.Checkpoint("c2");
            git.ChangedSince(sourceBase, "Api.cs").Hunk(sourceBase, "Api.cs", LineHunks(source, changed));

            HygieneEngine engine = new(repository, null, null, ControlledDependencies.Scripted(git));
            ReviewBatch[] normal = engine.Check([], false, baseRef: sourceBase).ReviewBatches.ToArray();

            await Assert.That(
                normal.Single(batch => batch.RuleId == DocumentationSummaryQualityReviewRuleModule.RuleId).PopulationCount
            ).IsEqualTo(
                8
            );

            await Assert.That(normal.Sum(batch => batch.SampleCount)).IsLessThanOrEqualTo(10);

            ReviewBatch acceptedBatch = normal.First(batch => batch.SampleCount > 0);
            string acceptedItemId = acceptedBatch.Items[0].Id;

            _ = engine.AcceptReview(acceptedBatch.Handle, [acceptedItemId]);

            string latestPath = Path.Combine(repository, ".hygiene", ".state", "latest-run.json");
            string gatePath = Path.Combine(repository, ".hygiene", ".state", "gate-reviews.json");
            byte[] latestBefore = await File.ReadAllBytesAsync(latestPath);
            byte[] gateBefore = await File.ReadAllBytesAsync(gatePath);
            byte[] sourceBefore = await File.ReadAllBytesAsync(sourcePath);

            (CheckResult audit, _, _) = engine.CheckExhaustiveAuditSnapshot();

            ReviewBatch auditQuality = audit.ReviewBatches.Single(
                batch => batch.RuleId == DocumentationSummaryQualityReviewRuleModule.RuleId
            );

            await Assert.That(auditQuality.PopulationCount).IsEqualTo(8);
            await Assert.That(auditQuality.SampleCount).IsEqualTo(8);

            await Assert.That(auditQuality.Items.Count(item => item.Symbol.StartsWith("Api", StringComparison.Ordinal))).IsEqualTo(
                8
            );

            await Assert.That(
                audit.ReviewBatches.Single(batch => batch.RuleId == TestAssertionEffectivenessReviewRuleModule.RuleId).PopulationCount
            ).IsEqualTo(
                0
            );

            await Assert.That(audit.ReviewBatches.Count).IsEqualTo(26);
            await Assert.That((await File.ReadAllBytesAsync(latestPath)).AsSpan().SequenceEqual(latestBefore)).IsTrue();
            await Assert.That((await File.ReadAllBytesAsync(gatePath)).AsSpan().SequenceEqual(gateBefore)).IsTrue();
            await Assert.That((await File.ReadAllBytesAsync(sourcePath)).AsSpan().SequenceEqual(sourceBefore)).IsTrue();
        }
        finally
        {
            RemoveFixture(repository);
        }
    }

    [Test]
    public async Task ExhaustivePopulationIncludesMultipleProjectsAndExcludesGeneratedSubjects()
    {
        string repository = ControlledDependencies.CreateRepository("hygiene-audit-project-population");

        try
        {
            string primarySource = Path.Combine(repository, "Api.cs");

            ScriptedRepository git = await InitializeReviewRepository(
                repository,
                primarySource,
                "/// <summary>Provides the primary public contract.</summary>\npublic sealed class PrimaryApi { public int Value => 1; }"
            );

            string secondProject = Path.Combine(repository, "Other");

            Directory.CreateDirectory(secondProject);
            await File.WriteAllTextAsync(Path.Combine(secondProject, "Other.csproj"), Project);

            await File.WriteAllTextAsync(
                Path.Combine(secondProject, "Other.cs"),
                "/// <summary>Provides a second project contract.</summary>\npublic sealed class OtherApi { public int Value => 2; }"
            );

            await File.WriteAllTextAsync(
                Path.Combine(secondProject, "Auto.g.cs"),
                "// <auto-generated/>\npublic sealed class GeneratedApi { }"
            );

            (CheckResult audit, int sourceDocuments, int projects) = new HygieneEngine(
                repository,
                null,
                null,
                ControlledDependencies.Scripted(git)
            ).CheckExhaustiveAuditSnapshot();

            ReviewItem[] allSubjects = audit.ReviewBatches.SelectMany(batch => batch.PopulationItems ?? batch.Items).ToArray();

            bool independentRubrics = audit.ReviewBatches
                .SelectMany(
                    batch => (batch.PopulationItems ?? batch.Items).Select(
                        item => (batch.RuleId, item.Path, item.Symbol)
                    )
                )
                .GroupBy(
                    subject => subject.Path + "\0" + subject.Symbol,
                    StringComparer.Ordinal
                )
                .Any(
                    group => group.Select(subject => subject.RuleId).Distinct(StringComparer.Ordinal).Count() > 1
                );

            await Assert.That(projects).IsEqualTo(2);
            await Assert.That(sourceDocuments).IsEqualTo(2);
            await Assert.That(allSubjects.Any(item => item.Path.EndsWith("Other.cs", StringComparison.Ordinal))).IsTrue();
            await Assert.That(allSubjects.Any(item => item.Symbol.Contains("GeneratedApi", StringComparison.Ordinal))).IsFalse();
            await Assert.That(independentRubrics).IsTrue();
        }
        finally
        {
            RemoveFixture(repository);
        }
    }

    /// <summary>
    /// A committed review fixture: the project file and the source, a bootstrapped profile, and one checkpoint. The profile is
    /// bootstrapped with the controlled SDK evaluation for the repository's own project, so the checkpoint is what the scripted
    /// repository reports as HEAD.
    /// </summary>
    private static async Task<ScriptedRepository> InitializeReviewRepository(
        string repository,
        string sourcePath,
        string source
    )
    {
        Directory.CreateDirectory(Path.GetDirectoryName(sourcePath)!);
        await File.WriteAllTextAsync(Path.Combine(repository, "Fixture.csproj"), Project);
        await File.WriteAllTextAsync(sourcePath, source);

        ScriptedRepository git = ScriptedRepository.Committed(repository);

        _ = new ProfileManager(repository, null, ControlledDependencies.Bootstrapped().EffectiveFor(repository)).Bootstrap();
        git.Checkpoint("c1");
        return git;
    }

    /// <summary>The changed lines of a rewrite that keeps the line count: one unified-zero hunk per line whose text differs.</summary>
    private static ChangedHunk[] LineHunks(string before, string after)
    {
        string[] original = before.Split('\n');
        string[] changed = after.Split('\n');

        return Enumerable.Range(0, changed.Length)
            .Where(
                index => index >= original.Length || original[index] != changed[index]
            )
            .Select(
                index => new ChangedHunk(index + 1, 1)
            )
            .ToArray();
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
