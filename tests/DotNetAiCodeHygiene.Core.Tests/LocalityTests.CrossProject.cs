using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>Cross-project relationship locality, qualified relationship identity and project-isolated relationship evidence (M0052 C2).</summary>
public sealed partial class LocalityTests
{
    private const string BoundaryRule = "architecture.boundary.ownership";

    private static ScenarioProject Project(
        string file,
        IReadOnlyDictionary<string, string> sources,
        string? assemblyName = null,
        params string[] references
    ) =>
        new(file, sources, references, AssemblyName: assemblyName);

    private const string Provider = "namespace P\n{\n    public static class Api\n    {\n        public static int Work(int v) { return v; }\n        public static int Other(int v) { return v; }\n    }\n}\n";
    private const string WorkConsumer = "using P;\n\npublic class UsesWork\n{\n    internal int Go(int v) => Api.Work(v);\n}\n";
    private const string OtherConsumer = "using P;\n\npublic class UsesOther\n{\n    internal int Go(int v) => Api.Other(v);\n}\n";

    private static Scenario ProviderConsumer(string provider) =>
        Scenario.Create(
            Project(
                "src/Provider/Provider.csproj",
                new Dictionary<string, string> { ["src/Provider/Api.cs"] = provider }
            ),
            Project(
                "src/Consumer/Consumer.csproj",
                new Dictionary<string, string>
                {
                    ["src/Consumer/UsesWork.cs"] = WorkConsumer,
                    ["src/Consumer/UsesOther.cs"] = OtherConsumer
                },
                null,
                "src/Provider/Provider.csproj"
            )
        );

    [Test]
    public async Task UnchangedConsumerInAnotherProjectIsSelectedByAChangedProviderContractAndAnchoredAtTheProvider()
    {
        using Scenario scenario = ProviderConsumer(Provider.Replace("Work(int v)", "Work(int v, int extra = 0)"));

        ScanResult result = scenario.Delta(Scenario.Set(scenario.Modify("src/Provider/Api.cs", Provider)), BoundaryRule);

        ReviewItem item = result.Candidates.Select(candidate => candidate.Item).Single(
            item => item.Path == "src/Consumer/UsesWork.cs"
        );

        await Assert.That(item.PrimaryAnchor!.Path).IsEqualTo("src/Provider/Api.cs");
        await Assert.That(item.PrimaryAnchor.Project).IsEqualTo("src/Provider/Provider.csproj");
        await Assert.That(item.PrimaryAnchor.Relation).IsEqualTo("changed-provider-contract");

        await Assert.That(
            item.RelatedAnchors!.Any(
                anchor => anchor.Project == "src/Consumer/Consumer.csproj"
                    && anchor.Path == "src/Consumer/UsesWork.cs"
                    && anchor.Relation == "unchanged-consumer-subject"
            )
        ).IsTrue();

        await Assert.That(result.Candidates.Any(candidate => candidate.Item.Path == "src/Consumer/UsesOther.cs")).IsFalse();
    }

    [Test]
    public async Task ProviderBodyOnlyChangeSelectsNoUnchangedConsumer()
    {
        using Scenario scenario = ProviderConsumer(
            Provider.Replace("Work(int v) { return v; }", "Work(int v) { return v + 1; }")
        );

        ScanResult result = scenario.Delta(Scenario.Set(scenario.Modify("src/Provider/Api.cs", Provider)), BoundaryRule);

        await Assert.That(
            result.Candidates.Any(
                candidate => candidate.Item.Path.StartsWith("src/Consumer/", StringComparison.Ordinal)
            )
        ).IsFalse();
    }

    private const string Store = "namespace Contracts\n{\n    public interface IStore { void S(); }\n}\n";

    [Test]
    public async Task RemovedAndAddedSameNamedImplementationsInDifferentNamespacesAreNotTreatedAsAMove()
    {
        const string oldWorker = "namespace ComponentA\n{\n    public class Worker : Contracts.IStore { public void S() { } }\n}\n";
        const string workerA = "namespace ComponentA\n{\n    public class Worker { public void S() { } }\n}\n";
        const string workerB = "namespace ComponentB\n{\n    public class Worker : Contracts.IStore { public void S() { } }\n}\n";

        using Scenario scenario = Scenario.Create(
            Project(
                "src/App.csproj",
                new Dictionary<string, string>
                {
                    ["src/Store.cs"] = Store,
                    ["src/A.cs"] = workerA,
                    ["src/B.cs"] = workerB
                }
            )
        );

        ReviewItem item = scenario.Delta(
            Scenario.Set(scenario.Modify("src/A.cs", oldWorker), scenario.Add("src/B.cs")),
            AbstractionRule
        ).Candidates.Single().Item;

        string[] reasons = (item.LocalityReason ?? "").Split("; ");

        await Assert.That(reasons.Any(reason => reason.Contains("added: Worker now lists", StringComparison.Ordinal))).IsTrue();

        await Assert.That(
            reasons.Any(reason => reason.Contains("removed: Worker no longer lists", StringComparison.Ordinal))
        ).IsTrue();
    }

    [Test]
    public async Task SameNamedImplementationOfAnotherNamespaceDoesNotSuppressADeletedImplementationsRemoval()
    {
        const string deleted = "namespace ComponentA\n{\n    public class Worker : Contracts.IStore { public void S() { } }\n}\n";
        const string survivor = "namespace ComponentB\n{\n    public class Worker : Contracts.IStore { public void S() { } }\n}\n";

        using Scenario scenario = Scenario.Create(
            Project(
                "src/App.csproj",
                new Dictionary<string, string> { ["src/Store.cs"] = Store, ["src/B.cs"] = survivor }
            )
        );

        ReviewItem item = scenario.Delta(Scenario.Set(Scenario.Delete("src/A.cs", deleted)), AbstractionRule).Candidates.Single().Item;

        await Assert.That(item.Path).IsEqualTo("src/Store.cs");
        await Assert.That(item.PrimaryAnchor!.Relation).IsEqualTo("surviving-abstraction-of-removed-relationship");
        await Assert.That(item.LocalityReason).Contains("Worker in deleted file src/A.cs");

        // The identical type (same namespace, name and project) surviving elsewhere is a genuine move and admits nothing.
        using Scenario moved = Scenario.Create(
            Project(
                "src/App.csproj",
                new Dictionary<string, string> { ["src/Store.cs"] = Store, ["src/Moved.cs"] = deleted }
            )
        );

        await Assert.That(moved.Delta(Scenario.Set(Scenario.Delete("src/A.cs", deleted)), AbstractionRule).Candidates).IsEmpty();
    }

    [Test]
    public async Task DeletedQualifiedBaseEntryResolvesTheNamedAbstractionAndNeverAnUnrelatedSameNamedOne()
    {
        const string unrelated = "namespace Other\n{\n    public interface IStore { void Z(); }\n}\n";
        const string deleted = "namespace Svc\n{\n    public class Worker : Contracts.IStore { public void S() { } }\n}\n";

        using Scenario local = Scenario.Create(
            Project(
                "src/App.csproj",
                new Dictionary<string, string> { ["src/Store.cs"] = Store, ["src/Other.cs"] = unrelated }
            )
        );

        ScanResult localResult = local.Delta(Scenario.Set(Scenario.Delete("src/Worker.cs", deleted)), AbstractionRule);

        await Assert.That(localResult.Candidates.Select(candidate => candidate.Item.Path).ToArray()).IsEquivalentTo(
            ["src/Store.cs"]
        );

        await Assert.That(localResult.Notes.Any(note => note.Contains("ambiguous", StringComparison.Ordinal))).IsFalse();

        // The explicitly qualified target is in a referenced project while the referencing project declares an unrelated IStore.
        using Scenario referenced = Scenario.Create(
            Project("src/Lib/Lib.csproj", new Dictionary<string, string> { ["src/Lib/Store.cs"] = Store }),
            Project(
                "src/App/App.csproj",
                new Dictionary<string, string> {
                    ["src/App/Other.cs"] = unrelated.Replace("namespace Other", "namespace Svc")
                },
                null,
                "src/Lib/Lib.csproj"
            )
        );

        ReviewItem item = referenced.Delta(Scenario.Set(Scenario.Delete("src/App/Worker.cs", deleted)), AbstractionRule).Candidates.Single().Item;

        await Assert.That(item.Path).IsEqualTo("src/Lib/Store.cs");
        await Assert.That(item.PrimaryAnchor!.Project).IsEqualTo("src/Lib/Lib.csproj");
    }

    [Test]
    public async Task DeletedBaseEntryThatDoesNotBindIsDisclosedAndInventsNoRelationship()
    {
        const string deleted = "namespace Svc\n{\n    public class Worker : Missing.IStore { public void S() { } }\n}\n";

        using Scenario scenario = Scenario.Create(
            Project("src/App.csproj", new Dictionary<string, string> { ["src/Store.cs"] = Store })
        );

        ScanResult result = scenario.Delta(Scenario.Set(Scenario.Delete("src/Worker.cs", deleted)), AbstractionRule);

        await Assert.That(result.Candidates).IsEmpty();
        await Assert.That(result.Notes.Any(note => note.Contains("does not bind", StringComparison.Ordinal))).IsTrue();
    }

    private const string Foo = "namespace N\n{\n    public interface IFoo { void Go(); }\n}\n";

    [Test]
    public async Task IndependentProjectsWithTheSameAssemblyNameAndSymbolKeepTheirOwnRelationshipEvidence()
    {
        using Scenario scenario = Scenario.Create(
            Project(
                "src/P1/P1.csproj",
                new Dictionary<string, string>
                {
                    ["src/P1/IFoo.cs"] = Foo.Replace("void Go();", "void Go(); void More();"),
                    ["src/P1/Impl.cs"] = "namespace C { public class Impl1 : N.IFoo { public void Go() { } public void More() { } } }\n"
                },
                "Same"
            ),
            Project(
                "src/P2/P2.csproj",
                new Dictionary<string, string>
                {
                    ["src/P2/IFoo.cs"] = Foo,
                    ["src/P2/Impl.cs"] = "namespace C { public class Impl2 : N.IFoo { public void Go() { } } }\n"
                },
                "Same"
            )
        );

        ReviewItem item = scenario.Delta(Scenario.Set(scenario.Modify("src/P1/IFoo.cs", Foo)), AbstractionRule).Candidates.Single(
            candidate => candidate.Item.Symbol == "N.IFoo"
        ).Item;

        await Assert.That(item.RelatedAnchors!.Any(anchor => anchor.Path == "src/P1/Impl.cs")).IsTrue();

        await Assert.That(
            item.RelatedAnchors!.Any(anchor => anchor.Path.StartsWith("src/P2/", StringComparison.Ordinal))
        ).IsFalse();
    }

    [Test]
    public async Task ProjectReferenceKeepsTheProvidersRelationshipEvidenceForAConsumingProject()
    {
        using Scenario scenario = Scenario.Create(
            Project(
                "src/Lib/Lib.csproj",
                new Dictionary<string, string> {
                    ["src/Lib/IFoo.cs"] = Foo.Replace("void Go();", "void Go(); void More();")
                },
                "Same"
            ),
            Project(
                "src/App/App.csproj",
                new Dictionary<string, string>
                {
                    ["src/App/Impl.cs"] = "namespace C { public class Impl : N.IFoo { public void Go() { } public void More() { } } }\n"
                },
                "Same",
                "src/Lib/Lib.csproj"
            )
        );

        ReviewItem item = scenario.Delta(Scenario.Set(scenario.Modify("src/Lib/IFoo.cs", Foo)), AbstractionRule).Candidates.Single(
            candidate => candidate.Item.Symbol == "N.IFoo"
        ).Item;

        await Assert.That(item.PrimaryAnchor!.Project).IsEqualTo("src/Lib/Lib.csproj");

        await Assert.That(
            item.RelatedAnchors!.Any(
                anchor => anchor.Path == "src/App/Impl.cs"
                    && anchor.Relation == "compiler-resolved-abstraction-implementation"
            )
        ).IsTrue();
    }

    private const string TestRule = "tests.change-contract.coverage";
    private const string Attribute = "namespace Xunit { public sealed class FactAttribute : System.Attribute { } }\n";
    private const string Service = "namespace P\n{\n    public class Service\n    {\n        public int Run(int v) { return v; }\n        public int Idle(int v) { return v; }\n    }\n}\n";

    [Test]
    public async Task DeletedTestSelectsTheSurvivingProductionContractItReferencedAndNotAnUnreferencedOne()
    {
        const string deletedTest = "using P;\n\npublic class ServiceTests\n{\n    [Xunit.Fact]\n    public void RunWorks() { var s = new Service(); s.Run(1); }\n}\n";

        using Scenario scenario = Scenario.Create(
            Project("src/Lib/Lib.csproj", new Dictionary<string, string> { ["src/Lib/Service.cs"] = Service }),
            Project(
                "src/Tests/Tests.csproj",
                new Dictionary<string, string> { ["src/Tests/Attr.cs"] = Attribute },
                null,
                "src/Lib/Lib.csproj"
            )
        );

        ScanResult result = scenario.Delta(
            Scenario.Set(Scenario.Delete("src/Tests/ServiceTests.cs", deletedTest)),
            TestRule
        );

        ReviewItem[] items = result.Candidates.Select(candidate => candidate.Item).ToArray();

        ReviewItem run = items.Single(item => item.Symbol.EndsWith("Run(int)", StringComparison.Ordinal));

        await Assert.That(run.Path).IsEqualTo("src/Lib/Service.cs");
        await Assert.That(run.PrimaryAnchor!.Relation).IsEqualTo("surviving-production-contract-of-deleted-test");
        await Assert.That(run.LocalityReason).Contains("RunWorks in src/Tests/ServiceTests.cs");
        await Assert.That(items.Any(item => item.Symbol.EndsWith("Idle(int)", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task DeletedProviderMethodIsDisclosedAsUnattributedAndInventsNoCallerRelationship()
    {
        using Scenario scenario = Scenario.Create(
            Project(
                "src/Consumer/Consumer.csproj",
                new Dictionary<string, string> { ["src/Consumer/UsesWork.cs"] = WorkConsumer }
            )
        );

        ScanResult result = scenario.Delta(Scenario.Set(Scenario.Delete("src/Provider/Api.cs", Provider)), BoundaryRule);

        await Assert.That(result.Candidates).IsEmpty();

        await Assert.That(
            result.Notes.Any(note => note.Contains("does not attribute surviving callers", StringComparison.Ordinal))
        ).IsTrue();
    }
}
