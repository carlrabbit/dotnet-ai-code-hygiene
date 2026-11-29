using System.Diagnostics;
using DotNetAiWorkbench.Autoformat.Core;
using Microsoft.CodeAnalysis.CSharp;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>Focused source-to-source contract tests for the A2 Autoformat corrections (CORR-01 through CORR-05).</summary>
public sealed class CorrectionContractTests
{
    // Var eligibility (CORR-01): reassigned or ref-exposed reference-valued locals keep var; stable, primitive,
    // array-element and member-write cases still convert; a redeclared name is uncertain and keeps var.
    [Test]
    public async Task VarRetainsReassignedRefExposedAndCapturedReferenceLocals()
    {
        const string source = """
            class Sample {
                void Run(string path) {
                    var directory = new DirectoryInfo(path);
                    directory = directory.Parent;
                    var widget = new Widget();
                    Mutate(ref widget);
                    var captured = new Widget();
                    Action act = () => { captured = null; };
                    var stable = new Widget();
                    Use(stable);
                    var items = new int[4];
                    items[0] = 1;
                    var count = 0;
                    count++;
                    var named = new Widget();
                    named.Name = "value";
                    var shadow = new Widget();
                    Func<Widget, Widget> shadowing = shadow => shadow;
                }
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("var directory = new DirectoryInfo(path);");
        await Assert.That(result).Contains("var widget = new Widget();");
        await Assert.That(result).Contains("var captured = new Widget();");
        await Assert.That(result).Contains("var shadow = new Widget();");
        await Assert.That(result).Contains("Widget stable = new Widget();");
        await Assert.That(result).Contains("int[] items = new int[4];");
        await Assert.That(result).Contains("int count = 0;");
        // The member write is an object-initializer candidate that the local absorbs; the local still converts to its explicit type.
        await Assert.That(result).Contains("Widget named = new Widget()");
        await Assert.That(result).DoesNotContain("var named");
        await Assert.That(CSharpSyntaxTree.ParseText(result).GetDiagnostics().Any(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
    }

    // Layout (CORR-03): a same-line expression-bodied member pair becomes two lines with exactly one blank line.
    [Test]
    public async Task SameLineExpressionBodiedMembersBecomeSeparatedByExactlyOneBlankLine()
    {
        const string source = "class Sample {\n    int A() => 1; int B() => 2;\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("    int A() => 1;\n\n    int B() => 2;");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
    }

    // Layout (CORR-03): declaration groups separate from action groups; grouped registrations stay adjacent.
    [Test]
    public async Task StatementGroupBoundariesSeparateDeclarationsFromActionsWithoutBreakingGroups()
    {
        const string source = """
            class Sample {
                void Run() {
                    Option<bool> attest = new("--attest");
                    Option<bool> deny = new("--deny");
                    root.Options.Add(attest);
                    root.Options.Add(deny);
                    Command audit = new("audit");
                    Option<string> run = new("--run");
                    audit.Options.Add(run);
                    audit.SetAction(HandleAudit);
                }
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        const string expected = "        Option<bool> attest = new(\"--attest\");\n        Option<bool> deny = new(\"--deny\");\n\n        root.Options.Add(attest);\n        root.Options.Add(deny);\n\n        Command audit = new(\"audit\");\n        Option<string> run = new(\"--run\");\n\n        audit.Options.Add(run);\n        audit.SetAction(HandleAudit);";
        await Assert.That(result).Contains(expected);
    }

    // Layout (CORR-04): the canonical nested call, block lambda and conditional shape; short inner calls stay inline.
    [Test]
    public async Task NestedCallLambdaAndConditionalUseExactContinuationAndClosingIndentation()
    {
        const string source = "class Sample {\n    public void Run() {\n        root.SetAction(parse => Run(() => parse.GetValue(yoloAll) ? RunYolo(parse.GetValue(attestAudit), parse.GetValue(denyAudit), parse.GetValue(auditDirectory), parse.GetValue(output) ?? \"text\") : RunAutonomous(parse.GetValue(output) ?? \"text\")));\n        Console.WriteLine(\"done\");\n    }\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        const string expected = """
            class Sample {
                public void Run() {
                    root.SetAction(
                        parse => Run(
                            () => parse.GetValue(yoloAll)
                                ? RunYolo(
                                    parse.GetValue(attestAudit),
                                    parse.GetValue(denyAudit),
                                    parse.GetValue(auditDirectory),
                                    parse.GetValue(output) ?? "text"
                                )
                                : RunAutonomous(parse.GetValue(output) ?? "text")
                        )
                    );
                    Console.WriteLine("done");
                }
            }
            """;

        await Assert.That(result).IsEqualTo(expected);
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
    }

    // Layout (CORR-04): a block lambda's braces align with the lambda's anchor and its body is one level deeper.
    [Test]
    public async Task BlockLambdaBracesAlignWithTheLambdaAndBodyIsOneLevelDeeper()
    {
        const string source = "class Sample {\n    void Run() {\n        Action act = () => { Work(); };\n    }\n    static void Work() { }\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("        Action act = () =>\n        {\n            Work();\n        };");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
    }

    // Layout (CORR-04): catch and finally clauses start their own line and expand their compact blocks.
    [Test]
    public async Task CatchAndFinallyClausesStartTheirOwnLinesAndExpandBlocks()
    {
        const string source = "class Sample {\n    void Run() {\n        try { Work(); } catch (Exception) { Work(); } finally { Work(); }\n    }\n    static void Work() { }\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("\n        catch (Exception)\n        {\n            Work();\n        }\n        finally\n        {\n            Work();\n        }");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
    }

    // Layout (CORR-04): a long conditional puts ? and : one continuation level below the owning expression.
    [Test]
    public async Task NestedConditionalsAddOneContinuationLevelPerNesting()
    {
        const string source = "class Sample {\n    void Run(bool isValid, bool isNative) {\n        string status = isValid ? isNative ? \"native\" : \"custom\" : \"invalid\";\n    }\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("        string status = isValid\n            ? isNative\n                ? \"native\"\n                : \"custom\"\n            : \"invalid\";");
    }

    // Layout (CORR-04): an expression-bodied body that must wrap starts on its own line one level below the member.
    [Test]
    public async Task LongLogicalChainBreaksAfterOperatorsOneLevelDeeperThanItsAnchor()
    {
        const string source = "class Sample {\n    bool Check(Candidate candidate) => candidate.Subject.Identity == alphaValue && candidate.RuleIdentity == betaValue && candidate.GateIdentity == gammaValue && candidate.Final;\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("    bool Check(Candidate candidate) =>\n        candidate.Subject.Identity == alphaValue &&\n            candidate.RuleIdentity == betaValue &&\n            candidate.GateIdentity == gammaValue &&\n            candidate.Final;");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
    }

    // Protected trivia (CORR-03/04): comments inside a construct keep the construct's layout exactly.
    [Test]
    public async Task CommentsInsideAnArgumentListKeepTheConstructUnchanged()
    {
        const string source = "class Sample {\n    void Run() {\n        Call(first, /* keep this note */ second, third);\n    }\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("Call(first, /* keep this note */ second, third);");
    }

    // Line endings (CORR-04): CRLF input receives only CRLF line breaks and reaches a byte-identical fixed point.
    [Test]
    public async Task CrlfSourceUsesOnlyCrlfLineBreaksAndIsAFixedPoint()
    {
        const string source = "class Sample\r\n{\r\n    void Run() {\r\n        Console.WriteLine(first, second, third, fourth, fifth, sixth, seventh, eighth, ninth, tenth, eleventh, twelfth);\r\n    }\r\n}\r\n";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result.Replace("\r\n", "", StringComparison.Ordinal).Contains('\n')).IsFalse();
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
    }

    // Policy (CORR-02): the exact previous managed block is upgraded in place; unrelated bytes are preserved.
    [Test]
    public async Task ExactPreviousManagedBlockIsUpgradedInPlaceAndCurrentBlockIsANoOp()
    {
        string root = CreateRepository();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            const string unrelated = "root = true\n# user-owned policy\n";
            File.WriteAllText(config, unrelated + PreviousBlock + "\n");

            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Upgraded);
            string upgraded = File.ReadAllText(config);
            await Assert.That(upgraded.StartsWith(unrelated, StringComparison.Ordinal)).IsTrue();
            await Assert.That(upgraded).Contains("csharp_preserve_single_line_statements = false");
            await Assert.That(upgraded).Contains("csharp_preserve_single_line_blocks = false");
            await Assert.That(upgraded).Contains("csharp_new_line_before_members_in_anonymous_types = true");

            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Ready);
            await Assert.That(File.ReadAllText(config)).IsEqualTo(upgraded);
        }
        finally { DeleteTree(root); }
    }

    // Policy (CORR-02): a valid previous block whose owned lines are in a different order is still the exact previous
    // revision (same keys and values); the upgrade keeps its existing lines and appends only the missing fixed keys.
    [Test]
    public async Task ReorderedPreviousManagedBlockIsUpgradedKeepingItsExistingLines()
    {
        string root = CreateRepository();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            const string reordered = """
                root = true

                # autoformat profile:begin
                [*.cs]
                indent_style = space
                indent_size = 4
                dotnet_sort_system_directives_first = true
                dotnet_separate_import_directive_groups = false
                csharp_prefer_braces = true
                dotnet_diagnostic.IDE0011.severity = error
                csharp_preferred_modifier_order = public,private,protected,internal,file,static,extern,new,virtual,abstract,sealed,override,readonly,unsafe,required,volatile,async
                dotnet_style_require_accessibility_modifiers = always
                dotnet_diagnostic.IDE0040.severity = error
                csharp_style_implicit_object_creation_when_type_is_apparent = true
                csharp_prefer_simple_default_expression = true
                dotnet_style_coalesce_expression = true
                dotnet_style_prefer_inferred_tuple_names = true
                dotnet_style_prefer_inferred_anonymous_type_member_names = true
                dotnet_diagnostic.IDE0005.severity = warning
                dotnet_diagnostic.IDE0004.severity = warning
                dotnet_diagnostic.IDE0034.severity = warning
                dotnet_diagnostic.IDE0036.severity = warning
                dotnet_diagnostic.IDE0037.severity = warning
                dotnet_diagnostic.IDE0090.severity = warning
                # autoformat profile:end

                """;
            File.WriteAllText(config, reordered);

            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Upgraded);
            string upgraded = File.ReadAllText(config);
            await Assert.That(upgraded).StartsWith("root = true\n\n# autoformat profile:begin\n[*.cs]\nindent_style = space\n");
            await Assert.That(upgraded).Contains("dotnet_diagnostic.IDE0090.severity = warning\ncsharp_preserve_single_line_statements = false\ncsharp_preserve_single_line_blocks = false\ncsharp_new_line_before_members_in_anonymous_types = true\n# autoformat profile:end");
            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Ready);
        }
        finally { DeleteTree(root); }
    }

    // Policy (CORR-02): an ambiguous managed block with an owned key conflict is rejected without writing.
    [Test]
    public async Task AmbiguousManagedBlockIsRejectedWithoutChangingTheFile()
    {
        string root = CreateRepository();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            string original = "root = true\n" + PreviousBlock.Replace("[*.cs]\n", "[*.cs]\ncsharp_preserve_single_line_blocks = true\n", StringComparison.Ordinal) + "\n";
            File.WriteAllText(config, original);

            ProductException? rejected = null;
            try { _ = AutoformatPolicy.Initialize(root); }
            catch (ProductException error) { rejected = error; }

            await Assert.That(rejected).IsNotNull();
            await Assert.That(rejected!.Message).Contains("Unsupported managed Autoformat policy block");
            await Assert.That(File.ReadAllText(config)).IsEqualTo(original);
        }
        finally { DeleteTree(root); }
    }

    // Policy (CORR-02): an applicable nested override conflicting with a new fixed key is rejected before publishing.
    [Test]
    public async Task NestedOverrideConflictIsRejectedBeforeTheUpgradeIsPublished()
    {
        string root = CreateRepository();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            string original = "root = true\n" + PreviousBlock + "\n";
            File.WriteAllText(config, original);
            string nested = Path.Combine(root, "src");
            Directory.CreateDirectory(nested);
            File.WriteAllText(Path.Combine(nested, ".editorconfig"), "[*.cs]\ncsharp_preserve_single_line_statements = true\n");
            File.WriteAllText(Path.Combine(nested, "Nested.cs"), "class Nested {}\n");

            ProductException? conflict = null;
            try { _ = AutoformatPolicy.Initialize(root); }
            catch (ProductException error) { conflict = error; }

            await Assert.That(conflict).IsNotNull();
            await Assert.That(conflict!.Message).Contains("Effective mechanical setting conflict");
            await Assert.That(conflict.Message).Contains("csharp_preserve_single_line_statements");
            await Assert.That(File.ReadAllText(config)).IsEqualTo(original);
        }
        finally { DeleteTree(root); }
    }

    // Policy (CORR-05): each successful init performs exactly one project-aware evaluation, whatever it changes.
    [Test]
    [NotInParallel]
    public async Task EachSuccessfulInitializationPerformsOneProjectAwareEvaluation()
    {
        string root = CreateRepository();
        try
        {
            int before = AutoformatPolicy.ProjectAwareEvaluationCount;
            _ = AutoformatPolicy.Initialize(root);
            await Assert.That(AutoformatPolicy.ProjectAwareEvaluationCount - before).IsEqualTo(1);

            before = AutoformatPolicy.ProjectAwareEvaluationCount;
            _ = AutoformatPolicy.Initialize(root);
            await Assert.That(AutoformatPolicy.ProjectAwareEvaluationCount - before).IsEqualTo(1);
        }
        finally { DeleteTree(root); }
    }

    // Real SDK regression (CORR-06): the one reusable fixture. format is SDK-whitespace-only and therefore leaves the
    // compact catch clause and block lambda alone; normalize expands them and reaches a byte-identical fixed point.
    [Test]
    public async Task SdkFixtureFormatStaysSdkOnlyAndNormalizeReachesAFixedPoint()
    {
        const string fixture = """
            using System;

            public sealed class Probe
            {
                public void Run(int value)
                {
                    try { value++; } catch (Exception) { Work(); } finally { value = 0; }
                    Action act = () => { Work(); };
                    var items = new int[4];
                    items[0] = value;
                }

                private static void Work() { }
            }

            """;
        string root = CreateRepository();
        try
        {
            string project = Path.Combine(root, "Fixture.csproj"), source = Path.Combine(root, "Probe.cs");
            File.WriteAllText(source, fixture);
            _ = AutoformatPolicy.Initialize(root);
            using (Process restore = Process.Start(new ProcessStartInfo("dotnet", ["restore", project, "--ignore-failed-sources"]) { WorkingDirectory = root, UseShellExecute = false })!)
            {
                await restore.WaitForExitAsync();
                await Assert.That(restore.ExitCode).IsEqualTo(0);
            }

            var engine = new RewriteEngine(root, requireCleanCheckpoint: false);
            _ = engine.Rewrite("format", [source]);
            string formatted = File.ReadAllText(source).Replace("\r\n", "\n", StringComparison.Ordinal);
            await Assert.That(formatted).Contains("catch (Exception) { Work(); }");
            await Assert.That(formatted).Contains("Action act = () => { Work(); };");

            RewriteResult normalized = engine.Rewrite("normalize", [source]);
            // The SDK whitespace phase writes the platform newline; compare canonical LF text and the byte fixed point below.
            string normalizedText = File.ReadAllText(source).Replace("\r\n", "\n", StringComparison.Ordinal);
            await Assert.That(normalized.ChangedCount).IsEqualTo(1);
            await Assert.That(normalizedText).Contains("catch (Exception)\n        {\n            Work();\n        }");
            await Assert.That(normalizedText).Contains("Action act = () =>\n        {\n            Work();\n        };");
            await Assert.That(normalizedText).Contains("int[] items = new int[4];");

            byte[] firstBytes = File.ReadAllBytes(source);
            RewriteResult second = engine.Rewrite("normalize", [source]);
            await Assert.That(second.ChangedCount).IsEqualTo(0);
            await Assert.That(File.ReadAllBytes(source)).IsEquivalentTo(firstBytes);
        }
        finally { DeleteTree(root); }
    }

    private const string PreviousBlock = """
        # autoformat profile:begin
        [*.cs]
        indent_style = space
        indent_size = 4
        dotnet_sort_system_directives_first = true
        dotnet_separate_import_directive_groups = false
        csharp_prefer_braces = true
        csharp_preferred_modifier_order = public,private,protected,internal,file,static,extern,new,virtual,abstract,sealed,override,readonly,unsafe,required,volatile,async
        dotnet_style_require_accessibility_modifiers = always
        csharp_style_implicit_object_creation_when_type_is_apparent = true
        csharp_prefer_simple_default_expression = true
        dotnet_style_coalesce_expression = true
        dotnet_style_prefer_inferred_tuple_names = true
        dotnet_style_prefer_inferred_anonymous_type_member_names = true
        dotnet_diagnostic.IDE0005.severity = warning
        dotnet_diagnostic.IDE0004.severity = warning
        dotnet_diagnostic.IDE0011.severity = error
        dotnet_diagnostic.IDE0034.severity = warning
        dotnet_diagnostic.IDE0036.severity = warning
        dotnet_diagnostic.IDE0040.severity = error
        dotnet_diagnostic.IDE0037.severity = warning
        dotnet_diagnostic.IDE0090.severity = warning
        # autoformat profile:end
        """;

    private static string CreateRepository()
    {
        string root = Path.Combine(Path.GetTempPath(), "autoformat-correction-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        File.WriteAllText(Path.Combine(root, "Fixture.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(root, "Fixture.cs"), "class Fixture {}\n");
        return root;
    }

    private static void DeleteTree(string root)
    {
        if (!Directory.Exists(root)) { return; }
        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) { File.SetAttributes(path, FileAttributes.Normal); }
        Directory.Delete(root, recursive: true);
    }
}
