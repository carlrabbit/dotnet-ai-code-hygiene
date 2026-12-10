using System.Text;
using System.Text.Json;
using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>Retained documentation semantics and the mechanical signals of the review rules, on controlled projects with independently stated expectations.</summary>
[Category("Unit")]
public sealed class RuleBehaviorTests
{
    private static Finding[] Findings(string source, string ruleId)
    {
        using Scenario scenario = Scenario.Create(source);

        return scenario.Full(ruleId).Findings.ToArray();
    }

    [Test]
    public async Task DelegateIndexerAndTypeParameterScopeAreCorrect()
    {
        const string wrongOwnership = """
            /// <summary>Callback type.</summary>
            /// <typeparam name="T">Callback state.</typeparam>
            /// <param name="state">The callback state.</param>
            public delegate void Callback<T>(T state);
            /// <summary>Generic container.</summary>
            /// <typeparam name="T">The container value type.</typeparam>
            public class Container<T>
            {
                /// <summary>Gets an item.</summary>
                /// <param name="index">The item index.</param>
                /// <value>The selected item.</value>
                public T this[int index] => default!;
                /// <summary>Maps a value.</summary>
                /// <typeparam name="U">The output type.</typeparam>
                /// <param name="value">The source value.</param>
                /// <returns>The mapped value.</returns>
                public U Map<U>(int value) => default!;
                /// <summary>Wrong type parameter ownership.</summary>
                /// <typeparam name="T">This belongs to the containing type.</typeparam>
                public void Wrong() { }
            }

            """;

        Finding[] structural = Findings(wrongOwnership, "docs.xml.consistent");

        await Assert.That(structural.Length).IsEqualTo(1);
        await Assert.That(structural[0].Message).Contains("declaration type parameter");

        const string validReferences = """
            /// <summary>Generic container.</summary>
            /// <typeparam name="T">The container value type.</typeparam>
            public class Container<T>
            {
                /// <summary>Maps <typeparamref name="T"/> to <typeparamref name="U"/>.</summary>
                /// <typeparam name="U">The output type.</typeparam>
                /// <param name="value">The source value.</param>
                /// <returns>The mapped value.</returns>
                public U Map<U>(int value) => default!;
            }

            """;

        await Assert.That(Findings(validReferences, "docs.xml.consistent")).IsEmpty();
    }

    [Test]
    public async Task OptionalDocumentationAndDeclarationElementsArePresenceBased()
    {
        const string source = """
            /// <summary>Container summary.</summary>
            /// <typeparam name="T">The containing type argument.</typeparam>
            public class Container<T>
            {
                /// <summary>Maps a value.</summary>
                /// <typeparam name="U">The method type argument.</typeparam>
                /// <typeparam name="U">Duplicate.</typeparam>
                /// <typeparam name="T">Not declared on this method.</typeparam>
                /// <param name="value">The value.</param>
                /// <param name="orphan">Orphan.</param>
                /// <param name="value">Duplicate.</param>
                public U Map<U>(int value, int other) => default!;

                /// <summary>Has empty documentation tags.</summary>
                /// <typeparam name="V"></typeparam>
                /// <param name="target"></param>
                public T Empty<V>(int target) => default!;
            }

            """;

        using Scenario scenario = Scenario.Create(source);
        Finding[] all = scenario.Full("docs.xml.consistent", "docs.summary.required").Findings.ToArray();
        Finding[] structural = all.Where(finding => finding.RuleId == "docs.xml.consistent").ToArray();

        await Assert.That(
            all.Any(
                finding => finding.RuleId == "docs.summary.required"
                    && finding.Symbol!.Contains("other", StringComparison.Ordinal)
            )
        ).IsFalse();

        await Assert.That(
            structural.Any(finding => finding.Message.Contains("Duplicate <param>", StringComparison.Ordinal))
        ).IsTrue();

        await Assert.That(
            structural.Any(finding => finding.Message.Contains("Duplicate <typeparam>", StringComparison.Ordinal))
        ).IsTrue();

        await Assert.That(
            structural.Any(finding => finding.Message.Contains("declaration parameter", StringComparison.Ordinal))
        ).IsTrue();

        await Assert.That(
            structural.Any(finding => finding.Message.Contains("declaration type parameter", StringComparison.Ordinal))
        ).IsTrue();

        await Assert.That(structural.Any(finding => finding.Message == "<param name=\"target\"> must contain prose.")).IsTrue();
        await Assert.That(structural.Any(finding => finding.Message == "<typeparam name=\"V\"> must contain prose.")).IsTrue();
    }

    [Test]
    public async Task InvalidInlineReferencesAreRejectedWhileEnclosingTypeParametersAreInScope()
    {
        const string source = """
            /// <summary>Container summary.</summary>
            /// <typeparam name="T">The containing type argument.</typeparam>
            public class Container<T>
            {
                /// <summary>Maps <typeparamref name="T"/> using <paramref name="missing"/>.</summary>
                /// <typeparam name="U">The method type argument.</typeparam>
                /// <param name="value">The value.</param>
                /// <returns>The mapped value.</returns>
                public U Map<U>(int value) => default!;
                /// <summary>Missing <paramref/> name.</summary>
                public void MissingName() { }
                /// <summary>Missing <typeparamref name="Lost"/>.</summary>
                public void Invalid() { }
            }

            """;

        Finding[] references = Findings(source, "docs.xml.consistent").Where(
            finding => finding.Message.Contains("must reference", StringComparison.Ordinal)
        ).ToArray();

        await Assert.That(references.Length).IsEqualTo(3);
        await Assert.That(references.Count(finding => finding.Observation == "missing name")).IsEqualTo(1);
    }

    [Test]
    public async Task PresentReturnsValuesAndExceptionsAreValidatedWithoutCompletenessRules()
    {
        const string source = """
            /// <summary>A valid container.</summary>
            public class Api
            {
                /// <summary>A void operation.</summary>
                /// <returns>Invalid return documentation.</returns>
                public void Run() { }
                /// <summary>A non-empty result.</summary>
                /// <returns></returns>
                public int Get() => 1;
                /// <summary>Gets a value.</summary>
                /// <value>Invalid on a method.</value>
                public int MethodValue() => 1;
                /// <summary>A valid property.</summary>
                /// <value>The value.</value>
                public int Value => 1;
                /// <summary>Throws a documented exception.</summary>
                /// <exception cref="System.Exception">A failure.</exception>
                public void Throws() { }
                /// <summary>Invalid exception target.</summary>
                /// <exception cref="System.String">Not an exception.</exception>
                public void BadThrows() { }
                /// <summary>No optional tags needed.</summary>
                public int UndocumentedReturn() => 0;
            }

            """;

        Finding[] structural = Findings(source, "docs.xml.consistent");

        await Assert.That(structural.Length).IsEqualTo(4);

        foreach (string expected in new[] {
            "value-returning callable",
            "must contain prose",
            "property or indexer",
            "exception type"
        })
        {
            await Assert.That(structural.Any(finding => finding.Message.Contains(expected, StringComparison.Ordinal))).IsTrue();
        }
    }

    [Test]
    public async Task InlineSentenceBoundariesAndPermissiveElementsAreEnforcedPrecisely()
    {
        const string source = """
            /// <summary>Returns a <see cref="System.String"/>.</summary>
            public class Punctuated { }
            /// <summary>Returns a <see cref="System.String"/></summary>
            public class Unpunctuated { }
            /// <summary>A valid summary.</summary>
            /// <example>an example without a period</example>
            /// <custom>custom prose</custom>
            public class Permissive { }

            """;

        Finding[] sentences = Findings(source, "docs.text.sentence");

        await Assert.That(sentences.Length).IsEqualTo(1);
        await Assert.That(sentences[0].Symbol!).Contains("Unpunctuated");
    }

    [Test]
    public async Task SummaryPopulationUsesOnlyLocalSummaryCarriersAndNestedInheritdocDoesNotExemptAMissingSummary()
    {
        const string source = """
            /// <summary>Concrete container purpose.</summary>
            /// <typeparam name="T">The element type.</typeparam>
            /// <param name="Value">The stored domain value.</param>
            public record Container<T>(T Value);
            /// <inheritdoc/>
            public class Inherited { }
            /// <summary>A callable operation.</summary>
            /// <param name="optional">This is optional parameter prose.</param>
            public class Api { public void Run(int optional) { } }
            /// <remarks><inheritdoc/></remarks>
            public class NestedInheritdoc { }

            """;

        using Scenario scenario = Scenario.Create(source);
        ScanResult result = scenario.Full("docs.summary.quality.review", "docs.summary.required");
        string[] subjects = result.Candidates.Select(candidate => candidate.Item.Symbol).ToArray();

        await Assert.That(subjects.Any(name => name.Contains("Container", StringComparison.Ordinal))).IsTrue();
        await Assert.That(subjects.Any(name => name.Contains("Value", StringComparison.Ordinal))).IsTrue();
        await Assert.That(subjects.Any(name => name.Contains("Inherited", StringComparison.Ordinal))).IsFalse();
        await Assert.That(subjects.Any(name => name.Contains("optional", StringComparison.Ordinal))).IsFalse();

        await Assert.That(
            result.Findings.Any(finding => finding.Symbol!.Contains("NestedInheritdoc", StringComparison.Ordinal))
        ).IsTrue();
    }

    private const string Rich = """
        using System.IO;
        using System.Threading;
        using System.Threading.Tasks;
        namespace Xunit { public sealed class FactAttribute : System.Attribute { } public static class Assert { public static void Equal(int a, int b) { } } }
        public interface IClock { long Now(); }
        public sealed class FakeClock : IClock { public long Now() => 1; }
        public sealed class InputDto { public string? Name { get; set; } }
        public class Service
        {
            private int version;
            private string configOptions = "";
            private int current;
            public Service(CancellationToken token) { }
            public int Parse(string text)
            {
                try { return System.Text.Json.JsonSerializer.Deserialize<InputDto>(text)!.Name!.Length; }
                catch (System.Exception) { return -1; }
            }
            public void Reconfigure(int next, string options) { version = next; configOptions = options; }
            public async Task<int> SelectAsync(Task<int> pending) { current = await pending; return current; }
            public long Stamp() { using var stream = new MemoryStream(); return stream.Length; }
            public object Make(System.Type type) => System.Activator.CreateInstance(type)!;
            public int Forward(int value) => Local(value);
            private int Local(int value) => value;
            // keeps the clock deterministic for retries
            public long Time() => new FakeClock().Now();
        }
        public class ServiceTests
        {
            [Xunit.Fact]
            public void ParsesTheName() { var clock = new FakeClock(); Xunit.Assert.Equal((int)clock.Now(), 1); }
        }

        """;

    [Test]
    public async Task EveryRetainedRuleFamilyDiscoversItsMechanicalSignalOnTheRichFixture()
    {
        using Scenario scenario = Scenario.Create(Rich);
        ScanResult result = scenario.Full();

        string[] Subjects(string rule) =>
            result.Candidates.Where(candidate => candidate.RuleId == rule).Select(candidate => candidate.Item.Symbol).ToArray();

        await Assert.That(Subjects("behavior.error.contract").Length).IsGreaterThan(0);

        await Assert.That(
            Subjects("behavior.validation.boundary").Any(symbol => symbol.Contains("Parse", StringComparison.Ordinal))
        ).IsTrue();

        await Assert.That(
            Subjects("behavior.state.consistency").Any(
                symbol => symbol.Contains("SelectAsync", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(
            Subjects("behavior.resource.ownership").Any(symbol => symbol.Contains("Stamp", StringComparison.Ordinal))
        ).IsTrue();

        await Assert.That(
            Subjects("architecture.authority.uniqueness").Any(
                symbol => symbol.Contains("Reconfigure", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(
            Subjects("architecture.lifecycle.binding").Any(
                symbol => symbol.Contains("Service", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(
            Subjects("architecture.mechanism.explicitness").Any(
                symbol => symbol.Contains("CreateInstance", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(
            Subjects("architecture.indirection.value").Any(
                symbol => symbol.Contains("Forward", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(
            Subjects("architecture.abstraction.necessity").Any(
                symbol => symbol.Contains("IClock", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(
            Subjects("architecture.responsibility.cohesion").Any(
                symbol => symbol.Contains("Service", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(Subjects("architecture.boundary.ownership").Length).IsGreaterThan(0);

        await Assert.That(
            Subjects("tests.assertion.effectiveness").Any(
                symbol => symbol.Contains("ParsesTheName", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(
            Subjects("tests.isolation.coupling").Any(
                symbol => symbol.Contains("ParsesTheName", StringComparison.Ordinal)
            )
        ).IsTrue();

        await Assert.That(Subjects("tests.change-contract.coverage").Length).IsGreaterThan(0);
        await Assert.That(Subjects("comments.intent.review").Length).IsEqualTo(1);
        await Assert.That(Subjects("docs.summary.quality.review")).IsEmpty();
        await Assert.That(result.Findings.Any(finding => finding.RuleId == "docs.summary.required")).IsTrue();

        await Assert.That(
            result.Candidates.All(
                candidate => candidate.Questions.Count > 0
                    && candidate.Item.LocalityReason == RuleContext.FullScanReason
            )
        ).IsTrue();
    }

    [Test]
    public async Task CandidateEvidenceIsBoundedPerCandidateButNeverInNumber()
    {
        string methods = string.Concat(
            Enumerable.Range(1, 30).Select(
                index =>
                    $"    public int Go{index}(int v) => Step{index}(v);\n    private int Step{index}(int v) {{ return v; /* {new string(
                        'é',
                        2_000
                    )} */ }}\n"
            )
        );

        using Scenario scenario = Scenario.Create("public class Big\n{\n" + methods + "}\n");
        ScanResult result = scenario.Full("architecture.indirection.value");

        await Assert.That(result.Candidates.Count).IsEqualTo(30);

        foreach (ReviewCandidate candidate in result.Candidates)
        {
            await Assert.That(candidate.Item.Evidence!.Count).IsLessThanOrEqualTo(8);
            await Assert.That(JsonSerializer.SerializeToUtf8Bytes(candidate.Item).Length).IsLessThanOrEqualTo(24_000);
        }
    }
}
