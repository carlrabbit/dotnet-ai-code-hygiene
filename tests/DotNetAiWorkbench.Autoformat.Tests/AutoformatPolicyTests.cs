using DotNetAiWorkbench.Autoformat.Core;

namespace DotNetAiWorkbench.Autoformat.Tests;

public sealed class AutoformatPolicyTests
{
    [Test]
    public async Task AbsentConfigurationIsSeededWithTheCompatibleValuesAndNoManagedMarkers()
    {
        string root = await CreateRepositoryAsync();
        try
        {
            await Assert.That(AutoformatPolicy.EnsureInitialized(root)).IsTrue();
            string seeded = await NativeText.ReadAllTextLfAsync(Path.Combine(root, ".editorconfig"));
            // The seed bytes are native: every line break is the platform newline, with no bare LF.
            string raw = await File.ReadAllTextAsync(Path.Combine(root, ".editorconfig"));
            await Assert.That(raw.StartsWith(NativeText.Convert("root = true\n\n[*.cs]\n"), StringComparison.Ordinal)).IsTrue();
            await Assert.That(raw.Contains('\n') && !raw.Replace(Environment.NewLine, string.Empty).Contains('\n')).IsTrue();
            await Assert.That(seeded).DoesNotContain("autoformat profile");
            await Assert.That(seeded).Contains("indent_size = 4");
            await Assert.That(seeded).Contains("csharp_style_var_elsewhere = false");
            await Assert.That(seeded).Contains("csharp_style_expression_bodied_methods = true");
            await Assert.That(seeded).Contains("dotnet_style_prefer_collection_expression = when_types_exactly_match");
            await Assert.That(seeded).DoesNotContain("IDE0004");
            await Assert.That(seeded).DoesNotContain("IDE0005");
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ExistingConfigurationIsPreservedByteForByteAndIsNotRewritten()
    {
        string root = await CreateRepositoryAsync();
        try
        {
            // An unrelated, historical-looking managed block, an arbitrary native glob and a conflicting value: all are the project's own content.
            const string owned = "root = true\n# autoformat profile:begin\n[*.cs]\nindent_size = 2\n# autoformat profile:end\n[{a,b}/**.cs]\ncsharp_style_var_elsewhere = true:suggestion\n";
            string config = Path.Combine(root, ".editorconfig");
            await File.WriteAllBytesAsync(config, new System.Text.UTF8Encoding(false).GetBytes(owned));

            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Ready);
            await Assert.That(await NativeText.ReadAllTextLfAsync(config)).IsEqualTo(owned);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task EmptyExistingConfigurationIsPreservedAsIs()
    {
        string root = await CreateRepositoryAsync();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            await File.WriteAllBytesAsync(config, []);

            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Ready);
            await Assert.That((await File.ReadAllBytesAsync(config)).Length).IsEqualTo(0);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task InitializationNeverEvaluatesTheProjectSoAnUnevaluableSdkProjectStillSeeds()
    {
        string root = await CreateRepositoryAsync();
        try
        {
            await NativeText.WriteAllTextAsync(Path.Combine(root, "Fixture.csproj"), "<Project Sdk=\"Missing.Sdk.That.Does.Not.Exist\">");

            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Created);
            string first = await NativeText.ReadAllTextLfAsync(Path.Combine(root, ".editorconfig"));
            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Ready);
            await Assert.That(await NativeText.ReadAllTextLfAsync(Path.Combine(root, ".editorconfig"))).IsEqualTo(first);
        }
        finally { DeleteTree(root); }
    }

    [Test]
    public async Task ConcurrentlyCreatedConfigurationIsRefusedAndNeverReplaced()
    {
        string root = await CreateRepositoryAsync();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            const string concurrent = "root = true\n# concurrent editor change\n";

            ProductException? conflict = null;
            try
            {
                _ = AutoformatPolicy.EnsureInitialized(root, () => NativeText.WriteAllText(config, concurrent));
            }
            catch (ProductException error) { conflict = error; }

            await Assert.That(conflict).IsNotNull();
            await Assert.That(conflict!.Message).Contains("created concurrently");
            await Assert.That(await NativeText.ReadAllTextLfAsync(config)).IsEqualTo(concurrent);
            await Assert.That(Directory.EnumerateFiles(root, ".editorconfig.autoformat-*.tmp").Any()).IsFalse();
        }
        finally { DeleteTree(root); }
    }

    private static async Task<string> CreateRepositoryAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "autoformat-policy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        await NativeText.WriteAllTextAsync(Path.Combine(root, "Fixture.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        await NativeText.WriteAllTextAsync(Path.Combine(root, "Fixture.cs"), "class Fixture {}\n");
        return root;
    }

    private static void DeleteTree(string root)
    {
        if (!Directory.Exists(root)) { return; }
        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) { File.SetAttributes(path, FileAttributes.Normal); }
        Directory.Delete(root, recursive: true);
    }
}
