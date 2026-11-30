using System.Diagnostics;
using System.Text.Json;
using DotNetAiCodeHygiene.Cli;
using DotNetAiCodeHygiene.Core;
using DotNetAiCodeHygiene.Core.Tests;
using TUnit.Core;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// The one real normalization delegation: a disposable Git repository with a committed SDK project, real Autoformat rewriting
/// through <see cref="HygieneDependencies.Production"/>, and independently known expectations for a formatted file, an
/// SDK-rewritten file, a protected native IDE suppression, and an unchanged neighbour. Verifies that the Hygiene boundary
/// keeps HEAD and the index intact and changes only the files the SDK formatter reports. No other test runs Autoformat.
/// </summary>
[Category("Interop")]
public sealed class CliNormalizationInteropTests
{
    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>";

    [Test]
    public async Task FormatAndNormalizeDelegateToSdkFormattingAndPreserveProtectedNativeSuppression()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-normalize-interop-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "one"));
            Directory.CreateDirectory(Path.Combine(repo, "two"));
            Git(repo, "init", "-q", "-b", "main");
            Git(repo, "config", "user.email", "fixture@example.invalid");
            Git(repo, "config", "user.name", "Normalization Fixture");
            await File.WriteAllTextAsync(Path.Combine(repo, "one", "one.csproj"), Project);
            await File.WriteAllTextAsync(Path.Combine(repo, "two", "two.csproj"), Project);
            await File.WriteAllTextAsync(Path.Combine(repo, "one", "Style.cs"), "public class Style { public object Value = new object(); }\n");
            await File.WriteAllTextAsync(Path.Combine(repo, "one", "Whitespace.cs"), "public class Space{ public void Run(){ } }\n");
            await File.WriteAllTextAsync(Path.Combine(repo, "one", "Both.cs"), "static public class Both{ public object Value=new object(); }\n");
            await File.WriteAllTextAsync(Path.Combine(repo, "one", "Native.cs"),
                "public class Native\n{\n#pragma warning disable IDE0090 // This explicit construction is required by the serializer contract.\n    public object Explicit = new object();\n#pragma warning restore IDE0090\n    public object Ordinary = new object();\n    public int Count = default(int);\n}\n");
            await File.WriteAllTextAsync(Path.Combine(repo, "two", ".editorconfig"), "[*.cs]\ndotnet_style_prefer_simplified_interpolation = true\ndotnet_diagnostic.IDE0071.severity = warning\n");
            await File.WriteAllTextAsync(Path.Combine(repo, "two", "OtherStyle.cs"), "public class OtherStyle { public int Value = default(int); }\n");
            const string clean = "using System.Collections.Generic;\npublic class Clean { public IReadOnlyList<string> Values => new List<string>(); public string Greeting => $\"hello\"; public string Display(int value) => $\"{value.ToString()}\"; }\n";
            await File.WriteAllTextAsync(Path.Combine(repo, "two", "Clean.cs"), clean);
            await File.WriteAllTextAsync(Path.Combine(repo, "two", "Modern.cs"), "sealed file class Modern { required public string Name { get; init; } }\n");
            _ = new ProfileManager(repo).Bootstrap();
            Git(repo, "add", "-A");
            Git(repo, "commit", "-q", "-m", "normalization interop fixture");
            string headBefore = Git(repo, "rev-parse", "HEAD");

            // Removed switches are not options: the unknown token reaches the real formatter as a path and is rejected there,
            // before any file changes.
            byte[] whitespaceBefore = await File.ReadAllBytesAsync(Path.Combine(repo, "one", "Whitespace.cs"));
            foreach (string[] removed in new[] { new[] { "format", "--check" }, new[] { "normalize", "--changed" } })
            {
                Invocation rejected = await RunProduction(repo, removed);
                await Assert.That(rejected.ExitCode).IsNotEqualTo(0);
                await Assert.That((await File.ReadAllBytesAsync(Path.Combine(repo, "one", "Whitespace.cs"))).AsSpan().SequenceEqual(whitespaceBefore)).IsTrue();
            }

            // Format is a real Autoformat operation: it mutates the requested file directly and reports exactly that path.
            Invocation format = await RunProduction(repo, "format", "one/Whitespace.cs", "--output", "json");
            await Assert.That(format.ExitCode).IsEqualTo(0);
            using (JsonDocument json = JsonDocument.Parse(format.StandardOutput))
            {
                await Assert.That(json.RootElement.TryGetProperty("checkOnly", out _)).IsFalse();
                await Assert.That(json.RootElement.GetProperty("changedPaths").EnumerateArray().Select(path => path.GetString()).ToArray()).IsEquivalentTo(new[] { "one/Whitespace.cs" });
            }
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(repo, "one", "Whitespace.cs"))).Contains("class Space {");
            Git(repo, "add", "-A");
            Git(repo, "commit", "-q", "-m", "formatted whitespace");
            headBefore = Git(repo, "rev-parse", "HEAD");

            // Normalize is the batched SDK pass across projects: it changes the eligible sources and nothing else.
            Invocation normalize = await RunProduction(repo, "normalize", "--output", "json");
            await Assert.That(normalize.ExitCode).IsEqualTo(0);
            using (JsonDocument json = JsonDocument.Parse(normalize.StandardOutput))
            {
                string[] changed = json.RootElement.GetProperty("changedPaths").EnumerateArray().Select(path => path.GetString()!).ToArray();
                await Assert.That(changed).Contains("one/Style.cs");
                await Assert.That(changed).Contains("one/Both.cs");
                await Assert.That(changed).Contains("two/OtherStyle.cs");
                await Assert.That(changed).Contains("two/Modern.cs");
                await Assert.That(changed).DoesNotContain("two/Clean.cs");
                await Assert.That(changed).DoesNotContain("one/Whitespace.cs");
            }
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(repo, "one", "Style.cs"))).Contains("new();");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(repo, "one", "Both.cs"))).Contains("public static class Both");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(repo, "two", "OtherStyle.cs"))).Contains("= default;");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(repo, "two", "Modern.cs"))).Contains("file sealed class Modern");
            string cleanAfter = await File.ReadAllTextAsync(Path.Combine(repo, "two", "Clean.cs"));
            await Assert.That(cleanAfter).IsEqualTo(clean);

            // The protected native pragma keeps its explicit construction; the eligible neighbour in the same file is rewritten.
            string native = await File.ReadAllTextAsync(Path.Combine(repo, "one", "Native.cs"));
            await Assert.That(native).Contains("public object Explicit = new object();");
            await Assert.That(native).Contains("public object Ordinary = new();");
            await Assert.That(native).Contains("public int Count = default;");

            // The Hygiene boundary never commits, stages or resets: after normalization HEAD is the checkpoint it started from
            // and nothing is staged; the working tree holds exactly the rewritten files.
            await Assert.That(Git(repo, "rev-parse", "HEAD")).IsEqualTo(headBefore);
            await Assert.That(Git(repo, "diff", "--cached", "--name-only")).IsEmpty();
            await Assert.That(Git(repo, "status", "--porcelain")).Contains("one/Style.cs");

            Git(repo, "add", "-A");
            Git(repo, "commit", "-q", "-m", "normalized interop fixture");
            Invocation repeat = await RunProduction(repo, "normalize", "--output", "json");
            await Assert.That(repeat.ExitCode).IsEqualTo(0);
            using (JsonDocument json = JsonDocument.Parse(repeat.StandardOutput))
            {
                await Assert.That(json.RootElement.GetProperty("changedCount").GetInt32()).IsEqualTo(0);
            }
        }
        finally { DeleteTree(repo); }
    }

    private sealed record Invocation(int ExitCode, string StandardOutput, string StandardError);

    /// <summary>Runs the real command composition with the production Git, SDK and Autoformat boundaries, rooted at <paramref name="repo"/>.</summary>
    private static async Task<Invocation> RunProduction(string repo, params string[] arguments)
    {
        using var standardOutput = new StringWriter();
        using var standardError = new StringWriter();
        CliInvocation host = CliInvocation.Host();
        var variables = new Dictionary<string, string?>(host.Variables, StringComparer.OrdinalIgnoreCase) { ["DOTNET_HYGIENE_SKIP_UPDATE"] = "1" };
        CliInvocation invocation = host with
        {
            Out = standardOutput,
            Error = standardError,
            WorkingDirectory = repo,
            Dependencies = HygieneDependencies.Production,
            Variables = variables,
        };
        int exitCode = await HygieneCommandLine.InvokeAsync(arguments, invocation);
        return new Invocation(exitCode, standardOutput.ToString(), standardError.ToString());
    }

    private static string Git(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments) { start.ArgumentList.Add(argument); }
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) { throw new InvalidOperationException("git " + string.Join(' ', arguments) + ": " + error); }
        return output.Trim();
    }

    private static void DeleteTree(string path) => CliTestFiles.DeleteTree(path);
}
