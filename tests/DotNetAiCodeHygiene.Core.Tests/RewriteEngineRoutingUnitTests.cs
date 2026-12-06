using DotNetAiCodeHygiene.Core;
using DotNetAiWorkbench.Autoformat.Core;
using TUnit.Core;

namespace DotNetAiCodeHygiene.Core.Tests;

/// <summary>
/// Autoformat's own explicit-file validation at the Hygiene boundary, without an SDK: a token that is not an existing supported source
/// file (such as a removed switch forwarded as a path) is rejected during target resolution, before any formatter process runs.
/// </summary>
[Category("Unit")]
public sealed class RewriteEngineRoutingUnitTests
{
    [Test]
    public async Task UnsupportedExplicitFileIsRejectedBeforeAnyFormatterRuns()
    {
        string root = ControlledDependencies.CreateRepository("hygiene-rewrite-routing");
        try
        {
            ProductException error = Assert.Throws<ProductException>(() => new RewriteEngine(root).Rewrite("normalize", ["--changed"]));
            await Assert.That(error.Message).IsEqualTo("Target does not exist: --changed");
        }
        finally { Directory.Delete(root, true); }
    }

    [Test]
    public async Task LegacyCSharpOnlyRewriteNeverMutatesAnAdoptedBiomeSourceSelectedBesideCSharp()
    {
        // The Hygiene adapter keeps the legacy C#-only lifecycle (no clean checkpoint, no Biome phase): an adopted Biome source must stay byte-identical.
        string root = ControlledDependencies.CreateRepository("hygiene-legacy-biome-boundary");
        try
        {
            BiomePolicy.Initialize(root);
            string source = Path.Combine(root, "app.ts");
            File.WriteAllText(source, "let value = 1;\n");
            string before = await File.ReadAllTextAsync(source);

            try
            {
                new RewriteEngine(root).Rewrite("normalize", ["app.ts"]);
            }
            catch (ProductException)
            {
                // A refusal of the explicit Biome path by the C#-only lifecycle is acceptable; the source bytes are the invariant.
            }

            await Assert.That(await File.ReadAllTextAsync(source)).IsEqualTo(before);
        }
        finally { Directory.Delete(root, true); }
    }
}
