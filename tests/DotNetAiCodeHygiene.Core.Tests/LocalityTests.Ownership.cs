using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>Caller-index reuse and conservative deleted-file project ownership (M0052 C3).</summary>
public sealed partial class LocalityTests
{
    [Test]
    public async Task CallersAreEnumeratedOnceAndEachIntermediaryGetsOnlyItsOwnCompilerResolvedCallers()
    {
        const string target = "public static class Target\n{\n    public static int Work(int v) { return v; }\n}\n";
        const string lib = "public static class Lib\n{\n    public static int F1(int v) => Target.Work(v);\n    public static int F2(int v) => Target.Work(v);\n    public static int F3(int v) => Target.Work(v);\n}\n";
        const string app = "public class App\n{\n    public int A() => Lib.F1(1);\n    public int B() => Lib.F2(2);\n    public int C() => Lib.F2(3);\n}\n";
        const string other = "public class Other\n{\n    public int D() => Lib.F3(4);\n}\n";

        using Scenario scenario = Scenario.Create(
            Project(
                "src/Lib/Lib.csproj",
                new Dictionary<string, string> { ["src/Lib/Target.cs"] = target, ["src/Lib/Lib.cs"] = lib }
            ),
            Project(
                "src/App/App.csproj",
                new Dictionary<string, string> { ["src/App/App.cs"] = app },
                null,
                "src/Lib/Lib.csproj"
            ),
            Project(
                "src/Other/Other.csproj",
                new Dictionary<string, string> { ["src/Other/Other.cs"] = other },
                null,
                "src/Lib/Lib.csproj"
            )
        );

        (ScanResult result, IReadOnlyDictionary<string, int> enumerations) = scenario.FullObserved(
            "architecture.indirection.value"
        );

        await Assert.That(enumerations["callers"]).IsEqualTo(1);

        (string Method, string Project, string[] Callers)[] expected =
        [
            ("F1", "src/App/App.csproj", ["A"]),
            ("F2", "src/App/App.csproj", ["B", "C"]),
            ("F3", "src/Other/Other.csproj", ["D"])
        ];

        foreach ((string method, string project, string[] callers) in expected)
        {
            ReviewItem item = result.Candidates.Single(
                candidate => candidate.Item.Symbol.EndsWith($"Lib.{method}(int)", StringComparison.Ordinal)
            ).Item;

            ReviewAnchor[] found = item.RelatedAnchors!.Where(
                anchor => anchor.Relation == "compiler-resolved-caller-of-intermediary"
            ).ToArray();

            await Assert.That(found.Select(anchor => anchor.Symbol).Order().ToArray()).IsEquivalentTo(
                callers.Select(caller => (project.Contains("App") ? "App." : "Other.") + caller + "()").Order().ToArray()
            );

            foreach (ReviewAnchor anchor in found)
            {
                await Assert.That(anchor.Project).IsEqualTo(project);

                await Assert.That(anchor.Path).IsEqualTo(
                    project.Contains("App") ? "src/App/App.cs" : "src/Other/Other.cs"
                );
            }
        }
    }

    [Test]
    public async Task DirectOnlyRuleNeverInitializesTheCallerIndex()
    {
        using Scenario scenario = Scenario.Create(
            "public class Counter\n{\n    private int count;\n    public void Add() { count += 1; }\n}\n"
        );

        (_, IReadOnlyDictionary<string, int> enumerations) = scenario.FullObserved(
            "architecture.responsibility.cohesion"
        );

        await Assert.That(enumerations.GetValueOrDefault("callers")).IsEqualTo(0);
    }

    private const string Ambiguous = "public class Worker : IExisting\n{\n    public void A() { }\n}\n";

    private static Scenario TwoProjectsInOneDirectory() =>
        Scenario.Create(
            Project("src/Shared/A.csproj", new Dictionary<string, string> { ["src/Shared/Contracts.cs"] = Contracts }),
            Project(
                "src/Shared/B.csproj",
                new Dictionary<string, string> { ["src/Shared/Other.cs"] = "public class Unused { }\n" }
            )
        );

    [Test]
    public async Task DeletedImplementationInADirectoryOwnedByTwoProjectsIsNotAttributedAndNamesBothPlausibleProjects()
    {
        using Scenario scenario = TwoProjectsInOneDirectory();

        ScanResult result = scenario.Delta(
            Scenario.Set(Scenario.Delete("src/Shared/Worker.cs", Ambiguous)),
            AbstractionRule
        );

        await Assert.That(result.Candidates).IsEmpty();

        await Assert.That(result.Notes).Contains(
            "Deleted C# file 'src/Shared/Worker.cs' has ambiguous project ownership (directory heuristic; plausible projects: src/Shared/A.csproj, src/Shared/B.csproj); the relationships of its types was not attributed to any of them."
        );

        await Assert.That(
            result.Notes.Any(note => note.Contains("outside every loaded project", StringComparison.Ordinal))
        ).IsFalse();
    }

    [Test]
    public async Task DeletedTestInADirectoryOwnedByTwoProjectsCreatesNoGuessedProductionContractEvidence()
    {
        const string deletedTest = "using P;\n\npublic class ServiceTests\n{\n    [Xunit.Fact]\n    public void RunWorks() { var s = new Service(); s.Run(1); }\n}\n";

        using Scenario scenario = Scenario.Create(
            Project("src/Lib/Lib.csproj", new Dictionary<string, string> { ["src/Lib/Service.cs"] = Service }),
            Project(
                "src/Tests/One.csproj",
                new Dictionary<string, string> { ["src/Tests/Attr.cs"] = Attribute },
                null,
                "src/Lib/Lib.csproj"
            ),
            Project(
                "src/Tests/Two.csproj",
                new Dictionary<string, string> { ["src/Tests/Attr2.cs"] = "public class Marker { }\n" },
                null,
                "src/Lib/Lib.csproj"
            )
        );

        ScanResult result = scenario.Delta(
            Scenario.Set(Scenario.Delete("src/Tests/ServiceTests.cs", deletedTest)),
            TestRule
        );

        await Assert.That(result.Candidates).IsEmpty();

        await Assert.That(result.Notes).Contains(
            "Deleted C# file 'src/Tests/ServiceTests.cs' has ambiguous project ownership (directory heuristic; plausible projects: src/Tests/One.csproj, src/Tests/Two.csproj); the production contracts its tests referenced was not attributed to any of them."
        );
    }

    [Test]
    public async Task NestedAncestorAndDescendantProjectsBothPlausiblyOwnADeletedFileAndAttributionIsDeclined()
    {
        using Scenario scenario = Scenario.Create(
            Project("src/Outer/Outer.csproj", new Dictionary<string, string> { ["src/Outer/Contracts.cs"] = Contracts }),
            Project(
                "src/Outer/Inner/Inner.csproj",
                new Dictionary<string, string> { ["src/Outer/Inner/X.cs"] = "public class X { }\n" }
            )
        );

        ScanResult nested = scenario.Delta(
            Scenario.Set(Scenario.Delete("src/Outer/Inner/Worker.cs", Ambiguous)),
            AbstractionRule
        );

        await Assert.That(nested.Candidates).IsEmpty();

        await Assert.That(nested.Notes).Contains(
            "Deleted C# file 'src/Outer/Inner/Worker.cs' has ambiguous project ownership (directory heuristic; plausible projects: src/Outer/Inner/Inner.csproj, src/Outer/Outer.csproj); the relationships of its types was not attributed to any of them."
        );

        // A path only the outer project's directory contains has a unique plausible owner and keeps the positive attribution.
        ScanResult unique = scenario.Delta(
            Scenario.Set(Scenario.Delete("src/Outer/Worker.cs", Ambiguous)),
            AbstractionRule
        );

        ReviewItem item = unique.Candidates.Single().Item;

        await Assert.That(item.Symbol).IsEqualTo("IExisting");
        await Assert.That(item.Path).IsEqualTo("src/Outer/Contracts.cs");
        await Assert.That(unique.Notes.Any(note => note.Contains("ambiguous", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task DeletedFileOutsideEveryProjectIsDisclosedAsUnownedAndNotAsAmbiguous()
    {
        using Scenario scenario = Scenario.Create(
            Project("src/Lib/Lib.csproj", new Dictionary<string, string> { ["src/Lib/Contracts.cs"] = Contracts })
        );

        ScanResult result = scenario.Delta(
            Scenario.Set(Scenario.Delete("elsewhere/Worker.cs", Ambiguous)),
            AbstractionRule
        );

        await Assert.That(result.Candidates).IsEmpty();

        await Assert.That(result.Notes).Contains(
            "Deleted C# file 'elsewhere/Worker.cs' lies outside every loaded project; the relationships of its types could not be attributed."
        );
    }
}
