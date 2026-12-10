using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Per-rule locality of a differential scan on controlled projects. Each test states the old text, the edit and the exact
/// subject expected, so a rule that admits the whole touched file (or misses the edited subject) fails independently.
/// </summary>
[Category("Unit")]
public sealed class LocalityTests
{
    private static string[] Symbols(ScanResult result, string ruleId) =>
        result.Candidates.Where(candidate => candidate.RuleId == ruleId).Select(candidate => candidate.Item.Symbol).ToArray();

    [Test]
    public async Task DocumentationFindingsAreLimitedToTheEditedDeclaration()
    {
        const string old = "public class A { }\npublic class B { }\npublic class C { }\n";
        using Scenario scenario = Scenario.Create("public class A { }\npublic sealed class B { }\npublic class C { }\n");
        ScanResult delta = scenario.Delta(scenario.Edited("src/Code.cs", old), "docs.summary.required");
        ScanResult full = scenario.Full("docs.summary.required");

        await Assert.That(delta.Findings.Select(finding => finding.Symbol).ToArray()).IsEquivalentTo(new[] { "B" });

        await Assert.That(full.Findings.Select(finding => finding.Symbol).Order().ToArray()).IsEquivalentTo(
            new[] { "A", "B", "C" }
        );
    }

    [Test]
    public async Task BodyOnlyEditDoesNotSelectDeclarationContractReview()
    {
        const string old = "public interface IFoo { int Run(); }\npublic class Foo : IFoo { public int Run() { return 1; } }\n";

        using Scenario scenario = Scenario.Create(
            "public interface IFoo { int Run(); }\npublic class Foo : IFoo { public int Run() { return 2; } }\n"
        );

        const string rule = "architecture.abstraction.necessity";

        await Assert.That(Symbols(scenario.Delta(scenario.Edited("src/Code.cs", old), rule), rule)).IsEmpty();

        await Assert.That(
            Symbols(scenario.Full(rule), rule).Any(symbol => symbol.Contains("IFoo", StringComparison.Ordinal))
        ).IsTrue();
    }

    [Test]
    public async Task ChangedBaseListSelectsTheUnchangedAbstractionAtItsImplementation()
    {
        const string old = "public interface IFoo { int Run(); }\npublic class Foo : IFoo { public int Run() { return 1; } }\n";

        using Scenario scenario = Scenario.Create(
            "public interface IFoo { int Run(); }\npublic class Foo : IFoo, System.ICloneable { public int Run() { return 1; } }\n"
        );

        ScanResult delta = scenario.Delta(scenario.Edited("src/Code.cs", old), "architecture.abstraction.necessity");

        ReviewCandidate candidate = delta.Candidates.Single(
            c => c.Item.Symbol.Contains("IFoo", StringComparison.Ordinal)
                && !c.Item.Symbol.Contains("Run", StringComparison.Ordinal)
        );

        await Assert.That(candidate.Item.LocalityReason).Contains("base list changed (Foo)");
    }

    [Test]
    public async Task ChangedAbstractionContractIsSelectedThroughItsOwnHeaderOrMembers()
    {
        const string old = "public interface IFoo { int Run(); }\n";
        using Scenario scenario = Scenario.Create("public interface IFoo { int Run(int extra); }\n");
        ScanResult delta = scenario.Delta(scenario.Edited("src/Code.cs", old), "architecture.abstraction.necessity");

        await Assert.That(
            delta.Candidates.Any(candidate => candidate.Item.Symbol.Contains("IFoo", StringComparison.Ordinal))
        ).IsTrue();
    }

    [Test]
    public async Task FailurePathReviewIsLimitedToTheEditedCatch()
    {
        const string old = """
            public class Svc
            {
                public int First(int v) { try { return v; } catch (System.Exception) { return -1; } }
                public int Second(int v) { try { return v; } catch (System.InvalidOperationException) { return -2; } }
            }

            """;

        using Scenario scenario = Scenario.Create(old.Replace("return -2;", "return -3;"));
        ScanResult delta = scenario.Delta(scenario.Edited("src/Code.cs", old), "behavior.error.contract");

        ReviewCandidate only = delta.Candidates.Single();

        await Assert.That(only.Item.Symbol).Contains("Second");
        await Assert.That(only.Item.Line).IsEqualTo(4);
        await Assert.That(scenario.Full("behavior.error.contract").Candidates.Count).IsEqualTo(2);
    }

    [Test]
    public async Task EditOfNonSignalStatementInAnOwnerKeepsItsUnchangedCatchOutOfScope()
    {
        const string old = "public class Svc\n{\n    public int Run(int v) { try { return v; } catch (System.Exception) { return -1; } }\n}\n";
        using Scenario scenario = Scenario.Create(old.Replace("return v; }", "return v + 1; }"));

        await Assert.That(scenario.Delta(scenario.Edited("src/Code.cs", old), "behavior.error.contract").Candidates).IsEmpty();
    }

    [Test]
    public async Task RemovedSiblingSignalSelectsTheSurvivingCatchWithAnExplicitReason()
    {
        string old = """
            public class Svc
            {
                public int Run(int v)
                {
                    try { return v; }
                    catch (System.ArgumentException) { return -1; }
                    catch (System.InvalidOperationException) { return -2; }
                }
            }

            """.ReplaceLineEndings("\n");

        using Scenario scenario = Scenario.Create(
            old.Replace("    catch (System.InvalidOperationException) { return -2; }\n", "")
        );

        ScanResult delta = scenario.Delta(scenario.Edited("src/Code.cs", old), "behavior.error.contract");

        ReviewCandidate survivor = delta.Candidates.Single();

        await Assert.That(survivor.Item.Line).IsEqualTo(6);
        await Assert.That(survivor.Item.LocalityReason).Contains("lost a comparable");
    }

    [Test]
    public async Task TestContractReviewIgnoresWhitespaceAndCommentOnlyEdits()
    {
        const string old = "public class Svc\n{\n    public int Helper(int v) { return v + 1; }\n}\n";
        string commentOnly = old.Replace("{ return v + 1; }", "{ return v + 1; } // note");
        string changed = old.Replace("v + 1", "v + 2");
        const string rule = "tests.change-contract.coverage";

        using (Scenario scenario = Scenario.Create(commentOnly))
        {
            await Assert.That(scenario.Delta(scenario.Edited("src/Code.cs", old), rule).Candidates).IsEmpty();
        }

        using (Scenario scenario = Scenario.Create(changed))
        {
            ScanResult delta = scenario.Delta(scenario.Edited("src/Code.cs", old), rule);

            await Assert.That(delta.Candidates.Single().Item.Symbol).Contains("Helper");
        }
    }

    [Test]
    public async Task ForwarderIsSelectedByItsOwnEditOrByAChangedCalleeContractButNotByACalleeBodyEdit()
    {
        const string old = "public class Svc\n{\n    public int Forward(int v) => Helper(v);\n    private int Helper(int v) { return v; }\n}\n";
        const string rule = "architecture.indirection.value";

        using (Scenario body = Scenario.Create(old.Replace("return v;", "return v + 1;")))
        {
            await Assert.That(body.Delta(body.Edited("src/Code.cs", old), rule).Candidates).IsEmpty();
        }

        using (Scenario contract = Scenario.Create(old.Replace("int Helper(int v)", "int Helper(int v, int extra = 0)")))
        {
            ReviewCandidate candidate = contract.Delta(contract.Edited("src/Code.cs", old), rule).Candidates.Single();

            await Assert.That(candidate.Item.Symbol).Contains("Forward");
            await Assert.That(candidate.Item.LocalityReason).Contains("callee contract changed");
        }
    }

    [Test]
    public async Task CohesionReviewFollowsMemberShapeNotMethodBodyLiterals()
    {
        const string old = "public class Counter\n{\n    private int count;\n    public void Add() { count += 1; }\n}\n";
        const string rule = "architecture.responsibility.cohesion";

        using (Scenario literal = Scenario.Create(old.Replace("+= 1", "+= 2")))
        {
            await Assert.That(literal.Delta(literal.Edited("src/Code.cs", old), rule).Candidates).IsEmpty();
        }

        using (Scenario field = Scenario.Create(
            old.Replace("    private int count;\n", "    private int count;\n    private int total;\n")
        ))
        {
            await Assert.That(field.Delta(field.Edited("src/Code.cs", old), rule).Candidates.Single().Item.Symbol).Contains(
                "Counter"
            );
        }
    }

    [Test]
    public async Task MechanismReviewSelectsTheNewReflectionCallAndNotAnUnrelatedEdit()
    {
        const string old = "public class Loader\n{\n    public object Make(System.Type t) { return null!; }\n    public object Other() { return 1; }\n}\n";
        const string rule = "architecture.mechanism.explicitness";

        using (Scenario added = Scenario.Create(
            old.Replace("return null!;", "return System.Activator.CreateInstance(t)!;")
        ))
        {
            await Assert.That(added.Delta(added.Edited("src/Code.cs", old), rule).Candidates.Single().Item.Line).IsEqualTo(
                3
            );
        }

        using (Scenario unrelated = Scenario.Create(old.Replace("return 1;", "return 2;")))
        {
            await Assert.That(unrelated.Delta(unrelated.Edited("src/Code.cs", old), rule).Candidates).IsEmpty();
        }
    }

    [Test]
    public async Task CommentReviewFollowsTheCommentOrItsAnchoredMemberHeaderOnly()
    {
        const string old = "public class C\n{\n    // explains the retry policy\n    public int Run() { return 1; }\n    public int Other() { return 2; }\n}\n";
        const string rule = "comments.intent.review";

        using (Scenario unrelated = Scenario.Create(old.Replace("return 2;", "return 3;")))
        {
            await Assert.That(unrelated.Delta(unrelated.Edited("src/Code.cs", old), rule).Candidates).IsEmpty();
        }

        using (Scenario edited = Scenario.Create(old.Replace("retry policy", "backoff policy")))
        {
            await Assert.That(edited.Delta(edited.Edited("src/Code.cs", old), rule).Candidates.Single().Item.Line).IsEqualTo(
                3
            );
        }
    }

    [Test]
    public async Task FullAndDifferentialScansReportTheSameUnsampledCandidatesOnOneSnapshot()
    {
        string source = string.Concat(
            Enumerable.Range(1, 12).Select(
                index =>
                    $"public class K{index}\n{{\n    public int Go(int v) => Step(v);\n    private int Step(int v) => v;\n}}\n"
            )
        );

        using Scenario scenario = Scenario.Create(source);
        const string rule = "architecture.indirection.value";

        (string, int)[] Key(ScanResult result) =>
            result.Candidates.Select(candidate => (candidate.Item.Symbol, candidate.Item.Line)).Order().ToArray();

        ScanResult full = scenario.Full(rule);
        ScanResult differential = scenario.Delta(scenario.Added("src/Code.cs"), rule);

        await Assert.That(full.Candidates.Count).IsEqualTo(12);
        await Assert.That(Key(differential)).IsEquivalentTo(Key(full));
    }

    [Test]
    public async Task SameDisplayNameInTwoProjectsKeepsTwoCandidatesWithProjectQualifiedAnchors()
    {
        const string source = "public class Dup\n{\n    public int Go(int v) => Step(v);\n    private int Step(int v) => v;\n}\n";

        using Scenario scenario = Scenario.Create(
            new ScenarioProject("src/A/A.csproj", new Dictionary<string, string> { ["src/A/Dup.cs"] = source }),
            new ScenarioProject("src/B/B.csproj", new Dictionary<string, string> { ["src/B/Dup.cs"] = source })
        );

        ScanResult full = scenario.Full("architecture.indirection.value");

        await Assert.That(full.Candidates.Select(candidate => candidate.Item.PrimaryAnchor!.Project).Order().ToArray()).IsEquivalentTo(
            new[] { "src/A/A.csproj", "src/B/B.csproj" }
        );
    }

    [Test]
    public async Task GeneratedSourceIsNeverAScanSubject()
    {
        using Scenario scenario = Scenario.Create(
            new ScenarioProject(
                "src/App.csproj",
                new Dictionary<string, string>
                {
                    ["src/Plain.cs"] = "public class Plain { }\n",
                    ["src/Marked.cs"] = "// <auto-generated>\npublic class Marked { }\n",
                    ["src/Named.g.cs"] = "public class Named { }\n"
                }
            )
        );

        await Assert.That(scenario.Full("docs.summary.required").Findings.Select(finding => finding.Symbol).ToArray()).IsEquivalentTo(
            new[] { "Plain" }
        );
    }

    [Test]
    public async Task ChangedFileOutsideEveryProjectAndAPatchThatNoLongerMatchesMakeTheAnalysisIncomplete()
    {
        using Scenario scenario = Scenario.Create("public class A { }\npublic sealed class B { }\n");

        ChangeHunk hunk = new(
            new LineRange(2, 1),
            new LineRange(2, 1),
            ["public class B { }"],
            ["public class B { } // not what is on disk"]
        );

        ScanResult orphan = scenario.Delta(
            new ChangeSet("0000", [new SourceChange("src/Missing.cs", ChangeKind.Modified, [hunk])])
        );

        ScanResult stale = scenario.Delta(
            new ChangeSet("0000", [new SourceChange("src/Code.cs", ChangeKind.Modified, [hunk])]),
            "docs.summary.required"
        );

        await Assert.That(orphan.Complete).IsFalse();
        await Assert.That(orphan.IncompleteReasons.Single()).Contains("src/Missing.cs");
        await Assert.That(stale.Complete).IsFalse();
        await Assert.That(stale.IncompleteReasons.Single()).Contains("no longer matches the Git patch");
    }
}
