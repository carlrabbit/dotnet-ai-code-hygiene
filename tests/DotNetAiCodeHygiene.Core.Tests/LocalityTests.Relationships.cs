using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>Cross-file relationship, deletion, occurrence and relationship-fact locality (M0052 C1), on compact in-memory projects.</summary>
public sealed partial class LocalityTests
{
    private const string AbstractionRule = "architecture.abstraction.necessity";

    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    private static readonly string Contracts = Lf(
        """
        public interface IExisting { void A(); }
        public interface INew { void B(); }
        public interface IUnrelated { void C(); }

        """
    );

    private static readonly string OldWorker = Lf(
        """
        public class Worker : IExisting
        {
            public void A() { }
            public void B() { }
        }

        """
    );

    private static Scenario WorkerScenario(string worker, string workerPath = "src/Worker.cs") =>
        Scenario.Create(
            new ScenarioProject(
                "src/App.csproj",
                new Dictionary<string, string> { ["src/Contracts.cs"] = Contracts, [workerPath] = worker }
            )
        );

    [Test]
    public async Task AddedBaseListEntryAdmitsOnlyTheAddedAbstractionAnchoredAtTheImplementation()
    {
        using Scenario scenario = WorkerScenario(OldWorker.Replace("Worker : IExisting", "Worker : IExisting, INew"));

        ScanResult delta = scenario.Delta(Scenario.Set(scenario.Modify("src/Worker.cs", OldWorker)), AbstractionRule);
        ReviewItem item = delta.Candidates.Single().Item;

        await Assert.That(item.Symbol).IsEqualTo("INew");
        await Assert.That(item.Path).IsEqualTo("src/Worker.cs");
        await Assert.That(item.Line).IsEqualTo(1);
        await Assert.That(item.PrimaryAnchor!.Relation).IsEqualTo("changed-implementation-relationship");
        await Assert.That(item.LocalityReason).Contains("relationship added");

        await Assert.That(
            item.RelatedAnchors!.Any(
                anchor => anchor.Path == "src/Contracts.cs"
                    && anchor.Relation == "compiler-resolved-abstraction-declaration"
                    && anchor.Symbol == "INew"
            )
        ).IsTrue();
    }

    [Test]
    public async Task RemovedBaseListEntryAdmitsOnlyTheRemovedAbstractionWithARemovalReason()
    {
        string old = OldWorker.Replace("Worker : IExisting", "Worker : IExisting, INew");
        using Scenario scenario = WorkerScenario(OldWorker);

        ReviewItem item = scenario.Delta(Scenario.Set(scenario.Modify("src/Worker.cs", old)), AbstractionRule).Candidates.Single().Item;

        await Assert.That(item.Symbol).IsEqualTo("INew");
        await Assert.That(item.Path).IsEqualTo("src/Worker.cs");
        await Assert.That(item.LocalityReason).Contains("relationship removed");
    }

    [Test]
    public async Task ImplementationBodyEditAloneAdmitsNoAbstraction()
    {
        using Scenario scenario = WorkerScenario(
            OldWorker.Replace("public void A() { }", "public void A() { int x = 1; }")
        );

        await Assert.That(
            scenario.Delta(Scenario.Set(scenario.Modify("src/Worker.cs", OldWorker)), AbstractionRule).Candidates
        ).IsEmpty();
    }

    [Test]
    public async Task DeletedImplementationAdmitsItsSurvivingAbstractionsAndNotAnUnrelatedOne()
    {
        string old = OldWorker.Replace("Worker : IExisting", "Worker : IExisting, INew");

        using Scenario scenario = Scenario.Create(
            new ScenarioProject("src/App.csproj", new Dictionary<string, string> { ["src/Contracts.cs"] = Contracts })
        );

        ScanResult delta = scenario.Delta(Scenario.Set(Scenario.Delete("src/Worker.cs", old)), AbstractionRule);

        await Assert.That(delta.Candidates.Select(candidate => candidate.Item.Symbol).Order().ToArray()).IsEquivalentTo(
            new[] { "IExisting", "INew" }
        );

        foreach (ReviewCandidate candidate in delta.Candidates)
        {
            await Assert.That(candidate.Item.Path).IsEqualTo("src/Contracts.cs");

            await Assert.That(candidate.Item.PrimaryAnchor!.Relation).IsEqualTo(
                "surviving-abstraction-of-removed-relationship"
            );

            await Assert.That(candidate.Item.LocalityReason).Contains("deleted file src/Worker.cs");
        }
    }

    [Test]
    public async Task RenamedImplementationFileKeepsItsRelationshipAndAdmitsNothing()
    {
        using Scenario scenario = WorkerScenario(OldWorker, "src/Renamed.cs");

        ScanResult delta = scenario.Delta(
            Scenario.Set(Scenario.Delete("src/Worker.cs", OldWorker), scenario.Added("src/Renamed.cs").Files.Single()),
            AbstractionRule
        );

        await Assert.That(delta.Candidates).IsEmpty();
    }

    [Test]
    public async Task SameNamedInterfacesInTwoProjectsAreAdmittedOnlyThroughTheProjectOfTheChangedImplementation()
    {
        const string contract = "public interface IFoo { void Go(); }\n";
        const string oldImplementation = "public class Impl { public void Go() { } }\n";
        string current = oldImplementation.Replace("Impl {", "Impl : IFoo {");

        using Scenario scenario = Scenario.Create(
            new ScenarioProject(
                "src/A/A.csproj",
                new Dictionary<string, string> { ["src/A/IFoo.cs"] = contract, ["src/A/Impl.cs"] = current }
            ),
            new ScenarioProject(
                "src/B/B.csproj",
                new Dictionary<string, string> { ["src/B/IFoo.cs"] = contract, ["src/B/Impl.cs"] = oldImplementation }
            )
        );

        ReviewItem item = scenario.Delta(
            Scenario.Set(scenario.Modify("src/A/Impl.cs", oldImplementation)),
            AbstractionRule
        ).Candidates.Single().Item;

        await Assert.That(item.PrimaryAnchor!.Project).IsEqualTo("src/A/A.csproj");

        await Assert.That(
            item.RelatedAnchors!.Any(anchor => anchor.Project == "src/A/A.csproj" && anchor.Path == "src/A/IFoo.cs")
        ).IsTrue();

        await Assert.That(item.RelatedAnchors!.Any(anchor => anchor.Path == "src/B/IFoo.cs")).IsFalse();

        // Deleting the implementation in project A resolves in A's context and does not touch B's interface of the same name.
        using Scenario deleted = Scenario.Create(
            new ScenarioProject("src/A/A.csproj", new Dictionary<string, string> { ["src/A/IFoo.cs"] = contract }),
            new ScenarioProject("src/B/B.csproj", new Dictionary<string, string> { ["src/B/IFoo.cs"] = contract })
        );

        ReviewItem survivor = deleted.Delta(
            Scenario.Set(Scenario.Delete("src/A/Impl.cs", "public class Impl : IFoo { public void Go() { } }\n")),
            AbstractionRule
        ).Candidates.Single().Item;

        await Assert.That(survivor.Path).IsEqualTo("src/A/IFoo.cs");
    }

    [Test]
    public async Task PartialImplementationPartThatChangedItsBaseListAnchorsTheAddedAbstraction()
    {
        const string partA = "public partial class Worker\n{\n    public void A() { }\n}\n";
        const string oldPartB = "public partial class Worker : IExisting\n{\n    public void B() { }\n}\n";

        using Scenario scenario = Scenario.Create(
            new ScenarioProject(
                "src/App.csproj",
                new Dictionary<string, string>
                {
                    ["src/Contracts.cs"] = Contracts,
                    ["src/Worker.A.cs"] = partA,
                    ["src/Worker.B.cs"] = oldPartB.Replace("IExisting", "IExisting, INew")
                }
            )
        );

        ReviewItem item = scenario.Delta(Scenario.Set(scenario.Modify("src/Worker.B.cs", oldPartB)), AbstractionRule).Candidates.Single().Item;

        await Assert.That(item.Symbol).IsEqualTo("INew");
        await Assert.That(item.Path).IsEqualTo("src/Worker.B.cs");
    }

    [Test]
    public async Task DeletionOnlyDeltaThroughTheScannerLoadsProjectsAndIsNeitherCompleteNorEmptyByDefault()
    {
        string old = OldWorker.Replace("Worker : IExisting", "Worker : IExisting, INew");

        using Scenario scenario = Scenario.Create(
            new ScenarioProject("src/App.csproj", new Dictionary<string, string> { ["src/Contracts.cs"] = Contracts })
        );

        string patch = "diff --git a/src/Worker.cs b/src/Worker.cs\ndeleted file mode 100644\n--- a/src/Worker.cs\n+++ /dev/null\n@@ -1,5 +0,0 @@\n"
            + string.Concat(old.TrimEnd('\n').Split('\n').Select(line => "-" + line + "\n"));

        GitCommandRunner git = (_, arguments) =>
            arguments[0] == "rev-parse"
                ? new(0, "0123456789abcdef0123456789abcdef01234567\n", "")
                : arguments.Contains("--raw")
                    ? new(0, ":100644 000000 aaaaaaa 0000000 D\0src/Worker.cs\0", "")
                    : arguments.Contains("--unified=0")
                        ? new(0, patch, "")
                        : new(0, "", "");

        ScanResult result = new HygieneScanner(
            scenario.Root,
            null,
            scenario.Dependencies() with
            {
                Git = git
            }
        ).Check(
            "HEAD",
            [AbstractionRule]
        );

        await Assert.That(result.Complete).IsTrue();
        await Assert.That(result.Notes.Any(note => note.Contains("no project was loaded", StringComparison.Ordinal))).IsFalse();

        await Assert.That(result.Candidates.Select(candidate => candidate.Item.Symbol).Order().ToArray()).IsEquivalentTo(
            new[] { "IExisting", "INew" }
        );
    }

    [Test]
    public async Task UnchangedForwarderIsSelectedByAChangedCalleeContractInAnotherFileAndAnchoredAtTheChange()
    {
        const string forwarders = "public class Forwarders\n{\n    public int Forward(int v) => Target.Helper(v);\n    public int Unrelated(int v) => Target.Other(v);\n}\n";
        const string oldTarget = "public static class Target\n{\n    public static int Helper(int v) { return v; }\n    public static int Other(int v) { return v; }\n}\n";
        const string rule = "architecture.indirection.value";

        using (Scenario contract = Scenario.Create(
            new ScenarioProject(
                "src/App.csproj",
                new Dictionary<string, string>
                {
                    ["src/A.cs"] = forwarders,
                    ["src/B.cs"] = oldTarget.Replace("Helper(int v)", "Helper(int v, int extra = 0)")
                }
            )
        ))
        {
            ReviewItem item = contract.Delta(Scenario.Set(contract.Modify("src/B.cs", oldTarget)), rule).Candidates.Single().Item;

            await Assert.That(item.Symbol).Contains("Forward");
            await Assert.That(item.Path).IsEqualTo("src/A.cs");
            await Assert.That(item.PrimaryAnchor!.Path).IsEqualTo("src/B.cs");
            await Assert.That(item.PrimaryAnchor.Relation).IsEqualTo("changed-callee-contract");

            await Assert.That(
                item.RelatedAnchors!.Any(
                    anchor => anchor.Path == "src/A.cs" && anchor.Relation == "unchanged-forwarding-subject"
                )
            ).IsTrue();
        }

        using Scenario body = Scenario.Create(
            new ScenarioProject(
                "src/App.csproj",
                new Dictionary<string, string>
                {
                    ["src/A.cs"] = forwarders,
                    ["src/B.cs"] = oldTarget.Replace(
                        "return v; }\n    public static int Other",
                        "return v + 1; }\n    public static int Other"
                    )
                }
            )
        );

        await Assert.That(body.Delta(Scenario.Set(body.Modify("src/B.cs", oldTarget)), rule).Candidates).IsEmpty();
    }

    private static readonly string TwoCatches = Lf(
        """
        public class Svc
        {
            public int Run(int v)
            {
                try { return v; }
                catch (System.ArgumentException) { return -1; }
                catch (System.IOException) { return -2; }
            }
        }

        """
    );

    private const string ErrorRule = "behavior.error.contract";

    [Test]
    public async Task RemovedCatchDoesNotSelectAnIndependentSurvivingCatch()
    {
        using Scenario scenario = Scenario.Create(
            TwoCatches.Replace("    catch (System.ArgumentException) { return -1; }\n", "")
        );

        await Assert.That(scenario.Delta(scenario.Edited("src/Code.cs", TwoCatches), ErrorRule).Candidates).IsEmpty();
    }

    [Test]
    public async Task RemovedCatchSelectsTheBroaderHandlerThatNowReceivesItsFailures()
    {
        string old = TwoCatches.Replace("System.IOException", "System.Exception");

        using Scenario scenario = Scenario.Create(
            old.Replace("    catch (System.ArgumentException) { return -1; }\n", "")
        );

        ReviewItem item = scenario.Delta(scenario.Edited("src/Code.cs", old), ErrorRule).Candidates.Single().Item;

        await Assert.That(item.Line).IsEqualTo(6);
        await Assert.That(item.LocalityReason).Contains("lost a related");
    }

    [Test]
    public async Task IdenticalSecondOccurrenceIsAdmittedAtItsOwnAnchorAndReorderedOrWhitespaceEditsAreNot()
    {
        string single = Lf(
            """
            public class Svc
            {
                public int Run(int v)
                {
                    try { return v; }
                    catch (System.IOException) { return -1; }
                }
            }

            """
        );

        string duplicated = single.Replace(
            "    catch (System.IOException) { return -1; }\n",
            "    catch (System.IOException) { return -1; }\n        try { return v + 1; }\n        catch (System.IOException) { return -1; }\n"
        );

        using (Scenario scenario = Scenario.Create(duplicated))
        {
            ReviewItem added = scenario.Delta(scenario.Edited("src/Code.cs", single), ErrorRule).Candidates.Single().Item;

            await Assert.That(added.Line).IsEqualTo(8);
            await Assert.That(scenario.Full(ErrorRule).Candidates.Count).IsEqualTo(2);
        }

        string pair = Lf(
            """
            public class Svc
            {
                public int Run(int v)
                {
                    try { return v; } catch (System.IOException) { return 1; }
                    try { return v; } catch (System.ArgumentException) { return 2; }
                }
            }

            """
        );

        string swapped = pair.Replace(
            "try { return v; } catch (System.IOException) { return 1; }\n        try { return v; } catch (System.ArgumentException) { return 2; }",
            "try { return v; } catch (System.ArgumentException) { return 2; }\n        try { return v; } catch (System.IOException) { return 1; }"
        );

        using (Scenario scenario = Scenario.Create(swapped))
        {
            await Assert.That(scenario.Delta(scenario.Edited("src/Code.cs", pair), ErrorRule).Candidates).IsEmpty();
        }

        using Scenario spacing = Scenario.Create(
            pair.Replace(
                "catch (System.IOException) { return 1; }",
                "catch (System.IOException)   { return 1; } // note"
            )
        );

        await Assert.That(spacing.Delta(spacing.Edited("src/Code.cs", pair), ErrorRule).Candidates).IsEmpty();
    }

    [Test]
    public async Task RemovedReleaseSelectsOnlyTheAcquisitionOfTheSameResource()
    {
        string old = Lf(
            """
            public class Svc
            {
                public int Run()
                {
                    var a = new System.IO.MemoryStream();
                    var b = new System.IO.MemoryStream();
                    a.Dispose();
                    b.Dispose();
                    return 0;
                }
            }

            """
        );

        using Scenario scenario = Scenario.Create(old.Replace("        a.Dispose();\n", ""));
        ScanResult delta = scenario.Delta(scenario.Edited("src/Code.cs", old), "behavior.resource.ownership");

        ReviewItem item = delta.Candidates.Single().Item;

        await Assert.That(item.Line).IsEqualTo(5);
        await Assert.That(item.LocalityReason).Contains("lost a related");
    }

    [Test]
    public async Task RelationshipFamiliesAreEnumeratedOncePerCommandAndServeEveryCandidateWithItsOwnEvidence()
    {
        string contracts = string.Concat(
            Enumerable.Range(1, 3).Select(index => $"public interface I{index} {{ void M(); }}\n")
        );

        string impls = string.Concat(
            Enumerable.Range(1, 3).Select(index => $"public class Impl{index} : I{index} {{ public void M() {{ }} }}\n")
        );

        string uses = "public class Use { public I1 One; public I2 Two; public I3 Three; }\n";

        using Scenario scenario = Scenario.Create(
            new ScenarioProject(
                "src/Contracts/Contracts.csproj",
                new Dictionary<string, string> { ["src/Contracts/Contracts.cs"] = contracts }
            ),
            new ScenarioProject(
                "src/Consumer/Consumer.csproj",
                new Dictionary<string, string> { ["src/Consumer/Impls.cs"] = impls, ["src/Consumer/Use.cs"] = uses },
                ["src/Contracts/Contracts.csproj"]
            )
        );

        (ScanResult result, IReadOnlyDictionary<string, int> enumerations) = scenario.FullObserved(AbstractionRule);

        await Assert.That(
            result.Candidates.Count(
                candidate => candidate.Item.Symbol is "I1"
                    or "I2"
                    or "I3"
            )
        ).IsEqualTo(
            3
        );

        await Assert.That(enumerations["implementations"]).IsEqualTo(1);
        await Assert.That(enumerations["consumers"]).IsEqualTo(1);

        foreach (int index in new[] { 1, 2, 3 })
        {
            ReviewItem item = result.Candidates.Single(candidate => candidate.Item.Symbol == $"I{index}").Item;

            ReviewAnchor implementation = item.RelatedAnchors!.Single(
                anchor => anchor.Relation == "compiler-resolved-abstraction-implementation"
            );

            await Assert.That(implementation.Symbol).IsEqualTo($"Impl{index}");
            await Assert.That(implementation.Path).IsEqualTo("src/Consumer/Impls.cs");
            await Assert.That(implementation.Project).IsEqualTo("src/Consumer/Consumer.csproj");

            await Assert.That(
                item.RelatedAnchors!.Count(
                    anchor => anchor.Relation == "compiler-resolved-abstraction-consumer"
                        && anchor.Path == "src/Consumer/Use.cs"
                )
            ).IsGreaterThan(
                0
            );
        }
    }

    [Test]
    public async Task TestReferencesAreEnumeratedOnceAndEachProductionCandidateGetsItsOwnExactTest()
    {
        const string production = "public class Calc\n{\n    public int Add(int a, int b) => a + b;\n    public int Sub(int a, int b) => a - b;\n    public int Mul(int a, int b) => a * b;\n}\n";
        const string tests = "namespace Xunit { public sealed class FactAttribute : System.Attribute { } }\npublic class CalcTests\n{\n    [Xunit.Fact] public void AddWorks() { new Calc().Add(1, 2); }\n    [Xunit.Fact] public void SubWorks() { new Calc().Sub(1, 2); }\n}\n";

        using Scenario scenario = Scenario.Create(
            new ScenarioProject(
                "src/Prod/Prod.csproj",
                new Dictionary<string, string> { ["src/Prod/Calc.cs"] = production }
            ),
            new ScenarioProject(
                "src/Tests/Tests.csproj",
                new Dictionary<string, string> { ["src/Tests/CalcTests.cs"] = tests },
                ["src/Prod/Prod.csproj"]
            )
        );

        (ScanResult result, IReadOnlyDictionary<string, int> enumerations) = scenario.FullObserved(
            "tests.change-contract.coverage"
        );

        await Assert.That(enumerations["test-references"]).IsEqualTo(1);

        ReviewItem add = result.Candidates.Single(
            candidate => candidate.Item.Symbol.EndsWith("Calc.Add(int, int)", StringComparison.Ordinal)
        ).Item;

        ReviewItem mul = result.Candidates.Single(
            candidate => candidate.Item.Symbol.EndsWith("Calc.Mul(int, int)", StringComparison.Ordinal)
        ).Item;

        ReviewAnchor exact = add.RelatedAnchors!.Single(
            anchor => anchor.Relation == "direct-exact-changed-symbol-reference"
        );

        await Assert.That(exact.Symbol).Contains("AddWorks");
        await Assert.That(exact.Project).IsEqualTo("src/Tests/Tests.csproj");
        await Assert.That(mul.RelatedAnchors!.Any(anchor => anchor.Relation == "direct-exact-changed-symbol-reference")).IsFalse();

        await Assert.That(
            mul.RelatedAnchors!.Any(anchor => anchor.Symbol.Contains("SubWorks", StringComparison.Ordinal))
        ).IsTrue();
    }
}
