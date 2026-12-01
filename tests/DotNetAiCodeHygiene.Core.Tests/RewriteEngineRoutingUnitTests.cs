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
            ProductException error = Assert.Throws<ProductException>(
                () => new RewriteEngine(root).Rewrite("normalize", ["--changed"])
            );

            await Assert.That(error.Message).IsEqualTo("Target does not exist: --changed");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
