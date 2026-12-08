using DotNetAiWorkbench.Autoformat.Core;
using Microsoft.CodeAnalysis.Diagnostics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// M0049 F02: the finite C# effective-preference inventory, table-driven in process over the same entries the seed writes. The real MSBuildWorkspace
/// provider route is covered by the workspace fixture tests; this class proves the predicate itself for every entry.
/// </summary>
public sealed class CSharpCompatibilityContractTests
{
    [Test]
    public async Task EveryInventoryEntryAcceptsItsSeededValueAndRejectsAContradictionWithItsRuleAndExpectedValue()
    {
        foreach (CSharpCompatibility.Entry entry in CSharpCompatibility.Inventory)
        {
            if (entry.Key == "indent_size") { continue; } // covered by the tab and width table below
            string seeded = entry.Accepted[0];
            IReadOnlyList<CSharpCompatibility.Conflict> compatible = CSharpCompatibility.Find([("ok.cs", Options(entry.Key, seeded))]);
            await Assert.That(compatible.Count).IsEqualTo(0);

            string contradiction = entry.Accepted[0] == "true" ? "false" : entry.Accepted[0] == "false" ? "true" : "bogus";
            IReadOnlyList<CSharpCompatibility.Conflict> conflicts = CSharpCompatibility.Find([("bad.cs", Options(entry.Key, contradiction + ":warning"))]);
            await Assert.That(conflicts.Count).IsEqualTo(1);
            await Assert.That(conflicts[0].Key).IsEqualTo(entry.Key);
            await Assert.That(conflicts[0].Path).IsEqualTo("bad.cs");
            await Assert.That(conflicts[0].Expected).IsEqualTo(seeded);
            await Assert.That(conflicts[0].Protects).IsEqualTo(entry.Protects);
            string? message = CSharpCompatibility.Message(conflicts);
            await Assert.That(message!).Contains(entry.Key + "=" + contradiction + ":warning".Replace(":warning", string.Empty));
            await Assert.That(message!).Contains("expected " + seeded);
            await Assert.That(message!).Contains("e.g. bad.cs");
        }
    }

    [Test]
    public async Task AcceptedAlternativeVocabularyIsCompatibleAndAbsentOrUnsetIsNotAConflict()
    {
        foreach (CSharpCompatibility.Entry entry in CSharpCompatibility.Inventory)
        {
            foreach (string accepted in entry.Accepted)
            {
                await Assert.That(CSharpCompatibility.Find([("alt.cs", Options(entry.Key, accepted))]).Count).IsEqualTo(0);
            }

            await Assert.That(CSharpCompatibility.Find([("absent.cs", Options())]).Count).IsEqualTo(0);
            await Assert.That(CSharpCompatibility.Find([("unset.cs", Options(entry.Key, "unset"))]).Count).IsEqualTo(0);
        }
    }

    [Test]
    public async Task SeverityComparisonIgnoresTheSuffixAndTheValueComparisonIsCaseInsensitive()
    {
        await Assert.That(CSharpCompatibility.Find([("s.cs", Options("csharp_style_var_elsewhere", "FALSE:error"))]).Count).IsEqualTo(0);
        await Assert.That(CSharpCompatibility.Find([("s.cs", Options("csharp_style_var_elsewhere", "True:suggestion"))]).Count).IsEqualTo(1);
    }

    [Test]
    public async Task IndentSizeTabResolvesThroughTheEffectiveTabWidthAndInvalidValuesConflict()
    {
        await Assert.That(CSharpCompatibility.Find([("t.cs", Options(("indent_size", "tab"), ("tab_width", "4")))]).Count).IsEqualTo(0);
        await Assert.That(CSharpCompatibility.Find([("t.cs", Options(("indent_size", "tab"), ("tab_width", "2")))]).Count).IsEqualTo(1);
        await Assert.That(CSharpCompatibility.Find([("t.cs", Options(("indent_size", "tab")))]).Count).IsEqualTo(1);
        await Assert.That(CSharpCompatibility.Find([("t.cs", Options(("indent_size", "2")))]).Count).IsEqualTo(1);
        await Assert.That(CSharpCompatibility.Find([("t.cs", Options(("indent_size", "4")))]).Count).IsEqualTo(0);
        await Assert.That(CSharpCompatibility.Find([("t.cs", Options(("indent_style", "tab")))]).Count).IsEqualTo(1);
    }

    [Test]
    public async Task ConflictsAreOrderedByPathThenKeyAndGroupedDeterministically()
    {
        IReadOnlyList<CSharpCompatibility.Conflict> conflicts = CSharpCompatibility.Find(
        [
            ("z.cs", Options(("csharp_style_var_elsewhere", "true"), ("indent_size", "2"))),
            ("a.cs", Options(("csharp_style_var_elsewhere", "true"))),
        ]);
        await Assert.That(string.Join("|", conflicts.Select(conflict => conflict.Path + ":" + conflict.Key)))
            .IsEqualTo("a.cs:csharp_style_var_elsewhere|z.cs:csharp_style_var_elsewhere|z.cs:indent_size");
        string? message = CSharpCompatibility.Message(conflicts);
        await Assert.That(message!).Contains("csharp_style_var_elsewhere=true (expected false; modernization.var-style), 2 files, e.g. a.cs");
        await Assert.That(CSharpCompatibility.Message([])).IsNull();
    }

    private static FakeOptions Options(string key, string value) => new(new Dictionary<string, string>(StringComparer.Ordinal) { [key] = value });

    private static FakeOptions Options(params (string Key, string Value)[] values) => new(values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));

    private static FakeOptions Options() => new(new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>A minimal effective-option source backed by a dictionary; absent keys are unset.</summary>
    private sealed class FakeOptions(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            if (values.TryGetValue(key, out string? found)) { value = found; return true; }
            value = string.Empty;
            return false;
        }
    }
}
