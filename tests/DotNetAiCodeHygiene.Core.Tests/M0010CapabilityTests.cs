using DotNetAiCodeHygiene.Core;
using DotNetAiWorkbench.Autoformat.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

[Category("Unit")]
public sealed class M0010CapabilityTests
{
    [Test]
    public async Task MechanicalRewriteRulesAreNotPresentedAsExecutablePerRuleRewriters()
    {
        foreach (Rule rule in RuleCatalog.All)
        {
            await Assert.That(rule.FormatRemediate).IsFalse();
            await Assert.That(rule.NormalizeRemediate).IsFalse();
        }

        await Assert.That(RuleCatalog.All.Any(rule => rule.Id == "modernization.source-exception")).IsTrue();
        await Assert.That(RuleCatalog.All.Any(rule => rule.Id.StartsWith("style.", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task SDKFormatterUsesFixedApprovedDiagnosticInventory()
    {
        string[] expected = ["IDE0011", "IDE0036", "IDE0040", "IDE0090", "IDE0034", "IDE0037"];
        await Assert.That(AutoformatPolicy.ApprovedDiagnostics).IsEquivalentTo(expected);
    }
}
