using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace DotNetAiCodeHygiene.Core.Tests;

public sealed class LifecycleTests
{
    [Test]
    [Category("Unit")]
    public async Task SemanticBatchRetainsFullPopulationWhenNoTicketsAreDue()
    {
        ReviewSubject subject = new(
            "project/Api.cs\0T:Api",
            "summary",
            new ReviewItem("", "src/Api.cs", 1, 1, "Api", "A summary.", "Api")
        );

        ReviewBatchMaterialization materialization = HygieneEngine.BuildReviewBatch(
            "R-TEST",
            RuleCatalog.Get(DocumentationSummaryQualityReviewRuleModule.RuleId),
            1,
            [subject],
            [],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["src/Api.cs"] = "public class Api { }" },
            new DocumentationSummaryQualityReviewRuleModule().Questions,
            new DocumentationSummaryQualityReviewRuleModule().EscalationCondition,
            "frontier",
            "implementer"
        );

        await Assert.That(materialization.Batch.PopulationCount).IsEqualTo(1);
        await Assert.That(materialization.Batch.SampleCount).IsEqualTo(0);
        await Assert.That(materialization.Batch.Items.Count).IsEqualTo(0);
        await Assert.That(materialization.Batch.PopulationItems!.Count).IsEqualTo(1);
    }

    [Test]
    [Category("Unit")]
    public async Task SessionFactsAreLazyAndSharedWithinTheSession()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-session-facts-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            using RepositorySession session = new(repo, ControlledDependencies.UnbornCleanRepository());
            int computations = 0;

            await Assert.That(session.FactCount).IsEqualTo(0);

            string first = session.GetFact(
                "shared-fixture-fact",
                () =>
                {
                    computations++;
                    return "value";
                }
            );

            string second = session.GetFact(
                "shared-fixture-fact",
                () =>
                {
                    computations++;
                    return "other";
                }
            );

            await Assert.That(computations).IsEqualTo(1);
            await Assert.That(first).IsEqualTo("value");
            await Assert.That(second).IsEqualTo("value");
            await Assert.That(session.HasWorkspace).IsFalse();
            await Assert.That(session.HasProjects).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task SessionLoadsProjectAndCompilationOnceForMultipleConsumers()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-session-project-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string source = Path.Combine(repo, "Api.cs");

            await File.WriteAllTextAsync(source, "public class Api { }");

            using RepositorySession session = new(repo, ControlledDependencies.UnbornCleanRepository());

            await Assert.That(session.HasWorkspace).IsFalse();
            await Assert.That(session.HasProjects).IsFalse();

            string[] targets = session.ResolveTargets([source], false);
            Dictionary<string, (Project Project, Document Document)> assigned = session.AssignTargets(targets, [source]);

            await Assert.That(session.HasWorkspace).IsTrue();
            await Assert.That(session.HasProjects).IsTrue();
            await Assert.That(session.CompilationCount).IsEqualTo(0);

            Project project = assigned[source].Project;
            Compilation first = session.GetCompilation(project);
            Compilation second = session.GetCompilation(project);

            await Assert.That(ReferenceEquals(first, second)).IsTrue();
            await Assert.That(session.CompilationCount).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task TestOnlyRuleModulesRunThroughTheirRunner()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-module-seams-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            using RepositorySession session = new(repo, ControlledDependencies.UnbornCleanRepository());
            Rule rule = new("test.rule", 1, "finding", "finding", "Test module.");
            RuleModuleRunner runner = new([new TestRuleModule(rule)]);

            Finding[] findings = runner.Run(new RuleContext(session, []), new HashSet<string>())
                .SelectMany(
                    execution => execution.Result.Findings
                ).ToArray();

            await Assert.That(findings.Length).IsEqualTo(1);
            await Assert.That(findings[0].RuleId).IsEqualTo("test.rule");
            await Assert.That(session.HasWorkspace).IsFalse();
            await Assert.That(session.CompilationCount).IsEqualTo(0);
            await Assert.That(session.FactCount).IsEqualTo(0);

        }
        finally
        {
            DeleteTree(repo);
        }
    }

    private sealed class TextOnlyFixtureRule(Rule descriptor) : IRuleModule
    {
        public Rule Descriptor => descriptor;

        public RuleModuleResult Evaluate(RuleContext context)
        {
            foreach (Document document in context.ReportingDocuments)
            {
                _ = context.Text(document);
            }

            return RuleModuleResult.FindingsOnly(new List<Finding>());
        }
    }

    private sealed class TestRuleModule(Rule descriptor) : IRuleModule
    {
        public Rule Descriptor => descriptor;

        public RuleModuleResult Evaluate(RuleContext context) =>
            RuleModuleResult.FindingsOnly(
                [
                    new Finding(
                        "",
                        "",
                        descriptor.Id,
                        descriptor.Version,
                        descriptor.Classification,
                        "",
                        1,
                        1,
                        null,
                        "test",
                        "",
                        "",
                        "",
                        "",
                        "test",
                        "test"
                    )
                ]
            );
    }

    [Test]
    [Category("Unit")]
    public async Task ProductionLightweightRuleUsesLazyProductionContextWithoutLoadingRoslyn()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-production-lazy-rule-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            using AdhocWorkspace workspace = new();
            Project project = workspace.AddProject("lightweight", LanguageNames.CSharp);
            Document document = workspace.AddDocument(project.Id, "Short.cs", SourceText.From("class Short { }"));
            using RepositorySession session = new(repo, ControlledDependencies.UnbornCleanRepository());
            RuleContext context = new(session, [document]);

            RuleModuleRunner runner = new(
                [
                    new TextOnlyFixtureRule(
                        new Rule("test.text-only", 1, "finding", "finding", "Fixture text-only rule.", true)
                    )
                ]
            );

            RuleModuleExecution execution = runner.Run(context, new HashSet<string>(StringComparer.Ordinal)).Single();

            await Assert.That(execution.Result.Findings.Count).IsEqualTo(0);
            await Assert.That(session.HasWorkspace).IsFalse();
            await Assert.That(session.HasProjects).IsFalse();
            await Assert.That(session.CompilationCount).IsEqualTo(0);
            await Assert.That(session.FactCount).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task SourceExceptionValidationDoesNotLoadProjectsWhenNoSourceAnnotationExists()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-source-exception-lazy-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            using AdhocWorkspace workspace = new();
            Project project = workspace.AddProject("lightweight", LanguageNames.CSharp);
            Document document = workspace.AddDocument(project.Id, "Short.cs", SourceText.From("class Short { }"));
            using RepositorySession session = new(repo, ControlledDependencies.UnbornCleanRepository());
            RuleContext context = new(session, [document]);

            RuleModuleResult result = new ModernizationSourceExceptionRuleModule().Evaluate(context);

            await Assert.That(result.Findings.Count).IsEqualTo(0);
            await Assert.That(session.HasProjects).IsFalse();
            await Assert.That(session.CompilationCount).IsEqualTo(0);
            await Assert.That(session.FactComputations(("modernization-source-exceptions", document.Id))).IsEqualTo(0);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task SourceExceptionParsingIsSharedWithinTheCommandContext()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-source-exception-cache-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            const string source = "// hygiene:retain modernization.var-style -- This explicit type documents an interop boundary.\nclass Short { int Value = 1; }";
            using AdhocWorkspace workspace = new();
            Project project = workspace.AddProject("source-exception-cache", LanguageNames.CSharp);
            Document document = workspace.AddDocument(project.Id, "Short.cs", SourceText.From(source));
            using RepositorySession session = new(repo, ControlledDependencies.UnbornCleanRepository());
            RuleContext context = new(session, [document]);

            _ = context.SourceExceptions(document);
            _ = context.SourceExceptions(document);

            await Assert.That(session.FactComputations(("modernization-source-exceptions", document.Id))).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task RegisteredProductionRulesShareLazyDocumentationFactAndCompilation()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-production-shared-fact-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            using AdhocWorkspace workspace = new();

            Project project = workspace.AddProject("documentation", LanguageNames.CSharp)
                .WithMetadataReferences(
                    [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]
                );

            Document document = workspace.AddDocument(
                project.Id,
                "Api.cs",
                SourceText.From("/// <summary>Useful API.</summary>\npublic class Api { }")
            );

            using RepositorySession session = new(repo, ControlledDependencies.UnbornCleanRepository());
            RuleContext context = new(session, [document]);

            string[] enabled = [
                "docs.summary.required",
                "docs.summary.quality.review",
                "docs.summary.language.german.review"
            ];

            var disabled = RuleCatalog.All.Select(rule => rule.Id).Where(
                id => !enabled.Contains(id, StringComparer.Ordinal)
            ).ToHashSet(
                StringComparer.Ordinal
            );

            RuleModuleExecution[] executions = RuleCatalog.Runner.Run(context, disabled).ToArray();

            await Assert.That(executions.Length).IsEqualTo(3);

            await Assert.That(
                executions.Single(item => item.Descriptor.Id == "docs.summary.required").Result.Findings.Count
            ).IsEqualTo(
                0
            );

            await Assert.That(session.CompilationCount).IsEqualTo(1);
            await Assert.That(session.FactComputations(("documentation-subjects", document.Id))).IsEqualTo(1);

            await Assert.That(
                executions.Single(item => item.Descriptor.Id == "docs.summary.quality.review").Result.ReviewSubjects.Count
            ).IsEqualTo(
                1
            );

            await Assert.That(
                executions.Single(item => item.Descriptor.Id == "docs.summary.language.german.review").Result.ReviewSubjects.Count
            ).IsEqualTo(
                1
            );
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task PositionalRecordSemanticReviewFieldsRemainCompatible()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-record-review-compat-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Api.cs"),
                "/// <summary>Ein gültiger Typ.</summary>\n/// <param name=\"Name\">Der Anzeigename.</param>\npublic record Person(string Name);\n"
            );

            CheckResult result = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            );

            ReviewItem item = result.ReviewBatches.Single(batch => batch.RuleId == "docs.summary.quality.review")
                .PopulationItems!.Single(
                    reviewItem => reviewItem.Symbol == "T:Person.Name"
                );

            await Assert.That(item.Id).IsEqualTo("RI-2");
            await Assert.That(item.Path).IsEqualTo("src/Api.cs");
            await Assert.That(item.Symbol).IsEqualTo("T:Person.Name");
            await Assert.That(item.Summary).IsEqualTo("Der Anzeigename.");
            await Assert.That(item.Question).IsNotNull();
            await Assert.That(item.PrimaryAnchor!.Path).IsEqualTo("src/Api.cs");
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task ProfileBootstrapIsIdempotentPreservesUserContentAndReportsMandatoryViolations()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-profile-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            Directory.CreateDirectory(Path.Combine(repo, ".git"));

            ProfileManager manager = new(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo));

            await Assert.That(manager.Bootstrap().ChangedPaths.Count).IsEqualTo(4);
            await File.AppendAllTextAsync(Path.Combine(repo, "Directory.Build.props"), "\n<!-- user-owned -->\n");

            await File.WriteAllTextAsync(
                Path.Combine(repo, "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup><ItemGroup><PackageReference Include=\"StyleCop.Analyzers\" Version=\"1.0.0\" /></ItemGroup></Project>"
            );

            ProfileResult update = manager.Update();

            await Assert.That(update.FindingCount).IsEqualTo(2);

            await Assert.That(
                (await File.ReadAllTextAsync(Path.Combine(repo, "Directory.Build.props"))).Contains(
                    "user-owned",
                    StringComparison.Ordinal
                )
            ).IsTrue();

            await Assert.That(manager.Bootstrap().FindingCount).IsEqualTo(2);
            await Assert.That(manager.Update().ChangedPaths.Count).IsEqualTo(0);

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());

            IRuleModule[] profileModules = RuleCatalog.Modules.Where(
                module => module.Descriptor.Id.StartsWith("profile.", StringComparison.Ordinal)
            ).ToArray();

            await Assert.That(profileModules.Length).IsEqualTo(2);
            await Assert.That(profileModules[0].GetType() == profileModules[1].GetType()).IsFalse();

            Finding[] profileFindings = engine.Check([], false).Findings.Where(
                f => f.RuleId.StartsWith("profile.", StringComparison.Ordinal)
            ).ToArray();

            Finding mandatory = profileFindings.First(f => f.RuleId == "profile.dotnet.analysis.required");

            await Assert.That(profileFindings.Any(f => f.RuleId == "profile.stylecop.prohibited")).IsTrue();

            bool disableRejected = false, ignoreRejected = false;

            try
            {
                engine.SetRule("profile.dotnet.analysis.required", false);
            }
            catch (ProductException)
            {
                disableRejected = true;
            }

            try
            {
                engine.Ignore(mandatory.Handle, "must not be suppressible");
            }
            catch (ProductException)
            {
                ignoreRejected = true;
            }

            await Assert.That(disableRejected).IsTrue();
            await Assert.That(ignoreRejected).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task AutoformatAndHygieneInitializationWorkInEitherOrder()
    {
        foreach (bool autoformatFirst in new[] { true, false })
        {
            string repo = Path.Combine(Path.GetTempPath(), "hygiene-autoformat-order-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(repo);

            try
            {
                await ControlledInitExitCode(repo);

                if (autoformatFirst)
                {
                    DotNetAiWorkbench.Autoformat.Core.AutoformatPolicy.EnsureInitialized(repo);
                }

                new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Bootstrap();

                if (!autoformatFirst)
                {
                    DotNetAiWorkbench.Autoformat.Core.AutoformatPolicy.EnsureInitialized(repo);
                }

                new ProfileManager(repo, null, ControlledDependencies.Bootstrapped().EffectiveFor(repo)).Update();

                string config = await File.ReadAllTextAsync(Path.Combine(repo, ".editorconfig"));

                await Assert.That(config).Contains("# autoformat profile:begin");
                await Assert.That(config).Contains("dotnet_diagnostic.IDE0011.severity = error");

                string directoryProps = await File.ReadAllTextAsync(Path.Combine(repo, "Directory.Build.props"));

                await Assert.That(directoryProps).Contains("hygiene profile import:begin");

                string hygieneProps = await File.ReadAllTextAsync(
                    Path.Combine(repo, ".hygiene", "profile", "Hygiene.props")
                );

                await Assert.That(hygieneProps).DoesNotContain("dotnet_diagnostic.IDE0011.severity");
            }
            finally
            {
                DeleteTree(repo);
            }
        }
    }

    [Test]
    [Category("Unit")]
    public async Task ProfileBootstrapFaultRollsBackTheWholeProfileInstallation()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-profile-rollback-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            await ControlledInitExitCode(repo);

            ProfileManager manager = new(
                repo,
                count =>
                {
                    if (count == 1) { throw new OperationCanceledException("injected profile cancellation"); }
                }
            );

            bool cancelled = false;

            try
            {
                manager.Bootstrap();
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }

            await Assert.That(cancelled).IsTrue();

            foreach (string path in new[] {
                ".hygiene/profile.json",
                ".hygiene/profile/Hygiene.props",
                ".editorconfig",
                "Directory.Build.props"
            })
            {
                await Assert.That(File.Exists(Path.Combine(repo, path))).IsFalse();
            }
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task DocumentationSummaryCarriersAcceptRecordParameterAndDirectInheritdoc()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-doc-carriers-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Api.cs"),
                "/// <summary>Ein gültiger Typ.</summary>\n/// <param name=\"Name\">Der Anzeigename.</param>\npublic record Person(string Name);\n/// <summary>Ein gültiger Wert.</summary>\n/// <param name=\"Name\">Der Wert.</param>\npublic record struct PersonValue(string Name);\n/// <inheritdoc/>\npublic class Derived { }\n/// <inheritdoc/>\n/// <summary>Unvollständiger Text</summary>\npublic class ExplicitInheritdoc { }\n"
            );

            CheckResult result = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            );

            Finding[] summaries = result.Findings.Where(f => f.RuleId == "docs.summary.required").ToArray();

            await Assert.That(summaries.Length).IsEqualTo(0);
            await Assert.That(result.Findings.Count(f => f.RuleId == "docs.text.sentence")).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task RuleOrderAndRepositoryLifecycleAreDeterministic()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            await ControlledInit(repo);
            Directory.CreateDirectory(Path.Combine(repo, "src"));

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.cs"),
                "public class Sample { public void Run() { var x = 1; if (x > 0) { x++; } } }\n"
            );

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            string[] registered = engine.ListRules().Select(x => x.Rule.Id).ToArray();

            await Assert.That(registered.Length).IsEqualTo(32);
            await Assert.That(registered).Contains(AbstractionNecessityReviewRuleModule.RuleId);
            await Assert.That(registered).Contains(CommentIntentQualityReviewRuleModule.RuleId);

            await Assert.That(
                registered.Any(
                    id => id is "architecture.boringness.review"
                        or "readability.type-responsibility.review"
                        or "tests.quality.review"
                )
            ).IsFalse();

            await Assert.That(engine.ListRules().All(x => x.Enabled)).IsTrue();

            CheckResult result = engine.Check([], false);

            await Assert.That(result.Findings.Select(x => x.RuleId).ToArray()).IsEquivalentTo(
                new[] { "docs.summary.required", "docs.summary.required" }
            );

            await Assert.That(result.Findings.Select(x => x.Id).SequenceEqual(new[] { "F-1", "F-2" })).IsTrue();

            Finding target = result.Findings.First(f => f.RuleId == "docs.summary.required");
            IgnoreDecision decision = engine.Ignore(target.Id, "Reviewed");
            CheckResult after = engine.Check([], false);

            await Assert.That(after.IgnoredCount).IsEqualTo(1);
            await Assert.That(engine.Explain(after.Findings[0].Handle).RuleId).IsEqualTo(after.Findings[0].RuleId);
            engine.Unignore(decision.Id);

            CheckResult restored = engine.Check([], false);

            await Assert.That(restored.IgnoredCount).IsEqualTo(0);
            await Assert.That(restored.Findings.Any(f => f.Fingerprint == target.Fingerprint)).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task SemanticReviewSamplingAndExpansionAreDeterministicAndRunScoped()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-review-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string file = Path.Combine(repo, "src", "Fixture.cs");

            string source = string.Join(
                "\n",
                Enumerable.Range(0, 8).Select(
                    i => $"/// <summary>Diese Beschreibung erklärt den fachlichen Zweck {i}.</summary>\npublic class Subject{i} {{ }}"
                )
            ) + "\n/// <summary>   </summary>\npublic class EmptySummary { }\n/// <summary><bad>Ungültig.</summary>\npublic class InvalidSummary { }\n// ordinary comment\npublic class UndocumentedText { }\npublic class MissingSummary { }";

            await File.WriteAllTextAsync(file, source);

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            CheckResult first = engine.Check(["src/Fixture.cs"], false);
            ReviewBatch batch = first.ReviewBatches.Single(b => b.RuleId == "docs.summary.quality.review");

            await Assert.That(batch.PopulationCount).IsEqualTo(8);
            await Assert.That(batch.SampleCount).IsLessThanOrEqualTo(10);
            await Assert.That(batch.Mode).IsEqualTo("sample");
            await Assert.That(batch.ReviewerClass).IsEqualTo("implementer");
            await Assert.That(batch.Items.All(item => item.Id.StartsWith("RI-", StringComparison.Ordinal))).IsTrue();
            await Assert.That(batch.Questions.Count).IsEqualTo(1);

            CheckResult repeat = engine.Check(["src/Fixture.cs"], false);

            await Assert.That(
                repeat.ReviewBatches.Single(b => b.RuleId == "docs.summary.quality.review").Items.Select(i => i.Symbol).ToArray()
            ).IsEquivalentTo(
                batch.Items.Select(i => i.Symbol).ToArray()
            );

            await Assert.That(
                repeat.ReviewBatches.Single(b => b.RuleId == "docs.summary.quality.review").PopulationFingerprint
            ).IsEqualTo(
                batch.PopulationFingerprint
            );

            batch = repeat.ReviewBatches.Single(b => b.RuleId == "docs.summary.quality.review");

            string latestPath = Path.Combine(repo, ".hygiene", ".state", "latest-run.json");
            string beforeExpand = await File.ReadAllTextAsync(latestPath);
            ReviewBatch expanded = engine.ExpandReview(batch.Id);

            await Assert.That(expanded.Mode).IsEqualTo("expanded");
            await Assert.That(expanded.ReviewerClass).IsEqualTo("frontier");
            await Assert.That(expanded.Items.Count).IsEqualTo(8);
            await Assert.That(expanded.Items.All(item => item.Evidence is { Count: > 0 })).IsTrue();
            await Assert.That(batch.Items.All(sample => expanded.Items.Any(item => item.Symbol == sample.Symbol))).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(latestPath)).IsEqualTo(beforeExpand);

            bool oldRejected = false;

            try
            {
                _ = engine.ExpandReview("R-OLD/B-1");
            }
            catch (ProductException)
            {
                oldRejected = true;
            }

            await Assert.That(oldRejected).IsTrue();

            bool ignoreRejected = false;

            try
            {
                _ = engine.Ignore("B-1", "not a finding");
            }
            catch (ProductException)
            {
                ignoreRejected = true;
            }

            await Assert.That(ignoreRejected).IsTrue();

            await File.WriteAllTextAsync(
                file,
                source.Replace("fachlichen Zweck 0", "geänderten fachlichen Zweck 0", StringComparison.Ordinal)
            );

            ReviewBatch changedPopulation = engine.Check([], false, true, false, false).ReviewBatches.Single(
                b => b.RuleId == "docs.summary.quality.review"
            );

            await Assert.That(changedPopulation.PopulationFingerprint).IsNotEqualTo(batch.PopulationFingerprint);

            bool changedRejected = false;

            try
            {
                _ = engine.ExpandReview(batch.Handle);
            }
            catch (ProductException e) when (e.Message.Contains("rerun hygiene check", StringComparison.Ordinal))
            {
                changedRejected = true;
            }

            await Assert.That(changedRejected).IsTrue();

            string five = string.Join(
                "\n",
                Enumerable.Range(0, 5).Select(
                    i => $"/// <summary>Eine brauchbare Zusammenfassung {i}.</summary>\npublic class Small{i} {{ }}"
                )
            );

            await File.WriteAllTextAsync(file, five);

            ReviewBatch small = engine.Check(["src/Fixture.cs"], false).ReviewBatches.Single(
                b => b.RuleId == "docs.summary.quality.review"
            );

            await Assert.That(small.PopulationCount).IsEqualTo(5);
            await Assert.That(small.SampleCount).IsLessThanOrEqualTo(10);
            await Assert.That(small.Items.Count).IsEqualTo(small.SampleCount);

            await File.WriteAllTextAsync(file, "public class NoSummaries { }");

            ReviewBatch empty = engine.Check(["src/Fixture.cs"], false).ReviewBatches.Single(
                b => b.RuleId == "docs.summary.quality.review"
            );

            await Assert.That(empty.PopulationCount).IsEqualTo(0);
            await Assert.That(empty.SampleCount).IsEqualTo(0);
            await Assert.That(empty.Items.Count).IsEqualTo(0);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task CheckPublicationFailurePreservesPreviousLatestRunAtomically()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-check-gate-state-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string sourcePath = Path.Combine(repo, "src", "Fixture.cs");

            await File.WriteAllTextAsync(
                sourcePath,
                "/// <summary>A useful description for the original API.</summary>\npublic class Reviewed { }\n"
            );

            CheckResult successful = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            );

            string stateDirectory = Path.Combine(repo, ".hygiene", ".state");
            string latestPath = Path.Combine(stateDirectory, "latest-run.json");
            byte[] previousLatest = await File.ReadAllBytesAsync(latestPath);

            await Assert.That(successful.ReviewBatches.Any(batch => batch.RuleId == "docs.summary.quality.review")).IsTrue();

            await File.WriteAllTextAsync(
                sourcePath,
                "/// <summary>A materially changed description for the original API.</summary>\npublic class Reviewed { }\n"
            );

            bool failed = false;

            try
            {
                _ = new HygieneEngine(repo, () => throw new IOException("injected latest-run publication failure")).Check(
                    [],
                    false
                );
            }
            catch (IOException)
            {
                failed = true;
            }

            await Assert.That(failed).IsTrue();
            await Assert.That(await File.ReadAllBytesAsync(latestPath)).IsEquivalentTo(previousLatest);

            string[] leftovers = Directory.GetFiles(stateDirectory).Where(
                path => path.EndsWith(".tmp", StringComparison.Ordinal)
                    || path.EndsWith(".rollback", StringComparison.Ordinal)
            ).ToArray();

            await Assert.That(leftovers).IsEmpty();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task PortfolioRulesRemainIndependentAndGermanPolicyCanBeDisabled()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-review-split-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string source = "/// <summary>Returns the useful domain value to the caller.</summary>\npublic class Fixture { }\n/// <summary>Stellt den fachlichen Wert für den Aufrufer bereit.</summary>\npublic class DeutschesBeispiel { }";

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Fixture.cs"), source);

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            CheckResult both = engine.Check([], false);

            string[] portfolio = [
                AbstractionNecessityReviewRuleModule.RuleId,
                IndirectionValueReviewRuleModule.RuleId,
                ResponsibilityCohesionReviewRuleModule.RuleId,
                BoundaryOwnershipReviewRuleModule.RuleId,
                AuthorityUniquenessReviewRuleModule.RuleId,
                LifecycleBindingReviewRuleModule.RuleId,
                MechanismExplicitnessReviewRuleModule.RuleId,
                BehaviorErrorContractReviewRuleModule.RuleId,
                BehaviorValidationBoundaryReviewRuleModule.RuleId,
                BehaviorStateConsistencyReviewRuleModule.RuleId,
                BehaviorResourceOwnershipReviewRuleModule.RuleId,
                TestAssertionEffectivenessReviewRuleModule.RuleId,
                TestChangeContractCoverageReviewRuleModule.RuleId,
                TestIsolationCouplingReviewRuleModule.RuleId,
                DocumentationSummaryQualityReviewRuleModule.RuleId,
                DocumentationSummaryGermanReviewRuleModule.RuleId,
                CommentIntentQualityReviewRuleModule.RuleId
            ];

            await Assert.That(
                both.ReviewBatches.Select(b => b.RuleId).Intersect(portfolio, StringComparer.Ordinal).Order(
                    StringComparer.Ordinal
                ).ToArray()
            ).IsEquivalentTo(
                portfolio.Order(StringComparer.Ordinal).ToArray()
            );

            await Assert.That(
                both.ReviewBatches.Count(b => b.RuleId.StartsWith("modernization.", StringComparison.Ordinal))
            ).IsEqualTo(
                9
            );

            ReviewBatch quality = both.ReviewBatches.Single(b => b.RuleId == "docs.summary.quality.review");
            ReviewBatch german = both.ReviewBatches.Single(b => b.RuleId == "docs.summary.language.german.review");

            await Assert.That(quality.RuleVersion).IsEqualTo(7);

            await Assert.That(
                quality.Questions.Select(q => q.Text).Any(q => q.Contains("German", StringComparison.OrdinalIgnoreCase))
            ).IsFalse();

            await Assert.That(quality.Questions.Count).IsEqualTo(1);
            await Assert.That(german.RuleVersion).IsEqualTo(5);
            await Assert.That(german.Questions.Single().Text).Contains("natural, understandable German");
            await Assert.That(german.PopulationCount).IsEqualTo(quality.PopulationCount);
            await Assert.That(german.Items.All(i => quality.PopulationItems!.Any(p => p.Symbol == i.Symbol))).IsTrue();

            await Assert.That(
                german.PopulationItems!.Select(i => i.Summary).Any(
                    summary => summary.Contains("fachlichen Wert", StringComparison.Ordinal)
                )
            ).IsTrue();

            await Assert.That(engine.ExpandReview("B-35").RuleId).IsEqualTo("docs.summary.language.german.review");

            await Assert.That(engine.CreateReviewHandoff("B-35", Path.Combine(repo, "german-request.json"))).Contains(
                "german-request.json"
            );

            HygieneEngine disabledEngine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            string gateStatePath = Path.Combine(repo, ".hygiene", ".state", "gate-reviews.json");

            await Assert.That(File.Exists(gateStatePath)).IsFalse();
            disabledEngine.SetRule("docs.summary.language.german.review", false);

            CheckResult englishPolicy = disabledEngine.Check([], false);

            await Assert.That(
                englishPolicy.ReviewBatches.Any(b => b.RuleId == DocumentationSummaryGermanReviewRuleModule.RuleId)
            ).IsFalse();

            await Assert.That(
                englishPolicy.ReviewBatches.Count(b => b.RuleId.StartsWith("modernization.", StringComparison.Ordinal))
            ).IsEqualTo(
                9
            );

            ReviewBatch qualityOnly = englishPolicy.ReviewBatches.Single(
                batch => batch.RuleId == "docs.summary.quality.review"
            );

            await Assert.That(qualityOnly.PopulationFingerprint).IsEqualTo(quality.PopulationFingerprint);
            await Assert.That(File.Exists(gateStatePath)).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task ExplicitExpansionReturnsLazyEvidenceInBoundedPages()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-review-pages-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string source = string.Join(
                "\n",
                Enumerable.Range(0, 55).Select(
                    i => $"/// <summary>A useful caller contract for item {i}.</summary>\npublic class Subject{i} {{ }}"
                )
            );

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Fixture.cs"), source);

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            CheckResult check = engine.Check(["src/Fixture.cs"], false);

            ReviewBatch quality = check.ReviewBatches.Single(
                batch => batch.RuleId == DocumentationSummaryQualityReviewRuleModule.RuleId
            );

            ReviewBatch first = engine.ExpandReview(quality.Handle);

            await Assert.That(first.PopulationCount).IsEqualTo(55);
            await Assert.That(first.SampleCount).IsEqualTo(50);
            await Assert.That(first.NextPageOffset).IsEqualTo(50);
            await Assert.That(first.Items.All(item => item.Evidence is { Count: > 0 })).IsTrue();

            ReviewBatch second = engine.ExpandReview(quality.Handle, first.NextPageOffset!.Value);

            await Assert.That(second.SampleCount).IsEqualTo(5);
            await Assert.That(second.NextPageOffset).IsNull();

            await Assert.That(
                first.Items.Select(item => item.Symbol).Intersect(
                    second.Items.Select(item => item.Symbol),
                    StringComparer.Ordinal
                )
            ).IsEmpty();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task DurableReviewHandoffEmbedsOnlyCurrentRelevantSourcesAndIsAtomic()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-handoff-" + Guid.NewGuid().ToString("N"));
        string external = Path.Combine(Path.GetTempPath(), "hygiene-handoff-external-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string aPath = Path.Combine(repo, "src", "A.cs");
            string bPath = Path.Combine(repo, "src", "B.cs");
            string unrelatedPath = Path.Combine(repo, "src", "Unrelated.cs");
            string aSource = "/// <summary>Erste relevante Beschreibung.</summary>\npublic class A { }\n/// <summary>Zweite relevante Beschreibung.</summary>\npublic class A2 { }\n";
            string bSource = "/// <summary>Dritte relevante Beschreibung.</summary>\npublic class B { }\n";
            string unrelatedSource = "public class Unrelated { }\n";

            await File.WriteAllTextAsync(aPath, aSource);
            await File.WriteAllTextAsync(bPath, bSource);
            await File.WriteAllTextAsync(unrelatedPath, unrelatedSource);

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());

            ReviewBatch batch = engine.Check([], false).ReviewBatches.Single(
                b => b.RuleId == "docs.summary.quality.review"
            );

            string statePath = Path.Combine(repo, ".hygiene", ".state", "latest-run.json");
            string stateBefore = await File.ReadAllTextAsync(statePath);
            string aBefore = await File.ReadAllTextAsync(aPath);
            string bBefore = await File.ReadAllTextAsync(bPath);
            string unrelatedBefore = await File.ReadAllTextAsync(unrelatedPath);
            string defaultPath = engine.CreateReviewHandoff("B-34");
            string expectedId = "HR-" + batch.Handle.Split('/')[0][2..] + "-B34";

            await Assert.That(Path.GetRelativePath(repo, defaultPath).Replace('\\', '/')).IsEqualTo(
                ".hygiene/reviews/" + expectedId + "/request.json"
            );

            await Assert.That(Regex.IsMatch(expectedId, "^HR-[A-Z0-9-]+$", RegexOptions.CultureInvariant)).IsTrue();

            using (JsonDocument request = JsonDocument.Parse(await File.ReadAllTextAsync(defaultPath)))
            {
                JsonElement root = request.RootElement;

                await Assert.That(root.GetProperty("schemaVersion").GetInt32()).IsEqualTo(2);
                await Assert.That(root.GetProperty("kind").GetString()).IsEqualTo("semantic-review-request");
                await Assert.That(root.GetProperty("handoffId").GetString()).IsEqualTo(expectedId);
                await Assert.That(DateTimeOffset.TryParse(root.GetProperty("createdAtUtc").GetString(), out _)).IsTrue();

                await Assert.That(root.GetProperty("source").GetProperty("runId").GetString()).IsEqualTo(
                    batch.Handle.Split('/')[0]
                );

                await Assert.That(root.GetProperty("source").GetProperty("batchHandle").GetString()).IsEqualTo(
                    batch.Handle
                );

                await Assert.That(root.GetProperty("rule").GetProperty("id").GetString()).IsEqualTo(
                    "docs.summary.quality.review"
                );

                await Assert.That(root.GetProperty("rule").GetProperty("version").GetInt32()).IsEqualTo(7);
                await Assert.That(root.GetProperty("mode").GetString()).IsEqualTo("expanded");
                await Assert.That(root.GetProperty("reviewerClass").GetString()).IsEqualTo("frontier");
                await Assert.That(root.GetProperty("populationCount").GetInt32()).IsEqualTo(3);
                await Assert.That(root.GetProperty("items").GetArrayLength()).IsEqualTo(3);
                await Assert.That(root.GetProperty("questions").GetArrayLength()).IsEqualTo(1);

                await Assert.That(
                    root.GetProperty("items")[0].GetProperty("id").GetString()!.StartsWith(
                        "RI-",
                        StringComparison.Ordinal
                    )
                ).IsTrue();

                await Assert.That(root.GetProperty("sources").GetArrayLength()).IsEqualTo(2);

                string[] sourcePaths = root.GetProperty("sources").EnumerateArray().Select(
                    x => x.GetProperty("path").GetString()!
                ).ToArray();

                await Assert.That(sourcePaths).IsEquivalentTo(new[] { "src/A.cs", "src/B.cs" });

                string embeddedA = root.GetProperty("sources").EnumerateArray().Single(
                    x => x.GetProperty("path").GetString() == "src/A.cs"
                ).GetProperty(
                    "content"
                ).GetString()!;

                await Assert.That(embeddedA.Contains("public class A { }", StringComparison.Ordinal)).IsTrue();
                await Assert.That(embeddedA.Contains("public class A2 { }", StringComparison.Ordinal)).IsTrue();

                string embeddedB = root.GetProperty("sources").EnumerateArray().Single(
                    x => x.GetProperty("path").GetString() == "src/B.cs"
                ).GetProperty(
                    "content"
                ).GetString()!;

                await Assert.That(embeddedB.Contains("public class B { }", StringComparison.Ordinal)).IsTrue();

                await Assert.That(
                    root.GetProperty("sources").EnumerateArray().Any(
                        x => x.GetProperty("path").GetString() == "src/Unrelated.cs"
                    )
                ).IsFalse();
            }

            string jsonText = await File.ReadAllTextAsync(defaultPath);

            await Assert.That(jsonText.Contains("PopulationFingerprint", StringComparison.OrdinalIgnoreCase)).IsFalse();
            await Assert.That(jsonText.Contains("rankingHash", StringComparison.OrdinalIgnoreCase)).IsFalse();

            string externalPath = Path.Combine(external, "nested", "deeper", "request.json");

            await Assert.That(engine.CreateReviewHandoff(batch.Handle, externalPath)).IsEqualTo(
                Path.GetFullPath(externalPath)
            );

            await Assert.That(File.Exists(externalPath)).IsTrue();

            using (JsonDocument externalRequest = JsonDocument.Parse(await File.ReadAllTextAsync(externalPath)))
            {
                await Assert.That(externalRequest.RootElement.GetProperty("handoffId").GetString()).IsEqualTo(
                    expectedId
                );
            }

            string internalPath = Path.Combine(repo, ".hygiene", "custom", "request.json");

            await Assert.That(engine.CreateReviewHandoff(batch.Handle, internalPath)).IsEqualTo(
                Path.GetFullPath(internalPath)
            );

            await Assert.That(File.Exists(internalPath)).IsTrue();

            string conflictPath = Path.Combine(external, "existing", "request.json");

            Directory.CreateDirectory(Path.GetDirectoryName(conflictPath)!);

            const string existing = "keep these bytes";

            await File.WriteAllTextAsync(conflictPath, existing);

            bool conflict = false;

            try
            {
                _ = engine.CreateReviewHandoff(batch.Handle, conflictPath);
            }
            catch (ProductException)
            {
                conflict = true;
            }

            await Assert.That(conflict).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(conflictPath)).IsEqualTo(existing);

            string failedPath = Path.Combine(external, "atomic", "request.json");

            HygieneEngine interrupted = new(
                repo,
                () => throw new OperationCanceledException("simulated interrupted handoff")
            );

            bool interruptedWrite = false;

            try
            {
                _ = interrupted.CreateReviewHandoff(batch.Handle, failedPath);
            }
            catch (OperationCanceledException)
            {
                interruptedWrite = true;
            }

            await Assert.That(interruptedWrite).IsTrue();
            await Assert.That(File.Exists(failedPath)).IsFalse();
            await Assert.That(Directory.EnumerateFiles(Path.GetDirectoryName(failedPath)!, "*.tmp").Any()).IsFalse();

            await Assert.That(await File.ReadAllTextAsync(statePath)).IsEqualTo(stateBefore);
            await Assert.That(await File.ReadAllTextAsync(aPath)).IsEqualTo(aBefore);
            await Assert.That(await File.ReadAllTextAsync(bPath)).IsEqualTo(bBefore);
            await Assert.That(await File.ReadAllTextAsync(unrelatedPath)).IsEqualTo(unrelatedBefore);

            await File.WriteAllTextAsync(
                aPath,
                aSource.Replace("Erste relevante", "Geänderte relevante", StringComparison.Ordinal)
            );

            bool stale = false;

            try
            {
                _ = engine.CreateReviewHandoff(batch.Handle, Path.Combine(external, "stale", "request.json"));
            }
            catch (ProductException e) when (e.Message.Contains("rerun hygiene check", StringComparison.Ordinal))
            {
                stale = true;
            }

            await Assert.That(stale).IsTrue();
            await Assert.That(File.Exists(Path.Combine(external, "stale", "request.json"))).IsFalse();

            bool old = false;

            try
            {
                _ = engine.CreateReviewHandoff("R-OLD/B-1", Path.Combine(external, "old", "request.json"));
            }
            catch (ProductException)
            {
                old = true;
            }

            await Assert.That(old).IsTrue();
            await Assert.That(File.Exists(Path.Combine(external, "old", "request.json"))).IsFalse();

            ReviewBatch beforeAddedFile = engine.Check([], false).ReviewBatches.Single(
                b => b.RuleId == "docs.summary.quality.review"
            );

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "NewEligible.cs"),
                "/// <summary>Neue relevante Datei.</summary>\npublic class NewEligible { }\n"
            );

            bool addedSubjectStale = false;

            try
            {
                _ = engine.CreateReviewHandoff(beforeAddedFile.Handle, Path.Combine(external, "added", "request.json"));
            }
            catch (ProductException e) when (e.Message.Contains("rerun hygiene check", StringComparison.Ordinal))
            {
                addedSubjectStale = true;
            }

            await Assert.That(addedSubjectStale).IsTrue();
            await Assert.That(File.Exists(Path.Combine(external, "added", "request.json"))).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
            DeleteTree(external);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task RuleStateIsCamelCasePersistedAndMalformedStateIsRejected()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            await ControlledInit(repo);

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());

            engine.SetRule("docs.summary.required", false);

            string config = await File.ReadAllTextAsync(Path.Combine(repo, ".hygiene", "config.json"));

            await Assert.That(config).Contains("\"schemaVersion\"");
            await Assert.That(config).Contains("\"disabledRules\"");
            await Assert.That(engine.ListRules().Single(x => x.Rule.Id == "docs.summary.required").Enabled).IsFalse();

            string before = config;

            try
            {
                engine.SetRule("unknown.rule", false);
            }
            catch (ProductException)
            {
            }

            await Assert.That(await File.ReadAllTextAsync(Path.Combine(repo, ".hygiene", "config.json"))).IsEqualTo(
                before
            );

            await File.WriteAllTextAsync(
                Path.Combine(repo, ".hygiene", "config.json"),
                "{\"schemaVersion\":99,\"disabledRules\":[]}"
            );

            bool rejected = false;

            try
            {
                _ = engine.ListRules();
            }
            catch (ProductException)
            {
                rejected = true;
            }

            await Assert.That(rejected).IsTrue();

            await File.WriteAllTextAsync(
                Path.Combine(repo, ".hygiene", "config.json"),
                "{\"schemaVersion\":1,\"disabledRules\":[]}"
            );

            await File.WriteAllTextAsync(
                Path.Combine(repo, ".hygiene", "decisions.json"),
                "{\"schemaVersion\":2,\"decisions\":[]}"
            );

            bool decisionsRejected = false;

            try
            {
                _ = engine.Check([], false);
            }
            catch (ProductException)
            {
                decisionsRejected = true;
            }

            await Assert.That(decisionsRejected).IsTrue();

            string externalState = "{\"schemaVersion\":1,\"disabledRules\":[\"docs.xml.consistent\"]}";
            string configPath = Path.Combine(repo, ".hygiene", "config.json");
            HygieneEngine conflicting = new(repo, () => File.WriteAllText(configPath, externalState));
            bool conflictRejected = false;

            try
            {
                conflicting.SetRule("docs.summary.required", false);
            }
            catch (ProductException)
            {
                conflictRejected = true;
            }

            await Assert.That(conflictRejected).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(configPath)).IsEqualTo(externalState);
            await Assert.That(Directory.EnumerateFiles(Path.Combine(repo, ".hygiene"), "*.tmp").Any()).IsFalse();

            HygieneEngine cancelled = new(repo, () => throw new OperationCanceledException());
            bool cancellationObserved = false;

            try
            {
                cancelled.SetRule("docs.summary.required", true);
            }
            catch (OperationCanceledException)
            {
                cancellationObserved = true;
            }

            await Assert.That(cancellationObserved).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(configPath)).IsEqualTo(externalState);
            await Assert.That(Directory.EnumerateFiles(Path.Combine(repo, ".hygiene"), "*.tmp").Any()).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task LatestRunPublishesOnlySuccessfulChecksAndStateIsGitIgnored()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Sample.cs"), "public class Sample { }");

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            CheckResult first = engine.Check([], false);
            string statePath = Path.Combine(repo, ".hygiene", ".state", "latest-run.json");
            string firstState = await File.ReadAllTextAsync(statePath);
            CheckResult second = engine.Check([], false);
            string secondState = await File.ReadAllTextAsync(statePath);

            await Assert.That(first.RunId).IsNotEqualTo(second.RunId);
            await Assert.That(firstState).IsNotEqualTo(secondState);

            bool failed = false;

            try
            {
                _ = engine.Check(["missing.cs"], false);
            }
            catch (ProductException)
            {
                failed = true;
            }

            await Assert.That(failed).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(statePath)).IsEqualTo(secondState);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task DecisionWritesRejectConflictsAndCancellationWithoutLosingPreviousState()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "Sample.cs"), "public class Sample { }");

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            Finding finding = engine.Check([], false).Findings.Single(f => f.RuleId == "docs.summary.required");
            string decisionsPath = Path.Combine(repo, ".hygiene", "decisions.json");
            const string external = "{\"schemaVersion\":1,\"decisions\":[]}";
            HygieneEngine conflicting = new(repo, () => File.WriteAllText(decisionsPath, external));
            bool conflict = false;

            try
            {
                conflicting.Ignore(finding.Id, "conflict");
            }
            catch (ProductException)
            {
                conflict = true;
            }

            await Assert.That(conflict).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(decisionsPath)).IsEqualTo(external);
            await Assert.That(Directory.EnumerateFiles(Path.Combine(repo, ".hygiene"), "*.tmp").Any()).IsFalse();

            IgnoreDecision decision = engine.Ignore(finding.Id, "persisted");
            string before = await File.ReadAllTextAsync(decisionsPath);
            HygieneEngine cancelled = new(repo, () => throw new OperationCanceledException());
            bool cancellation = false;

            try
            {
                cancelled.Unignore(decision.Id);
            }
            catch (OperationCanceledException)
            {
                cancellation = true;
            }

            await Assert.That(cancellation).IsTrue();
            await Assert.That(await File.ReadAllTextAsync(decisionsPath)).IsEqualTo(before);
            await Assert.That(Directory.EnumerateFiles(Path.Combine(repo, ".hygiene"), "*.tmp").Any()).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task ExplicitTargetsDeduplicateKeepDeterministicOrderAndRejectChangedCombination()
    {
        // Real Git semantics of --changed (working-tree, staged, untracked, rename) are verified by GitInteropTests.
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src", "nested"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(Path.Combine(repo, "src", "A.cs"), "public class A { }");
            await File.WriteAllTextAsync(Path.Combine(repo, "src", "nested", "B.cs"), "public class B { }");

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());

            CheckResult explicitFiles = engine.Check(["src/A.cs", "src/nested/B.cs"], false);

            await Assert.That(
                explicitFiles.Findings.Select(f => f.Path).Distinct(StringComparer.Ordinal).Order(
                    StringComparer.Ordinal
                ).SequenceEqual(
                    new[] { "src/A.cs", "src/nested/B.cs" }
                )
            ).IsTrue();

            CheckResult explicitTargets = engine.Check(["src", "src/nested", "src/A.cs"], false);
            string[] explicitTargetPaths = explicitTargets.Findings.Select(f => f.Path).ToArray();

            await Assert.That(explicitTargetPaths.Length).IsEqualTo(
                explicitTargetPaths.Distinct(StringComparer.Ordinal).Count()
            );

            string[] findingOrder = explicitTargets.Findings.Select(
                f => f.RuleId + "|" + f.Path + "|" + f.Line + "|" + f.Column + "|" + f.Fingerprint
            ).ToArray();

            CheckResult repeatedTargets = engine.Check(["src", "src/nested", "src/A.cs"], false);

            await Assert.That(
                repeatedTargets.Findings.Select(
                    f => f.RuleId + "|" + f.Path + "|" + f.Line + "|" + f.Column + "|" + f.Fingerprint
                ).SequenceEqual(
                    findingOrder
                )
            ).IsTrue();

            await Assert.That(
                explicitTargets.Findings.Select(f => f.Path).SequenceEqual(
                    explicitTargets.Findings.Select(f => f.Path).Order(StringComparer.Ordinal)
                )
            ).IsTrue();

            bool invalidCombination = false;

            try
            {
                _ = engine.Check(["src/A.cs"], true);
            }
            catch (ArgumentException)
            {
                invalidCombination = true;
            }

            await Assert.That(invalidCombination).IsTrue();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task InvalidRepositoryTargetsFailAsProductInput()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "outside-" + Guid.NewGuid().ToString("N") + ".cs");

        Directory.CreateDirectory(repo);

        try
        {
            bool noRepository = false;

            try
            {
                _ = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped());
            }
            catch (ProductException)
            {
                noRepository = true;
            }

            await Assert.That(noRepository).IsTrue();
            await ControlledInit(repo);
            await File.WriteAllTextAsync(outside, "class Outside { }");
            await File.WriteAllTextAsync(Path.Combine(repo, "README.md"), "text");

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            bool outsideRejected = false;

            try
            {
                _ = engine.Check([outside], false);
            }
            catch (ProductException)
            {
                outsideRejected = true;
            }

            await Assert.That(outsideRejected).IsTrue();

            bool unsupportedRejected = false;

            try
            {
                _ = engine.Check(["README.md"], false);
            }
            catch (ProductException)
            {
                unsupportedRejected = true;
            }

            await Assert.That(unsupportedRejected).IsTrue();
            await File.WriteAllTextAsync(Path.Combine(repo, "Loose.cs"), "class Loose { }");

            bool projectRejected = false;

            try
            {
                _ = engine.Check(["Loose.cs"], false);
            }
            catch (ProductException)
            {
                projectRejected = true;
            }

            await Assert.That(projectRejected).IsTrue();
        }
        finally
        {
            if (File.Exists(outside)) { File.Delete(outside); }

            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task SummaryRuleCoversRequiredSymbolsAndExcludesOtherCategories()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.cs"),
                """
                using System;
                public class Sample
                {
                    public Sample() { }
                    public void Missing() { void Local() { } }
                    public int MissingProperty { get; }
                    public int field;
                    public event Action? Event;
                    public static Sample operator +(Sample a, Sample b) => a;
                    public int WithAccessor { get; set; }
                    public record PositionalRecord(int Value);
                    public interface IContract { void Explicit(); }
                    public sealed class ExplicitImplementation : IContract { void IContract.Explicit() { } }
                    /// <summary>A documented member.</summary>
                    public void Documented() { }
                }
                """
            );

            var result = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check([], false);
            string[] names = result.Findings.Where(f => f.RuleId == "docs.summary.required").Select(f => f.Symbol!).ToArray();

            await Assert.That(names.Any(n => n.Contains("Sample.Sample", StringComparison.Ordinal))).IsTrue();
            await Assert.That(names.Any(n => n.Contains("Missing(", StringComparison.Ordinal))).IsTrue();
            await Assert.That(names.Any(n => n.Contains("MissingProperty", StringComparison.Ordinal))).IsTrue();
            await Assert.That(names.Any(n => n.Contains("field", StringComparison.Ordinal))).IsFalse();
            await Assert.That(names.Any(n => n.Contains("Event", StringComparison.Ordinal))).IsFalse();

            await Assert.That(
                names.Any(
                    n => n.Contains("WithAccessor.get", StringComparison.Ordinal)
                        || n.Contains("WithAccessor.set", StringComparison.Ordinal)
                )
            ).IsFalse();

            await Assert.That(names.Any(n => n.Contains("ExplicitImplementation.Explicit", StringComparison.Ordinal))).IsFalse();
            // A public positional record property is a documentation subject: an undocumented parameter is reported by its
            // property anchor, as the docs.summary.required specification states. Measured on the real SDK with a target
            // framework, production and this in-memory fixture produce the same anchor (see the SDK interop fixture).
            await Assert.That(names.Contains("T:Sample.PositionalRecord.Value")).IsTrue();
            await Assert.That(names.Any(n => n.Contains("Documented", StringComparison.Ordinal))).IsFalse();
            await Assert.That(names.Any(n => n.Contains("Local", StringComparison.Ordinal))).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task SummaryRuleRequiresNonEmptyRoslynXmlSummaryDocumentation()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.cs"),
                """
                // <summary>This is an ordinary comment, not XML documentation.</summary>
                public class OrdinaryComment { }
                /// <summary></summary>
                public class EmptySummary { }
                /// <summary>   </summary>
                public class WhitespaceSummary { }
                /// <summary>
                /// Useful description.
                /// </summary>
                public class DocumentedSummary { }
                """
            );

            Finding[] summaries = new HygieneEngine(repo, null, null, ControlledDependencies.Bootstrapped()).Check(
                [],
                false
            ).Findings.Where(
                f => f.RuleId == "docs.summary.required"
            ).ToArray();

            await Assert.That(summaries.Any(f => f.Symbol == "OrdinaryComment")).IsTrue();
            await Assert.That(summaries.Any(f => f.Symbol == "EmptySummary")).IsTrue();
            await Assert.That(summaries.Any(f => f.Symbol == "WhitespaceSummary")).IsTrue();
            await Assert.That(summaries.Any(f => f.Symbol == "DocumentedSummary")).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task FingerprintsKeepRelevantIdentityAndMarkChangedOccurrencesStale()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\" />"
            );

            string file = Path.Combine(repo, "src", "Sample.cs");

            await File.WriteAllTextAsync(file, "public class Sample { public void Run() { } }");

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());

            Finding summary = engine.Check([], false).Findings.Single(
                f => f.RuleId == "docs.summary.required" && f.Symbol!.Contains("Run", StringComparison.Ordinal)
            );

            IgnoreDecision decision = engine.Ignore(summary.Id, "Reviewed missing summary");

            await File.WriteAllTextAsync(file, "public class Sample { public   void Run() { } }");
            await Assert.That(engine.Check([], false).IgnoredCount).IsEqualTo(1);
            await File.WriteAllTextAsync(file, "public class Sample { public void Walk() { } }");

            CheckResult changed = engine.Check([], false);

            await Assert.That(changed.IgnoredCount).IsEqualTo(0);

            await Assert.That(
                changed.Findings.Any(
                    f => f.RuleId == "docs.summary.required" && f.Symbol!.Contains("Walk", StringComparison.Ordinal)
                )
            ).IsTrue();

            await Assert.That(engine.ListIgnores([]).Single(x => x.Id == decision.Id).State).IsEqualTo("stale");
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task SummaryIgnoreSurvivesSymbolMovement()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\" />"
            );

            string file = Path.Combine(repo, "src", "Sample.cs");

            await File.WriteAllTextAsync(file, "public class Sample { public void Run() { } }");

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());

            Finding method = engine.Check([], false).Findings.Single(
                f => f.RuleId == "docs.summary.required" && f.Symbol!.Contains("Run", StringComparison.Ordinal)
            );

            engine.Ignore(method.Id, "Reviewed missing summary");
            engine.SetRule("docs.summary.required", false);
            await Assert.That(engine.ListIgnores([]).Single().State).IsEqualTo("active");
            engine.SetRule("docs.summary.required", true);
            await File.WriteAllTextAsync(file, "\n\npublic class Sample { public void Run() { } }");
            await Assert.That(engine.Check([], false).IgnoredCount).IsEqualTo(1);
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task IgnoreRejectsSourceChangedSinceTheFindingRun()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-test-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await ControlledInit(repo);

            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\" />"
            );

            string file = Path.Combine(repo, "src", "Sample.cs");

            await File.WriteAllTextAsync(file, "public class Sample { }");

            HygieneEngine engine = new(repo, null, null, ControlledDependencies.Bootstrapped());
            Finding finding = engine.Check([], false).Findings.Single(f => f.RuleId == "docs.summary.required");

            await File.WriteAllTextAsync(file, "public class Renamed { }");

            bool rejected = false;

            try
            {
                engine.Ignore(finding.Handle, "stale");
            }
            catch (ProductException)
            {
                rejected = true;
            }

            await Assert.That(rejected).IsTrue();
            await Assert.That(File.Exists(Path.Combine(repo, ".hygiene", "decisions.json"))).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    [Test]
    [Category("Unit")]
    public async Task ProfileAnalysisReportsOnlyTheConflictingConfigurationFromTypedEvaluation()
    {
        // Independently specified effective evaluation: Release overrides AnalysisLevel, Debug keeps the profile value.
        string repo = ControlledDependencies.CreateRepository("profile-typed");

        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "src"));

            string project = Path.Combine(repo, "src", "App.csproj");
            string source = Path.Combine(repo, "src", "Api.cs");

            await File.WriteAllTextAsync(
                project,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            await File.WriteAllTextAsync(source, "public class Api { }\n");

            ProjectEvaluator evaluate = (_, configuration) => new EffectiveEvaluation(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["AnalysisLevel"] = configuration == "Release" ? "none" : "11",
                    ["EnableNETAnalyzers"] = "true",
                    ["EnforceCodeStyleInBuild"] = "true",
                    ["ManagePackageVersionsCentrally"] = "false",
                },
                new Dictionary<string, IReadOnlyList<EvaluatedItem>>(StringComparer.Ordinal)
                {
                    ["Compile"] = [new EvaluatedItem("Api.cs", source, project)],
                }
            );

            _ = new ProfileManager(repo, null, evaluate).Bootstrap();

            IReadOnlyList<ProfileFinding> findings = new ProfileManager(repo, null, evaluate).Analyze();

            string[] mismatches = findings.Where(f => f.Message.Contains("AnalysisLevel", StringComparison.Ordinal)).Select(
                f => f.Message
            ).ToArray();

            await Assert.That(mismatches.Length).IsEqualTo(1);
            await Assert.That(mismatches[0]).Contains("must be 11 for Release (found 'none')");
            await Assert.That(findings.Any(f => f.Message.Contains("for Debug", StringComparison.Ordinal))).IsFalse();
        }
        finally
        {
            DeleteTree(repo);
        }
    }

    private static async Task ControlledInit(string dir)
    {
        Directory.CreateDirectory(Path.Combine(dir, ".git"));
        _ = new ProfileManager(dir, null, ControlledDependencies.Bootstrapped().EffectiveFor(dir)).Bootstrap();
        await Task.CompletedTask;
    }

    private static Task<int> ControlledInitExitCode(string dir)
    {
        // Mirrors the original exit-code helper: a repository root only, without profile bootstrap.
        Directory.CreateDirectory(Path.Combine(dir, ".git"));
        return Task.FromResult(0);
    }

    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, true);
    }
}
