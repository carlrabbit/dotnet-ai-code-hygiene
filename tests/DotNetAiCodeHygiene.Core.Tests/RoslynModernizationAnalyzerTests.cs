using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace DotNetAiCodeHygiene.Core.Tests;

public sealed class RoslynModernizationAnalyzerTests
{
    [Test]
    public async Task PinnedRoslynPackageExposesTheAgreedModernizationDiagnosticFamilies()
    {
        string[][] families =
        [
            ["IDE0007", "IDE0008"],
            ["IDE0021", "IDE0022", "IDE0023", "IDE0024", "IDE0025", "IDE0026", "IDE0027"],
            ["IDE0300", "IDE0301", "IDE0302", "IDE0303", "IDE0304", "IDE0305"],
            ["IDE0290"],
            ["IDE0066"],
            ["IDE0045", "IDE0046"],
            ["IDE0017"],
            ["IDE0044"],
            ["IDE0018"]
        ];

        foreach (string[] family in families)
        {
            string[] exposed = RoslynCodeStyleAnalyzers.ForDiagnostics(family)
                .SelectMany(
                    analyzer => analyzer.SupportedDiagnostics
                )
                .Select(
                    diagnostic => diagnostic.Id
                )
                .Distinct(
                    StringComparer.Ordinal
                )
                .ToArray();

            foreach (string diagnosticId in family)
            {
                await Assert.That(exposed).Contains(diagnosticId);
            }
        }
    }

    [Test]
    public async Task VarStyleDiagnosticsFollowTheProjectAnalyzerConfiguration()
    {
        string repository = Path.Combine(Path.GetTempPath(), "hygiene-var-analyzer-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repository);

        try
        {
            string projectPath = Path.Combine(repository, "Sample.csproj");
            string sourcePath = Path.Combine(repository, "Sample.cs");

            await File.WriteAllTextAsync(
                projectPath,
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                sourcePath,
                "public class Sample { public void Run() { var inferred = 1; int explicitValue = 2; } }\n"
            );

            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = false:warning\ncsharp_style_var_when_type_is_apparent = false:warning\ncsharp_style_var_elsewhere = false:warning\n"
            );

            using (var session = new RepositorySession(repository))
            {
                Project project = session.Projects.Single();
                Document document = project.Documents.Single(item => item.Name == "Sample.cs");
                SyntaxTree tree = document.GetSyntaxTreeAsync().GetAwaiter().GetResult()!;
                var options = project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GetOptions(tree);

                options.TryGetValue("csharp_style_var_for_built_in_types", out string? preference);
                await Assert.That(preference).IsEqualTo("false:warning");

                ImmutableArray<Diagnostic> diagnostics = RoslynCodeStyleAnalyzers.Analyze(
                    session.GetCompilation(project),
                    project.AnalyzerOptions,
                    "IDE0008"
                );

                await Assert.That(
                    diagnostics.Any(diagnostic => diagnostic.Id == "IDE0008" && diagnostic.Location.SourceTree == tree)
                ).IsTrue();

                Diagnostic candidate = diagnostics.Single(
                    diagnostic => diagnostic.Id == "IDE0008" && diagnostic.Location.SourceTree == tree
                );
                RoslynCodeFixPreview? preview = await RoslynCodeStyleAnalyzers.PreviewCodeFixAsync(
                    document,
                    candidate,
                    CancellationToken.None
                );

                await Assert.That(preview?.Text).Contains("int inferred = 1;");
            }

            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = true:warning\ncsharp_style_var_when_type_is_apparent = true:warning\ncsharp_style_var_elsewhere = true:warning\n"
            );

            using (var session = new RepositorySession(repository))
            {
                Project project = session.Projects.Single();
                Document document = project.Documents.Single(item => item.Name == "Sample.cs");
                SyntaxTree tree = document.GetSyntaxTreeAsync().GetAwaiter().GetResult()!;
                ImmutableArray<Diagnostic> diagnostics = RoslynCodeStyleAnalyzers.Analyze(
                    session.GetCompilation(project),
                    project.AnalyzerOptions,
                    "IDE0007"
                );

                await Assert.That(
                    diagnostics.Any(diagnostic => diagnostic.Id == "IDE0007" && diagnostic.Location.SourceTree == tree)
                ).IsTrue();

                Diagnostic candidate = diagnostics.Single(
                    diagnostic => diagnostic.Id == "IDE0007" && diagnostic.Location.SourceTree == tree
                );
                RoslynCodeFixPreview? preview = await RoslynCodeStyleAnalyzers.PreviewCodeFixAsync(
                    document,
                    candidate,
                    CancellationToken.None
                );

                await Assert.That(preview?.Text).Contains("var explicitValue = 2;");
            }
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task VarStyleCandidatesGroupByFileAndKeepOccurrencePreviewsIndependent()
    {
        string repository = Path.Combine(Path.GetTempPath(), "hygiene-var-candidates-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Sample { public void Run() { var first = 1; var second = 2; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = false:warning\ncsharp_style_var_when_type_is_apparent = false:warning\ncsharp_style_var_elsewhere = false:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            Compilation compilation = session.GetCompilation(project);
            IReadOnlyList<VarStyleFileGroup> first = VarStyleCandidatePopulation.Build(
                project,
                compilation,
                CancellationToken.None
            );
            IReadOnlyList<VarStyleFileGroup> second = VarStyleCandidatePopulation.Build(
                project,
                compilation,
                CancellationToken.None
            );

            await Assert.That(first).Count().IsEqualTo(1);

            VarStyleFileGroup group = first.Single();

            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(2);
            await Assert.That(group.Occurrences).Count().IsEqualTo(2);
            await Assert.That(group.RemainingOccurrences).IsEqualTo(0);
            await Assert.That(
                group.Occurrences.Select(candidate => candidate.Id).Distinct(StringComparer.Ordinal).Count()
            ).IsEqualTo(
                2
            );
            await Assert.That(
                group.Occurrences.All(candidate => candidate.PreviewDocument.Contains("int ", StringComparison.Ordinal))
            ).IsTrue();
            await Assert.That(second.Single().Occurrences.Select(candidate => candidate.Id))
                .IsEquivalentTo(
                    group.Occurrences.Select(candidate => candidate.Id)
                );
            await Assert.That(
                group.Occurrences.All(candidate => candidate.Question == VarStyleCandidatePopulation.Question)
            ).IsTrue();
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task ExpressionBodyCandidatesGroupByTypeAndIncludeTypeContext()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-expression-body-candidates-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Sample { public int First() { return 1; } public int Second() { return 2; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_expression_bodied_methods = when_on_single_line:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            IReadOnlyList<ExpressionBodyTypeGroup> groups = ExpressionBodyCandidatePopulation.Build(
                project,
                session.GetCompilation(project),
                CancellationToken.None
            );

            await Assert.That(groups).Count().IsEqualTo(1);

            ExpressionBodyTypeGroup group = groups.Single();

            await Assert.That(group.TypeName).IsEqualTo("Sample");
            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(2);
            await Assert.That(group.Occurrences).Count().IsEqualTo(2);
            await Assert.That(
                group.Occurrences.All(candidate => candidate.Context.Contains("class Sample", StringComparison.Ordinal))
            ).IsTrue();
            await Assert.That(
                group.Occurrences.All(candidate => candidate.PreviewDocument.Contains("=>", StringComparison.Ordinal))
            ).IsTrue();
            await Assert.That(
                group.Occurrences.Select(candidate => candidate.Id).Distinct(StringComparer.Ordinal).Count()
            ).IsEqualTo(
                2
            );
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task CollectionExpressionCandidatesGroupByFileAndIncludeConcretePreviews()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-collection-candidates-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Sample { public int[] Run() { int[] empty = System.Array.Empty<int>(); int[] values = new int[] { 1, 2 }; return values; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ndotnet_style_prefer_collection_expression = true:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            IReadOnlyList<CollectionExpressionFileGroup> groups = CollectionExpressionCandidatePopulation.Build(
                project,
                session.GetCompilation(project),
                CancellationToken.None
            );

            await Assert.That(groups).Count().IsEqualTo(1);

            CollectionExpressionFileGroup group = groups.Single();

            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(2);
            await Assert.That(group.Occurrences).Count().IsEqualTo(2);
            await Assert.That(
                group.Occurrences.Any(
                    candidate => candidate.OriginalSyntax.Contains("new int[]", StringComparison.Ordinal)
                        &&
                        candidate.Context.Contains("int[] Run()", StringComparison.Ordinal)
                        &&
                        candidate.PreviewDocument.Contains("[1, 2]", StringComparison.Ordinal)
                )
            ).IsTrue();
            await Assert.That(
                group.Occurrences.Any(
                    candidate => candidate.DiagnosticId == "IDE0301"
                        &&
                        candidate.PreviewDocument.Contains("[]", StringComparison.Ordinal)
                )
            ).IsTrue();
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task SwitchExpressionCandidatesUseMemberScopeAndIncludeBehaviorContext()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-switch-expression-candidates-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Sample { public int Run(int value) { int result; switch (value) { case 1: result = 10; break; default: result = 0; break; } return result; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_prefer_switch_expression = true:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            IReadOnlyList<SwitchExpressionMemberGroup> groups = SwitchExpressionCandidatePopulation.Build(
                project,
                session.GetCompilation(project),
                CancellationToken.None
            );

            await Assert.That(groups).Count().IsEqualTo(1);

            SwitchExpressionMemberGroup group = groups.Single();

            await Assert.That(group.Owner).Contains("Run(int)");
            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(1);
            await Assert.That(group.Occurrences.Single().Context).Contains("return result");
            await Assert.That(group.Occurrences.Single().PreviewDocument).Contains("switch");
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task ConditionalCandidatesKeepTheEnclosingMemberAndCodeFixPreview()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-conditional-candidates-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Sample { public int Run(bool flag) { if (flag) return 1; else return 0; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_prefer_conditional_expression = true:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            IReadOnlyList<ConditionalMemberGroup> groups = ConditionalCandidatePopulation.Build(
                project,
                session.GetCompilation(project),
                CancellationToken.None
            );

            await Assert.That(groups).Count().IsEqualTo(1);

            ConditionalMemberGroup group = groups.Single();

            await Assert.That(group.Owner).Contains("Run(bool)");
            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(1);
            await Assert.That(group.Occurrences.Single().PreviewDocument).Contains("?");
            await Assert.That(group.Occurrences.Single().Context).Contains("if (flag)");
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task ObjectInitializerCandidatesIncludeConstructionAndMutationContext()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-object-initializer-candidates-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Box { public int Value { get; set; } } public class Sample { public Box Run() { var box = new Box(); box.Value = 3; return box; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ndotnet_style_object_initializer = true:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            IReadOnlyList<ObjectInitializerMemberGroup> groups = ObjectInitializerCandidatePopulation.Build(
                project,
                session.GetCompilation(project),
                CancellationToken.None
            );

            await Assert.That(groups).Count().IsEqualTo(1);

            ObjectInitializerMemberGroup group = groups.Single();

            await Assert.That(group.Owner).Contains("Run()");
            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(1);
            await Assert.That(group.Occurrences.Single().Context).Contains("box.Value = 3");
            await Assert.That(group.Occurrences.Single().PreviewDocument).Contains("Value = 3");
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task PrimaryConstructorCandidatesGroupTheTypeAndIncludePartialContext()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-primary-constructor-candidates-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public partial class Sample { private readonly int value; public Sample(int value) { this.value = value; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.Part.cs"),
                "public partial class Sample { public int Value => value; }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_prefer_primary_constructors = true:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            IReadOnlyList<PrimaryConstructorTypeGroup> groups = PrimaryConstructorCandidatePopulation.Build(
                project,
                session.GetCompilation(project),
                CancellationToken.None
            );

            await Assert.That(groups).Count().IsEqualTo(1);

            PrimaryConstructorTypeGroup group = groups.Single();

            await Assert.That(group.TypeName).IsEqualTo("Sample");
            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(1);
            await Assert.That(group.Occurrences.Single().Context).Contains("Value => value");
            await Assert.That(group.Occurrences.Single().PreviewDocument).Contains("Sample(int value)");
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task ReadonlyFieldCandidatesIncludeTypeAssignmentAndUseContext()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-readonly-field-candidates-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Sample { private int value; public Sample(int value) { this.value = value; } public int Get() => this.value; }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ndotnet_style_readonly_field = true:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            IReadOnlyList<ReadonlyFieldTypeGroup> groups = ReadonlyFieldCandidatePopulation.Build(
                project,
                session.GetCompilation(project),
                CancellationToken.None
            );

            await Assert.That(groups).Count().IsEqualTo(1);

            ReadonlyFieldTypeGroup group = groups.Single();

            await Assert.That(group.TypeName).IsEqualTo("Sample");
            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(1);
            await Assert.That(group.Occurrences.Single().Context).Contains("this.value = value");
            await Assert.That(group.Occurrences.Single().PreviewDocument).Contains("readonly int value");
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task InlineDeclarationCandidatesAreLimitedToIde0018AndKeepMethodContext()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-inline-declaration-candidates-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Sample { public int Run(string text) { int parsed; if (int.TryParse(text, out parsed)) return parsed; return 0; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_inlined_variable_declaration = true:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            IReadOnlyList<InlineDeclarationMemberGroup> groups = InlineDeclarationCandidatePopulation.Build(
                project,
                session.GetCompilation(project),
                CancellationToken.None
            );

            await Assert.That(groups).Count().IsEqualTo(1);

            InlineDeclarationMemberGroup group = groups.Single();

            await Assert.That(group.Owner).Contains("Run(string)");
            await Assert.That(group.TotalEligibleOccurrences).IsEqualTo(1);
            await Assert.That(group.Occurrences.Single().OriginalSyntax).Contains("int parsed");
            await Assert.That(group.Occurrences.Single().PreviewDocument).Contains("out int parsed");
            await Assert.That(group.Occurrences.Single().Question).Contains("not general variable merging");
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task CheckPublishesOccurrenceBearingModernizationBatchesThroughSharedSelector()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-modernization-check-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Sample { public int First() { return 1; } public int Map(int value) { int result; switch (value) { case 1: result = 10; break; default: result = 0; break; } return result; } public int Run() { var first = 1; var second = 2; return first + second; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = false:warning\ncsharp_style_var_when_type_is_apparent = false:warning\ncsharp_style_var_elsewhere = false:warning\ncsharp_style_expression_bodied_methods = when_on_single_line:warning\ncsharp_style_prefer_switch_expression = true:warning\n"
            );

            using (var git = Process.Start(
                new ProcessStartInfo("git", "init -q") { WorkingDirectory = repository, UseShellExecute = false }
            ))
            {
                await git!.WaitForExitAsync();
                await Assert.That(git.ExitCode).IsEqualTo(0);
            }

            HygieneEngine engine = new(repository);

            engine.Bootstrap();

            CheckResult result = engine.Check(["Sample.cs"], changed: false, applyIgnores: false, publishLatest: false);

            ReviewBatch[] modernization = result.ReviewBatches.Where(
                batch => batch.RuleId.StartsWith("modernization.", StringComparison.Ordinal)
            ).ToArray();
            ReviewBatch[] established = result.ReviewBatches.Where(
                batch => !batch.RuleId.StartsWith("modernization.", StringComparison.Ordinal)
            ).ToArray();

            await Assert.That(modernization.Sum(batch => batch.SampleCount)).IsLessThanOrEqualTo(5);
            await Assert.That(established.Length).IsEqualTo(17);
            await Assert.That(established.Sum(batch => batch.SampleCount)).IsLessThanOrEqualTo(10);

            string[] eligibleRuleIds = modernization.Where(batch => batch.PopulationCount > 0).Select(
                batch => batch.RuleId
            ).ToArray();

            await Assert.That(eligibleRuleIds.Length).IsGreaterThanOrEqualTo(2);
            await Assert.That(eligibleRuleIds.Contains("modernization.var-style", StringComparer.Ordinal)).IsTrue();
            await Assert.That(eligibleRuleIds.Contains("modernization.switch-expression", StringComparer.Ordinal)).IsTrue();

            ReviewBatch varBatch = modernization.Single(batch => batch.RuleId == "modernization.var-style");

            await Assert.That(varBatch.PopulationCount).IsEqualTo(1);
            await Assert.That(varBatch.SampleCount).IsEqualTo(1);
            await Assert.That(varBatch.Escalation.Command).Contains("source-local suppression");
            await Assert.That(varBatch.Items.Single().Occurrences).Count().IsEqualTo(2);
            await Assert.That(
                varBatch.Items.Single().Occurrences!.All(
                    occurrence => occurrence.Preview.Contains("int ", StringComparison.Ordinal)
                )
            ).IsTrue();
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task ModernizationVerdictsCannotBecomeDurableAcceptance()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-modernization-decisions-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            string sourcePath = Path.Combine(repository, "Sample.cs");

            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                sourcePath,
                "public class Sample { public void Run() { var first = 1; var second = 2; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = false:warning\ncsharp_style_var_when_type_is_apparent = false:warning\ncsharp_style_var_elsewhere = false:warning\n"
            );

            using (var git = Process.Start(
                new ProcessStartInfo("git", "init -q") { WorkingDirectory = repository, UseShellExecute = false }
            ))
            {
                await git!.WaitForExitAsync();
                await Assert.That(git.ExitCode).IsEqualTo(0);
            }

            HygieneEngine engine = new(repository);

            engine.Bootstrap();

            CheckResult checkedResult = engine.Check(["Sample.cs"], changed: false, applyIgnores: false);
            ReviewBatch batch = checkedResult.ReviewBatches.Single(item => item.RuleId == "modernization.var-style");
            ReviewItem package = batch.Items.Single();
            string firstId = package.Occurrences![0].Id;
            string secondId = package.Occurrences[1].Id;
            string originalSource = await File.ReadAllTextAsync(sourcePath);

            await Assert.That(() => engine.RecordModernizationDecision(batch.Handle, firstId, "retain"))
                .Throws<ProductException>().WithMessageContaining(
                    "no longer durable acceptance"
                );
            await Assert.That(() => engine.RecordModernizationDecision(batch.Handle, secondId, "uncertain"))
                .Throws<ProductException>().WithMessageContaining(
                    "source-local suppression"
                );
            await Assert.That(await File.ReadAllTextAsync(sourcePath)).IsEqualTo(originalSource);
            await Assert.That(() => engine.AcceptReview(batch.Handle, [package.Id])).Throws<ProductException>()
                .WithMessageContaining(
                    "item-level review acceptance is not valid"
                );
            await Assert.That(() => engine.ExpandReview(batch.Handle)).Throws<ProductException>()
                .WithMessageContaining(
                    "remain bounded by the shared review budget"
                );
            await Assert.That(() => engine.CreateReviewHandoff(batch.Handle)).Throws<ProductException>()
                .WithMessageContaining(
                    "remain bounded by the shared review budget"
                );

            await Assert.That(
                File.Exists(Path.Combine(repository, ".hygiene", ".state", "modernization-decisions.json"))
            ).IsFalse();

            await File.WriteAllTextAsync(
                sourcePath,
                "public class Sample { public void Run() { var first = 1; var second = 2; System.Console.WriteLine(first); } }\n"
            );
            await Assert.That(() => engine.RecordModernizationDecision(batch.Handle, secondId, "desirable"))
                .Throws<ProductException>().WithMessageContaining(
                    "no longer durable acceptance"
                );
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task NormalPackagesReportOccurrenceRemainderWhileExhaustiveAuditInventoriesAll()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-modernization-occurrence-cap-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            string declarations = string.Join(
                " ",
                Enumerable.Range(0, 13).Select(index => $"var value{index} = {index};")
            );

            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                $"public class Sample {{ public void Run() {{ {declarations} }} }}\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = false:warning\ncsharp_style_var_when_type_is_apparent = false:warning\ncsharp_style_var_elsewhere = false:warning\n"
            );

            using (var git = Process.Start(
                new ProcessStartInfo("git", "init -q") { WorkingDirectory = repository, UseShellExecute = false }
            ))
            {
                await git!.WaitForExitAsync();
                await Assert.That(git.ExitCode).IsEqualTo(0);
            }

            HygieneEngine engine = new(repository);

            engine.Bootstrap();

            ReviewBatch normal = engine.Check(["Sample.cs"], changed: false, applyIgnores: false, publishLatest: false)
                .ReviewBatches.Single(
                    batch => batch.RuleId == "modernization.var-style"
                );
            ReviewItem selected = normal.Items.Single();

            await Assert.That(selected.Occurrences).Count().IsEqualTo(12);
            await Assert.That(selected.OccurrencePopulationCount).IsEqualTo(13);
            await Assert.That(selected.OccurrencesRemainingCount).IsEqualTo(1);

            (CheckResult audit, _, _) = engine.CheckExhaustiveAuditSnapshot();

            ReviewItem audited = audit.ReviewBatches.Single(batch => batch.RuleId == "modernization.var-style").Items.Single();

            await Assert.That(audited.Occurrences).Count().IsEqualTo(13);
            await Assert.That(audited.OccurrencesRemainingCount).IsEqualTo(0);

            string auditDirectory = new ReadOnlyAuditEngine(repository).Start(Path.Combine(repository, "audit-report"));
            using JsonDocument inventory = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(auditDirectory, "inventory.json"))
            );
            JsonElement[] varObligations = inventory.RootElement.GetProperty("obligations").EnumerateArray()
                .Where(
                    obligation => obligation.GetProperty("ruleId").GetString() == "modernization.var-style"
                ).ToArray();

            await Assert.That(varObligations.Length).IsEqualTo(13);
            await Assert.That(
                varObligations.Select(obligation => obligation.GetProperty("subjectId").GetString()).Distinct(
                    StringComparer.Ordinal
                ).Count()
            ).IsEqualTo(
                13
            );
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task ExhaustiveAuditWorkIncludesSourceForEveryPartialTypeOccurrence()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-modernization-partial-audit-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public partial class Sample { public int First() { return 1; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.Part.cs"),
                "public partial class Sample { public int Second() { return 2; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_expression_bodied_methods = when_on_single_line:warning\n"
            );

            using (var git = Process.Start(
                new ProcessStartInfo("git", "init -q") { WorkingDirectory = repository, UseShellExecute = false }
            ))
            {
                await git!.WaitForExitAsync();
                await Assert.That(git.ExitCode).IsEqualTo(0);
            }

            new HygieneEngine(repository).Bootstrap();

            ReadOnlyAuditEngine audit = new(repository);
            string reportDirectory = audit.Start(Path.Combine(repository, "audit-report"));
            AuditNextWork work = audit.Next(reportDirectory);
            AuditWorkItem[] occurrences = work.Items.Where(item => item.RuleId == "modernization.expression-body").ToArray();

            await Assert.That(occurrences.Length).IsEqualTo(2);
            await Assert.That(occurrences.Select(item => item.SourcePath).Distinct(StringComparer.Ordinal).Count()).IsEqualTo(
                2
            );
            await Assert.That(
                occurrences.All(item => item.SourceContent.Contains("partial class Sample", StringComparison.Ordinal))
            ).IsTrue();
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }

    [Test]
    public async Task ModernizationFamiliesRespectDisabledAnalyzerPreferences()
    {
        string repository = Path.Combine(
            Path.GetTempPath(),
            "hygiene-modernization-disabled-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(repository);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, "Sample.cs"),
                "public class Box { public int Value { get; set; } } public class Sample { private int value; public Sample(int value) { this.value = value; } public int First() { return 1; } public int[] Items() { var items = new int[] { 1, 2 }; return items; } public int Map(int input) { var result = 0; switch (input) { case 1: result = 10; break; default: result = 0; break; } return result; } public int Conditional(bool flag) { if (flag) return 1; else return 0; } public Box Initialize() { var box = new Box(); box.Value = 3; return box; } public int Inline(string text) { var parsed = 0; if (int.TryParse(text, out parsed)) return parsed; return 0; } public int Get() { return this.value; } }\n"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repository, ".editorconfig"),
                "root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = true:warning\ncsharp_style_var_when_type_is_apparent = true:warning\ncsharp_style_var_elsewhere = true:warning\ncsharp_style_expression_bodied_methods = never:warning\ndotnet_style_prefer_collection_expression = false:warning\ncsharp_style_prefer_primary_constructors = false:warning\ncsharp_style_prefer_switch_expression = false:warning\ndotnet_style_prefer_conditional_expression_over_assignment = false:warning\ndotnet_style_prefer_conditional_expression_over_return = false:warning\ndotnet_style_object_initializer = false:warning\ndotnet_style_readonly_field = false:warning\ncsharp_style_inlined_variable_declaration = false:warning\n"
            );

            using RepositorySession session = new(repository);
            Project project = session.Projects.Single();
            Compilation compilation = session.GetCompilation(project);

            await Assert.That(VarStyleCandidatePopulation.Build(project, compilation, CancellationToken.None)).Count().IsEqualTo(
                0
            );
            await Assert.That(ExpressionBodyCandidatePopulation.Build(project, compilation, CancellationToken.None)).Count().IsEqualTo(
                0
            );
            await Assert.That(
                CollectionExpressionCandidatePopulation.Build(project, compilation, CancellationToken.None)
            ).Count().IsEqualTo(
                0
            );
            await Assert.That(PrimaryConstructorCandidatePopulation.Build(project, compilation, CancellationToken.None)).Count().IsEqualTo(
                0
            );
            await Assert.That(SwitchExpressionCandidatePopulation.Build(project, compilation, CancellationToken.None)).Count().IsEqualTo(
                0
            );
            await Assert.That(ConditionalCandidatePopulation.Build(project, compilation, CancellationToken.None)).Count().IsEqualTo(
                0
            );
            await Assert.That(ObjectInitializerCandidatePopulation.Build(project, compilation, CancellationToken.None)).Count().IsEqualTo(
                0
            );
            await Assert.That(ReadonlyFieldCandidatePopulation.Build(project, compilation, CancellationToken.None)).Count().IsEqualTo(
                0
            );
            await Assert.That(InlineDeclarationCandidatePopulation.Build(project, compilation, CancellationToken.None)).Count().IsEqualTo(
                0
            );
        }
        finally
        {
            if (Directory.Exists(repository))
            {
                Directory.Delete(repository, recursive: true);
            }
        }
    }
}
