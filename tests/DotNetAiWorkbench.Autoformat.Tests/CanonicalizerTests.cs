using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace DotNetAiWorkbench.Autoformat.Tests;

public class CanonicalizerTests
{
    [Test]
    public async Task EngineNormalizesDisposableSdkProjectAndSecondPassIsStable()
    {
        string root = Path.Combine(Path.GetTempPath(), "autoformat-normalize-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        string project = Path.Combine(root, "Fixture.csproj");
        string sourcePath = Path.Combine(root, "Sample.cs");
        await NativeText.WriteAllTextAsync(project, """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>
            """);
        string fixtureSource = "using System.Collections.Generic;\nclass Sample { int _value; public Sample(int value) { _value = value; } int Value() { return 1; } IReadOnlyList<int> Items() { return new List<int> { 1, 2, 3 }; } void Process(int first, string second, bool third) { }\n // autoformat:retain readability.comments -- keep the annotated member's layout\n void KeepComments() {\n // keep this comment's indentation\n Call();\n CallAgain();\n }\n}";
        await NativeText.WriteAllTextAsync(sourcePath, fixtureSource);
        _ = AutoformatPolicy.Initialize(root);
        using (Process restore = Process.Start(new ProcessStartInfo("dotnet", ["restore", project, "--ignore-failed-sources"]) { WorkingDirectory = root, UseShellExecute = false })!)
        {
            await restore.WaitForExitAsync();
            await Assert.That(restore.ExitCode).IsEqualTo(0);
        }

        RewriteResult first = AutoformatCoordinator.RunCSharp(root, "normalize", [sourcePath], false, ExecutionInvocation.Disabled.Root, false, null);
        string normalized = await NativeText.ReadAllTextLfAsync(sourcePath);
        await Assert.That(first.CSharpOutcome.ChangedCount).IsEqualTo(1);
        await Assert.That(normalized).Contains("class Sample(int value)");
        await Assert.That(normalized).Contains("IReadOnlyList<int> Items() => [1,");
        await Assert.That(normalized).Contains("readonly int _value");
        string normalizedLines = normalized.Replace("\r\n", "\n", StringComparison.Ordinal);
        await Assert.That(normalizedLines).Contains("void Process(\n        int first,\n        string second,\n        bool third\n    )");
        await Assert.That(normalizedLines).Contains("\n // autoformat:retain readability.comments -- keep the annotated member's layout\n");
        await Assert.That(normalizedLines).Contains("void KeepComments()");
        await Assert.That(normalizedLines).Contains("\n // keep this comment's indentation\n");
        RewriteResult second = AutoformatCoordinator.RunCSharp(root, "normalize", [sourcePath], false, ExecutionInvocation.Disabled.Root, false, null);
        string normalizedSecond = await NativeText.ReadAllTextLfAsync(sourcePath);
        await Assert.That(normalizedSecond).IsEqualTo(normalized);
        await Assert.That(second.CSharpOutcome.ChangedCount).IsEqualTo(0);


    }

    [Test]
    public async Task EngineCanonicalizesCompactFlowBoundariesInOnePass()
    {
        string root = Path.Combine(Path.GetTempPath(), "autoformat-flow-convergence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        string project = Path.Combine(root, "Fixture.csproj");
        string source = Path.Combine(root, "Flow.cs");
        await NativeText.WriteAllTextAsync(project, """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>
            """);
        const string fixture = "class Sample { static void Run(string[] args) { var count = 0; for (int i = 0; i < args.Length; i++) { if (args[i].Length == 0) { continue; } count++; } if (count > 1) { count--; } } }\n";
        await NativeText.WriteAllTextAsync(source, fixture);
        _ = AutoformatPolicy.Initialize(root);
        using (Process restore = Process.Start(new ProcessStartInfo("dotnet", ["restore", project, "--ignore-failed-sources"]) { WorkingDirectory = root, UseShellExecute = false })!)
        {
            await restore.WaitForExitAsync();
            await Assert.That(restore.ExitCode).IsEqualTo(0);
        }

        try
        {
            RewriteResult first = AutoformatCoordinator.RunCSharp(root, "normalize", [source], false, ExecutionInvocation.Disabled.Root, false, null);
            string canonical = await NativeText.ReadAllTextLfAsync(source);
            RewriteResult second = AutoformatCoordinator.RunCSharp(root, "normalize", [source], false, ExecutionInvocation.Disabled.Root, false, null);
            RewriteResult formatStable = AutoformatCoordinator.RunCSharp(root, "format", [source], false, ExecutionInvocation.Disabled.Root, false, null);

            await Assert.That(first.CSharpOutcome.ChangedCount).IsEqualTo(1);
            await Assert.That(second.CSharpOutcome.ChangedCount).IsEqualTo(0);
            await Assert.That(formatStable.CSharpOutcome.ChangedCount).IsEqualTo(0);
            await Assert.That(await NativeText.ReadAllTextLfAsync(source)).IsEqualTo(canonical);
        }
        finally
        {
            if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
        }
    }

    [Test]
    public async Task AppliesAllNineModernizationFamiliesToRecognizedShapes()
    {
        string source = """
            using System.Collections.Generic;
            class Sample {
              int _value;
              public Sample(int value) { _value = value; }
              int Get(int x) { return x + 1; }
              int Pick(int x) {
                switch (x) { case 0: return 10; default: return 20; }
              }
              IReadOnlyList<int> Items() { return new List<int> { 1, 2, 3 }; }
              void Run() {
                var answer = 42;
                IReadOnlyList<int> values = new List<int> { 4, 5, 6 };
                var concrete = (List<int>)values;
                int found;
                Try(out found);
                var item = new Sample(1);
                item._value = 3;
                if (answer > 0) { answer = 2; } else { answer = 3; }
              }
              bool Try(out int value) { value = 0; return true; }
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        await Assert.That(result.Replace(" ", "", StringComparison.Ordinal)).Contains("classSample(intvalue)");
        await Assert.That(result.Replace(" ", "", StringComparison.Ordinal)).Contains("readonlyint_value");
        await Assert.That(result.Replace(" ", "", StringComparison.Ordinal)).Contains("intGet(intx)=>x+1;");
        await Assert.That(result).Contains("x switch");
        await Assert.That(result.Replace(" ", "", StringComparison.Ordinal)).Contains("IReadOnlyList<int>Items()=>[1,");
        await Assert.That(result.Replace(" ", "", StringComparison.Ordinal)).Contains("IReadOnlyList<int>values=[4,5,6];");
        await Assert.That(result).Contains("int answer = 42;");
        await Assert.That(result).Contains("out int found");
        await Assert.That(result.Replace(" ", "", StringComparison.Ordinal)).Contains("answer=answer>0?2:3;");
        await Assert.That(CSharpSyntaxTree.ParseText(result).GetDiagnostics().Any(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task VarStyleUsesValidArrayTypesAndKeepsUnknownShapesImplicit()
    {
        const string source = """
            class Sample {
              void Run() {
                var vector = new int[3] { 1, 2, 3 };
                var matrix = new bool[2, 4];
                var jagged = new string[2][];
                var inferred = new[] { 4, 5 };
                var instance = new Sample();
                var number = 7;
                var unknown = Make();
              }
              static object Make() => new();
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("int[] vector = [1, 2, 3]");
        await Assert.That(result).Contains("bool[,] matrix = new bool[2, 4]");
        await Assert.That(result).Contains("string[][] jagged = new string[2][]");
        await Assert.That(result).Contains("int[] inferred = [4, 5]");
        await Assert.That(result).Contains("Sample instance = new Sample()");
        await Assert.That(result).Contains("int number = 7");
        await Assert.That(result).Contains("var unknown = Make()");
        await Assert.That(CSharpSyntaxTree.ParseText(result).GetDiagnostics().Any(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task ModernizationBoundariesPreserveCommentsAndUnsupportedNeighbors()
    {
        const string source = """
            class Sample {
              int Value() { // keep rationale
                return 1;
              }
              int KeepSwitch(int x) {
                switch (x) { case 0: return 1; default: Work(); return 2; }
              }
              int KeepConditional(bool x) {
                if (x) { Work(); return 1; } else { return 2; }
              }
              void Run() {
                var item = new Sample();
                item.Value = Make();
                int result;
                Use(result);
              }
              int _field;
              void Change() { _field = 1; }
              static int Make() => 2;
              static void Work() { }
              static void Use(int value) { }
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("int Value() {");
        await Assert.That(result).Contains("// keep rationale");
        await Assert.That(result).Contains("switch (x)");
        await Assert.That(result).Contains("if (x)");
        await Assert.That(result).Contains("Sample item = new Sample()");
        await Assert.That(result).Contains("item.Value = Make()");
        await Assert.That(result).Contains("int result;");
        await Assert.That(result).Contains("_field = 1");
        await Assert.That(result).DoesNotContain("readonly int _field");
    }

    [Test]
    public async Task RetainsOnlyNamedRuleAndConverges()
    {
        string source = "class Sample {\n// autoformat:retain modernization.expression-body -- public event accessor\nint Value() { return 1; } int Other() { return 2; } }";
        string first = CSharpCanonicalizer.Normalize(source, null, out _);
        string second = CSharpCanonicalizer.Normalize(first, null, out _);
        await Assert.That(first).Contains("int Value() { return 1; }");
        await Assert.That(first.Replace(" ", "", StringComparison.Ordinal)).Contains("intOther()=>2;");
        await Assert.That(second).IsEqualTo(first);
    }

    [Test]
    public async Task PreservesCommentsOnBlockBodiesInsteadOfDroppingThemIntoExpressionBodies()
    {
        const string source = "class Sample { int Value() { // keep method rationale\nreturn 1; } int Property { get { /* keep getter rationale */ return 2; } } }";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        await Assert.That(result).Contains("// keep method rationale");
        await Assert.That(result).Contains("/* keep getter rationale */");
        await Assert.That(result).Contains("int Value() {");
        await Assert.That(result).Contains("get {");
    }

    [Test]
    public async Task KeepsTargetTypedObjectInitializersAndConvertsExplicitListInitializers()
    {
        const string source = """
            class Customer {
                public string Name { get; set; } = "";
                public int Age { get; set; }
            }
            class Sample {
                Customer customer = new() { Name = "Alice", Age = 35 };
                IReadOnlyList<int> values = new List<int> { 1, 2 };
                List<int> concrete = new() { 3, 4 };
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        await Assert.That(result).Contains("Customer customer = new() { Name = \"Alice\", Age = 35 }");
        await Assert.That(result).Contains("IReadOnlyList<int> values = [1, 2]");
        await Assert.That(result).Contains("List<int> concrete = [3, 4]");
        await Assert.That(CSharpSyntaxTree.ParseText(result).GetDiagnostics().Any(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task RestrictsCollectionExpressionsToSupportedInitializerShapes()
    {
        const string source = """
            class Sample {
                List<int> values = new List<int> { Capacity = 10 };
                int[,] grid = new int[,] { { 1, 2 }, { 3, 4 } };
                IReadOnlyList<int> items = new List<int> { 5, 6 };
                int[] vector = new int[] { 7, 8 };
            }
            """;
        string first = CSharpCanonicalizer.Normalize(source, null, out _);
        string second = CSharpCanonicalizer.Normalize(first, null, out _);
        await Assert.That(first).Contains("List<int> values = new List<int> { Capacity = 10 }");
        await Assert.That(first).Contains("int[,] grid = new int[,] { { 1, 2 }, { 3, 4 } }");
        await Assert.That(first).Contains("IReadOnlyList<int> items = [5, 6]");
        await Assert.That(first).Contains("int[] vector = [7, 8]");
        await Assert.That(second).IsEqualTo(first);
    }

    [Test]
    public async Task CollectionExpressionsRequireARecognizedTargetTypeContext()
    {
        const string source = """
            using System;
            using System.Collections.Generic;
            class Sample {
              IReadOnlyList<int> Property { get; } = new List<int> { 1, 2 };
              int[] ArrayProperty => new int[] { 3, 4 };
              IReadOnlyList<int> Items() { return new List<int> { 5, 6 }; }
              void Consume(int[] values) { }
              void Run() {
                foreach (var name in new[] { "added", "modified", "deleted" }) { }
                foreach (var values in new[] { new[] { 1 }, new[] { 2 } }) { }
                foreach (var key in new[] { "alias", "packageId", "version" }) { }
                Consume(new[] { 7, 8 });
                var inferred = new[] { 9, 10 };
                List<int> concrete = new List<int> { 11, 12 };
                IReadOnlyList<int> collectionInterface = new List<int> { 13, 14 };
              }
              IEnumerable<int> Outer() {
                object Local() { return new[] { 1, 2 }; }
                IEnumerable<int> LocalItems() { return new[] { 3, 4 }; }
                Func<object> callback = () => { return new[] { 5, 6 }; };
                _ = Local();
                _ = LocalItems();
                _ = callback();
                return new[] { 7, 8 };
              }
            }
            """;

        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("foreach (var name in new[] { \"added\", \"modified\", \"deleted\" })");
        await Assert.That(result).Contains("foreach (var values in new[] { new[] { 1 }, new[] { 2 } })");
        await Assert.That(result).Contains("foreach (var key in new[] { \"alias\", \"packageId\", \"version\" })");
        await Assert.That(result).Contains("Consume(new[] { 7, 8 })");
        await Assert.That(result).Contains("int[] inferred = [9, 10]");
        await Assert.That(result).Contains("IReadOnlyList<int> Property { get; } = [1, 2]");
        await Assert.That(result).Contains("int[] ArrayProperty => [3, 4]");
        await Assert.That(result).Contains("IReadOnlyList<int> Items() =>[5, 6]");
        await Assert.That(result).Contains("List<int> concrete = [11, 12]");
        await Assert.That(result).Contains("IReadOnlyList<int> collectionInterface = [13, 14]");
        await Assert.That(result).Contains("object Local() { return new[] { 1, 2 }; }");
        await Assert.That(result).Contains("IEnumerable<int> LocalItems() { return [3, 4]; }");
        // Block-lambda bodies expand to their own lines (the exact brace placement is asserted by the layout contract tests).
        await Assert.That(result).Contains("Func<object> callback = () =>");
        await Assert.That(result).Contains("return new[] { 5, 6 };");
        await Assert.That(result).DoesNotContain("() => { return");
        await Assert.That(result).Contains("return [7, 8];");
    }

    [Test]
    public async Task LongInvocationsDoNotCreateBlankLinesBeforeMemberAccess()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Linq;
            class Sample {
              async Task Run(IEnumerable<string> items) {
                await ContentPackages.PackInitialAsync("first argument with enough words to make this invocation exceed the soft line target", "second argument with enough words to make this invocation exceed the soft line target");
                Console.Out.WriteLine("message with enough words to make this invocation exceed the soft line target and exercise the outer member access");
                var chain = items
                    // Keep this existing multiline fluent chain and its explanation.
                    .Select(item => item.Trim())
                    .Where(item => item.Length > 0)
                    .ToArray();
                // autoformat:retain readability.long-line -- Preserve this invocation's chosen layout.
                await ContentPackages.PackInitialAsync("retained argument with enough words to make the invocation exceed the soft line target", "second retained argument also makes the invocation exceed the soft line target");
              }
            }
            """;

        string first = CSharpCanonicalizer.Normalize(source, null, out _);
        string second = CSharpCanonicalizer.Normalize(first, null, out _);
        string finalLayout = CSharpCanonicalizer.ApplyReadabilityLayout(first, out _);
        static bool HasBlankLineBeforeDot(string text)
        {
            string[] lines = Regex.Split(text, "\\r\\n|\\r|\\n");
            return Enumerable.Range(1, lines.Length - 1)
                .Any(index => string.IsNullOrWhiteSpace(lines[index - 1]) && lines[index].TrimStart().StartsWith('.', StringComparison.Ordinal));
        }

        await Assert.That(HasBlankLineBeforeDot(first)).IsFalse();
        await Assert.That(HasBlankLineBeforeDot(finalLayout)).IsFalse();
        await Assert.That(first).Contains("await ContentPackages.PackInitialAsync");
        await Assert.That(first).Contains("Console.Out.WriteLine");
        await Assert.That(first).Contains(".Select(item => item.Trim())");
        await Assert.That(first).Contains("Keep this existing multiline fluent chain and its explanation.");
        await Assert.That(first).Contains("autoformat:retain readability.long-line -- Preserve this invocation's chosen layout.");
        await Assert.That(second).IsEqualTo(first);
    }

    [Test]
    public async Task KeepsConstructorAttributesAndTriviaWhenPrimaryConstructorCannotRepresentThem()
    {
        const string source = "class Service { private readonly int _value; [Obsolete(\"Use the factory\")] public Service(int value) { _value = value; } }";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        await Assert.That(result).Contains("[Obsolete(\"Use the factory\")]");
        await Assert.That(result).Contains("public Service(int value)");
        await Assert.That(result).DoesNotContain("class Service(int value)");
    }

    [Test]
    public async Task KeepsRestrictedConstructorsExplicitButModernizesPublicConstructors()
    {
        const string source = "public class Restricted { private readonly int _value; private Restricted(int value) { _value = value; } } public class Eligible { private readonly int _value; public Eligible(int value) { _value = value; } }";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        await Assert.That(result).Contains("private Restricted(int value)");
        await Assert.That(result).DoesNotContain("class Restricted(int value)");
        await Assert.That(result).Contains("class Eligible(int value)");
        await Assert.That(result).DoesNotContain("public Eligible(int value)");
    }

    [Test]
    public async Task KeepsDirectiveBearingConstructorIntact()
    {
        const string source = "class Service { private readonly int _value; public Service(int value) {\n#if DEBUG\n_value = value;\n#endif\n} }";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        await Assert.That(result).Contains("#if DEBUG");
        await Assert.That(result).Contains("#endif");
        await Assert.That(result).Contains("public Service(int value)");
        await Assert.That(result).DoesNotContain("class Service(int value)");
    }

    [Test]
    public async Task TypeLevelPrimaryConstructorRetainSuppressesOnlyThatModernization()
    {
        const string source = """
            // autoformat:retain modernization.primary-constructor -- Preserve explicit construction contract.
            class Service {
                private readonly int _value;
                public Service(int value) { _value = value; }
                int Value() { return 1; }
                IReadOnlyList<int> Items = new List<int> { 2, 3 };
            }
            """;
        string first = CSharpCanonicalizer.Normalize(source, null, out _);
        string second = CSharpCanonicalizer.Normalize(first, null, out _);
        await Assert.That(first).Contains("// autoformat:retain modernization.primary-constructor -- Preserve explicit construction contract.");
        await Assert.That(first).Contains("public Service(int value)");
        await Assert.That(first).DoesNotContain("class Service(int value)");
        await Assert.That(first).Contains("int Value() =>1;");
        await Assert.That(first).Contains("IReadOnlyList<int> Items = [2, 3]");
        await Assert.That(second).IsEqualTo(first);
    }

    [Test]
    public async Task FormatsTheWholeParameterListVerticallyAndConverges()
    {
        const string source = "class Sample {\n    public void Process(Customer customer, ProcessingOptions options, CancellationToken cancellationToken) { }\n}";
        string first = Lf(CSharpCanonicalizer.Normalize(source, null, out _));
        string second = Lf(CSharpCanonicalizer.Normalize(first, null, out _));
        await Assert.That(first).Contains("Process(\n        Customer customer,\n        ProcessingOptions options,\n        CancellationToken cancellationToken\n    )");
        await Assert.That(second).IsEqualTo(first);
    }

    [Test]
    public async Task AlignsRecordPositionalParametersWithTheirDeclarationInFileScopedNamespaces()
    {
        const string source = """
            namespace Example;
            public sealed record Workspace(string Root, IReadOnlyList<string> Sources, IReadOnlyList<string> Templates, Document Document, Values Values, IReadOnlyList<string> Diagnostics);
            public sealed class Service
            {
                public void Process(string first, string second, string third) { }
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        string normalized = result.Replace("\r\n", "\n", StringComparison.Ordinal);

        await Assert.That(normalized).Contains("public sealed record Workspace(\n    string Root,\n    IReadOnlyList<string> Sources,\n    IReadOnlyList<string> Templates,\n    Document Document,\n    Values Values,\n    IReadOnlyList<string> Diagnostics\n)");
        await Assert.That(normalized).Contains("Process(\n        string first,\n        string second,\n        string third\n    )");
    }

    [Test]
    public async Task ReducesOnlyExcessWhitespaceBeforeMethods()
    {
        const string source = "class Sample {\n    void First() { }\n\n\n    // preserve the comment and its attachment\n    void Second() { }\n    void Third() { }\n\n\n    void Fourth() { }\n}";
        string result = CSharpCanonicalizer.ApplyReadabilityLayout(source, out _).Replace("\r\n", "\n", StringComparison.Ordinal);

        await Assert.That(result).Contains("class Sample {\n    void First()");
        await Assert.That(result).Contains("// preserve the comment and its attachment\n    void Second()");
        await Assert.That(result).Contains("void Third() { }\n\n    void Fourth()");
        await Assert.That(result).DoesNotContain("\n\n\n");
    }

    [Test]
    public async Task InlinesOutDeclarationAndAllowsFollowingUse()
    {
        const string source = "class Sample { void Run(string input) { int result; TryParse(input, out result); Console.WriteLine(result); } }";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        await Assert.That(result).Contains("TryParse(input, out int result);");
        await Assert.That(result).Contains("Console.WriteLine(result);");
    }

    [Test]
    public async Task ResolvesRetainsFromOwningConstructAcrossModernizationAndLayoutRules()
    {
        const string source = "class Sample {\n// autoformat:retain modernization.collection-expression -- keep chosen list construction\nIReadOnlyList<int> Values = new List<int> { 1, 2, 3 };\n// autoformat:retain readability.parameters -- preserve compact declaration\nvoid Keep(int one, int two, int three) { }\nvoid Wrap(int one, int two, int three) { }\nvoid Run() { int answer = 1;\n// autoformat:retain readability.visual-block -- keep adjacent statements\nif (answer > 0) { answer++; }\n// autoformat:retain modernization.inline-declaration -- retain explicit local\nint result;\nTry(out result);\n} }";
        string first = Lf(CSharpCanonicalizer.Normalize(source, null, out _));
        string second = Lf(CSharpCanonicalizer.Normalize(first, null, out _));
        await Assert.That(first).Contains("Values = new List<int> { 1, 2, 3 }");
        await Assert.That(first).Contains("Keep(int one, int two, int three)");
        await Assert.That(first).Contains("Wrap(\n");
        await Assert.That(first).Contains("answer = 1;\n// autoformat:retain readability.visual-block -- keep adjacent statements\nif");
        await Assert.That(first).Contains("int result;");
        await Assert.That(second).IsEqualTo(first);
    }

    [Test]
    public async Task RetainedLongLineAndBlankSpacingStayLocalToTheirRule()
    {
        string longArgument = new string('x', 130);
        string source = "class Sample {\nvoid Run() {\n// autoformat:retain readability.long-line -- keep this diagnostic invocation intact\nCall(\"" + longArgument + "\");\n}\n// autoformat:retain readability.comments -- preserve authored spacing\nvoid Keep() {\n\n\nCall();\nCallAgain();\n}\n}";
        string result = Lf(CSharpCanonicalizer.Normalize(source, null, out _));
        await Assert.That(result).Contains("Call(\"" + longArgument + "\")");
        await Assert.That(result).Contains("void Keep() {\n\n\nCall();");
        await Assert.That(result).Contains("Call();");
    }

    [Test]
    public async Task RestoresOnlyRetainedMemberCommentIndentationAfterSdkWhitespace()
    {
        const string source = "class Sample {\n // autoformat:retain readability.comments -- preserve comment indentation\n void Keep() {\n // preserve this comment\n Call();\n CallAgain();\n }\n}";
        IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> retained = CSharpCanonicalizer.CaptureRetainedCommentIndentation(source);
        await Assert.That(retained.Count).IsEqualTo(2);
        string sdkFormatted = source.Replace("\n // autoformat", "\n    // autoformat", StringComparison.Ordinal)
            .Replace("\n // preserve this comment", "\n        // preserve this comment", StringComparison.Ordinal);
        await Assert.That(CSharpCanonicalizer.RestoreRetainedCommentIndentation(sdkFormatted, retained)).IsEqualTo(source);
    }

    // M0040 (F02): restoration works on the caller's syntax root. An unchanged root is returned as the same instance (no reparse);
    // a changed root is restored to the captured indentation from its own text.
    [Test]
    public async Task RetainedRestoreReturnsTheSameRootWhenNoCommentNeedsChange()
    {
        const string source = "class Sample {\n // autoformat:retain readability.comments -- preserve comment indentation\n void Keep() {\n // preserve this comment\n Call();\n }\n}";
        var options = new CSharpParseOptions(LanguageVersion.Default);
        Microsoft.CodeAnalysis.SyntaxNode root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source, options).GetRoot();
        IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> retained = CSharpCanonicalizer.CaptureRetainedCommentIndentation(source, root);

        Microsoft.CodeAnalysis.SyntaxNode unchanged = CSharpCanonicalizer.RestoreRetainedCommentIndentation(root, retained, options);
        await Assert.That(ReferenceEquals(unchanged, root)).IsTrue();

        string sdkFormatted = source.Replace("\n // autoformat", "\n    // autoformat", StringComparison.Ordinal)
            .Replace("\n // preserve this comment", "\n        // preserve this comment", StringComparison.Ordinal);
        Microsoft.CodeAnalysis.SyntaxNode changedRoot = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(sdkFormatted, options).GetRoot();
        Microsoft.CodeAnalysis.SyntaxNode restored = CSharpCanonicalizer.RestoreRetainedCommentIndentation(changedRoot, retained, options);
        await Assert.That(ReferenceEquals(restored, changedRoot)).IsFalse();
        await Assert.That(restored.ToFullString()).IsEqualTo(source);
    }

    // M0040 (F02): the layout tree keeps the same root through retained restoration. Restoration on the laid-out tree restores the
    // captured indentation of its comments, and the output is the same text that the text-based overload produces.
    [Test]
    public async Task RestorationOnTheLaidOutTreeMatchesTheTextOverloadAndKeepsRetainedIndentation()
    {
        const string source = "class Sample {\n // autoformat:retain readability.comments -- preserve comment indentation\n void Keep() {\n // preserve this comment\n Call();\n CallAgain();\n }\n}";
        var options = new CSharpParseOptions(LanguageVersion.Default);
        IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> retained = CSharpCanonicalizer.CaptureRetainedCommentIndentation(source, options);
        string sdkFormatted = source.Replace("\n // autoformat", "\n    // autoformat", StringComparison.Ordinal)
            .Replace("\n // preserve this comment", "\n        // preserve this comment", StringComparison.Ordinal);

        Microsoft.CodeAnalysis.SyntaxNode laidOut = CSharpCanonicalizer.LayoutTree(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(sdkFormatted, options).GetRoot(), "\n");
        string fromTree = CSharpCanonicalizer.RestoreRetainedCommentIndentation(laidOut, retained, options).ToFullString();
        string fromText = CSharpCanonicalizer.RestoreRetainedCommentIndentation(CSharpCanonicalizer.LayoutRoot(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(sdkFormatted, options).GetRoot(), "\n"), retained, options);
        await Assert.That(fromTree).IsEqualTo(fromText);
        await Assert.That(fromTree).Contains("\n // preserve this comment\n");
        await Assert.That(fromTree).DoesNotContain("        // preserve this comment");
    }

    // M0040 (F02): capture and restoration use the effective preprocessor symbols. A comment in an inactive conditional branch is
    // disabled text (never captured); with the symbol defined the same comment is retained and restored.
    [Test]
    public async Task RetainedCommentsFollowTheEffectiveConditionalSymbols()
    {
        const string source = "class Sample {\n#if FEATURE\n // autoformat:retain readability.comments -- keep active note\n void Keep() {\n // active note\n Call();\n }\n#endif\n}";
        string sdkFormatted = source.Replace("\n // autoformat", "\n    // autoformat", StringComparison.Ordinal)
            .Replace("\n // active note", "\n        // active note", StringComparison.Ordinal);
        var defined = new CSharpParseOptions(LanguageVersion.Default, preprocessorSymbols: new[] { "FEATURE" });
        var undefined = new CSharpParseOptions(LanguageVersion.Default);

        IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> withSymbol = CSharpCanonicalizer.CaptureRetainedCommentIndentation(source, defined);
        IReadOnlyList<CSharpCanonicalizer.RetainedCommentIndentation> withoutSymbol = CSharpCanonicalizer.CaptureRetainedCommentIndentation(source, undefined);
        await Assert.That(withSymbol.Count).IsEqualTo(2);
        await Assert.That(withoutSymbol.Count).IsEqualTo(0);

        Microsoft.CodeAnalysis.SyntaxNode laidOut = CSharpCanonicalizer.LayoutTree(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(sdkFormatted, defined).GetRoot(), "\n");
        string restored = CSharpCanonicalizer.RestoreRetainedCommentIndentation(laidOut, withSymbol, defined).ToFullString();
        await Assert.That(restored).Contains("\n // active note\n");
        await Assert.That(restored).DoesNotContain("        // active note");
    }

    [Test]
    public async Task ConvertsSwitchAssignmentsToSwitchExpressions()
    {
        const string source = "class Sample { int Pick(int value) { int result; switch (value) { case 0: result = 10; break; default: result = 20; break; } return result; } }";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        await Assert.That(result).Contains("result = value switch");
        await Assert.That(result).Contains("0 => 10");
        await Assert.That(result).Contains("_ => 20");
    }

    [Test]
    public async Task ReportsMalformedRetainAndKeepsCommentsWhileWrappingParameters()
    {
        string source = "class Sample { // keep explanatory comment\nvoid Call(int first, int second, int third) { Work(first, second, third); } }";
        string result = Lf(CSharpCanonicalizer.Normalize(source, null, out IReadOnlyList<string> notices));
        await Assert.That(result).Contains("// keep explanatory comment");
        await Assert.That(result).Contains("int first,\n");
        await Assert.That(notices.Count).IsEqualTo(0);
        _ = CSharpCanonicalizer.Normalize("// autoformat:retain modernization.nope -- reason\nclass C {}", null, out notices);
        await Assert.That(notices.Count).IsEqualTo(1);
    }

    [Test]
    public async Task WrapsLongCollectionAtElementBoundariesAndPreservesLiteralContents()
    {
        string a = new string('a', 46), b = new string('b', 46), c = new string('c', 46);
        string source = $"class Sample {{ string[] Values = new string[] {{ \"{a}\", \"{b}\", \"{c}\" }}; }}";
        string first = CSharpCanonicalizer.Normalize(source, null, out _);
        string second = CSharpCanonicalizer.Normalize(first, null, out _);
        await Assert.That(first).Contains("\n");
        await Assert.That(first).Contains(a);
        await Assert.That(first).Contains(b);
        await Assert.That(first).Contains(c);
        await Assert.That(CSharpSyntaxTree.ParseText(first).GetDiagnostics().Any(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
        await Assert.That(second).IsEqualTo(first);
    }

    [Test]
    public async Task SkipsCollectionAndPrimaryConstructorGrammarWhenProjectLanguageIsCSharp11()
    {
        const string source = "class Sample { int _value; Sample(int value) { _value = value; } int[] Values = new[] { 1, 2 }; }";
        string result = CSharpCanonicalizer.Normalize(source, new CSharpParseOptions(LanguageVersion.CSharp11), out _);
        await Assert.That(result).Contains("Sample(int value)");
        await Assert.That(result).Contains("new[]");
        await Assert.That(result).DoesNotContain("[1, 2]");
    }

    [Test]
    public async Task LongLineSoftTargetIsReportedOnlyWhenNoWrappingBoundaryExists()
    {
        // The soft target is evaluated once from final layout, not emitted by an intermediate phase.
        string unwrappable = "class Sample { const string Text = \"" + new string('x', 130) + "\"; }\n";
        string layout = CSharpCanonicalizer.ApplyReadabilityLayout(unwrappable, out IReadOnlyList<string> notices);
        await Assert.That(layout).Contains(new string('x', 130));
        await Assert.That(notices.Count).IsEqualTo(0);
        await Assert.That(CSharpCanonicalizer.RemainingLongLineNotice(layout)).Contains("120-character soft target");

        string withinTarget = "class Sample { const string Text = \"short\"; }\n";
        string quiet = CSharpCanonicalizer.ApplyReadabilityLayout(withinTarget, out _);
        await Assert.That(CSharpCanonicalizer.RemainingLongLineNotice(quiet)).IsNull();
    }

    /// <summary>Layout output read with LF line breaks, so content assertions compare semantics; the native bytes are asserted separately.</summary>
    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    [Test]
    public async Task CrlfInputIsCanonicalizedToTheSameLayoutAndKeepsItsLineEndings()
    {
        const string lf = "class Sample {\n    void Run() {\n        Console.WriteLine(\"first argument with enough words to make this invocation exceed the soft target\", \"second argument with enough words to make it\");\n    }\n}\n";
        string crlf = lf.Replace("\n", "\r\n", StringComparison.Ordinal);

        string fromLf = CSharpCanonicalizer.Normalize(lf, null, out _);
        string fromCrlf = CSharpCanonicalizer.Normalize(crlf, null, out _);

        // The same canonical layout for either input; CRLF input keeps CRLF endings and LF input keeps none.
        await Assert.That(Lf(fromCrlf)).IsEqualTo(Lf(fromLf));
        await Assert.That(fromCrlf).IsEqualTo(NativeText.Convert(Lf(fromCrlf)));
        await Assert.That(fromLf).IsEqualTo(NativeText.Convert(Lf(fromLf)));
    }

    [Test]
    public async Task ExpressionBodiedMembersKeepSpacingAndTheNextMemberOnItsOwnLine()
    {
        const string lf = "class Sample {\n    void Run() {\n        Work();\n    }\n    void Next() {\n        Other();\n    }\n}\n";
        const string expected = "class Sample {\n    void Run() =>Work();\n\n    void Next() =>Other();\n}\n";

        string fromLf = CSharpCanonicalizer.Normalize(lf, null, out _);
        string fromCrlf = CSharpCanonicalizer.Normalize(lf.Replace("\n", "\r\n", StringComparison.Ordinal), null, out _);

        await Assert.That(Lf(fromLf)).IsEqualTo(expected);
        await Assert.That(fromCrlf).IsEqualTo(NativeText.Convert(expected));
    }

    [Test]
    public async Task ExpressionBodiedPropertiesKeepSpacingAndTheNextMemberOnItsOwnLine()
    {
        const string lf = "class Sample {\n    int Value {\n        get { return 1; }\n    }\n    void Run() {\n        Work();\n    }\n}\n";
        const string expected = "class Sample {\n    int Value =>1;\n\n    void Run() =>Work();\n}\n";

        string fromLf = CSharpCanonicalizer.Normalize(lf, null, out _);
        string fromCrlf = CSharpCanonicalizer.Normalize(lf.Replace("\n", "\r\n", StringComparison.Ordinal), null, out _);

        await Assert.That(Lf(fromLf)).IsEqualTo(expected);
        await Assert.That(fromCrlf).IsEqualTo(NativeText.Convert(expected));
    }
}
