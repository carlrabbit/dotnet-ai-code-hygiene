using System.Diagnostics;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.ExecutionMetrics;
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
        await Assert.That(Lf(result)).Contains(Lf(expected));
    }

    // Layout (CORR-04): the canonical nested call, block lambda and conditional shape; short inner calls stay inline.
    [Test]
    public async Task NestedCallLambdaAndConditionalUseExactContinuationAndClosingIndentation()
    {
        const string source = "class Sample {\n    public void Run() {\n        root.SetAction(parse => Run(() => parse.GetValue(yoloAll) ? RunYolo(parse.GetValue(attestAudit), parse.GetValue(denyAudit), parse.GetValue(auditDirectory), parse.GetValue(output) ?? \"text\") : RunAutonomous(parse.GetValue(output) ?? \"text\")));\n        Console.WriteLine(\"done\");\n    }\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);
        string expected = """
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

        await Assert.That(Lf(result)).IsEqualTo(Lf(expected));
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
    }

    // Layout (CORR-04): a block lambda's braces align with the lambda's anchor and its body is one level deeper.
    [Test]
    public async Task BlockLambdaBracesAlignWithTheLambdaAndBodyIsOneLevelDeeper()
    {
        const string source = "class Sample {\n    void Run() {\n        Action act = () => { Work(); };\n    }\n    static void Work() { }\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(Lf(result)).Contains("        Action act = () =>\n        {\n            Work();\n        };");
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
    public async Task LongLogicalChainUsesLeadingOperatorsAtOneContinuationLevel()
    {
        const string source = "class Sample {\n    bool Check(Candidate candidate) => candidate.Subject.Identity == alphaValue && candidate.RuleIdentity == betaValue && candidate.GateIdentity == gammaValue && candidate.Final;\n}";
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("    bool Check(Candidate candidate) =>\n        candidate.Subject.Identity == alphaValue\n            && candidate.RuleIdentity == betaValue\n            && candidate.GateIdentity == gammaValue\n            && candidate.Final;");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
    }

    [Test]
    public async Task FinalLayoutSeparatesIndependentAndNewlyMultilineStatementsAndMembers()
    {
        const string source = """
            class Sample {
                const int A = 1;
                const int B = 2;
                int P { get; }
                int Q => 2;
                [Obsolete]
                int Decorated { get; }
                void Run(bool ready) {
                    int first = Create("this initializer is deliberately long enough to make this declaration wrap", second, third, fourth, fifth);
                    int second = 2;
                    if (ready) Work();
                    if (!ready) Work();
                    try { Work(); } catch { Work(); }
                    int Local() => 3;
                    Work();
                }
                int Create(string a, int b, int c, int d, int e) => 1;
                void Work() { }
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(Lf(result)).Contains("    const int A = 1;\n    const int B = 2;");
        await Assert.That(Lf(result)).Contains("int P { get; }\n\n    int Q => 2;");
        await Assert.That(Lf(result)).Contains("int Q => 2;\n\n    [Obsolete]\n    int Decorated { get; }");
        await Assert.That(Lf(result)).Contains("int first = Create(\n");
        await Assert.That(Lf(result)).Contains("        );\n\n        int second = 2;");
        await Assert.That(Lf(result)).Contains("if (ready) Work();\n\n        if (!ready) Work();");
        await Assert.That(Lf(result)).Contains("        int Local() => 3;\n\n        Work();");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
        await Assert.That(CSharpSyntaxTree.ParseText(result).GetDiagnostics().Any(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task LogicalChainsUseLeadingOperatorsAndRespectMixedPrecedenceAndThresholds()
    {
        const string source = """
            class Sample {
                bool Run(bool a, bool b, bool c, bool d, bool e, bool f) {
                    bool shortPair = a && b;
                    bool same = a && b && c;
                    bool mixed = a || b && c || d;
                    bool nested = a || (b && c);
                    bool deep = a || (b && c && d);
                    bool nestedDeep = a || (b && (c || d || e)) || f;
                    bool old = a ||
                        b ||
                        c;
                    return same && mixed && nested && deep && old;
                }
                bool Expr(bool a, bool b, bool c) => a && b && c;
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(Lf(result)).Contains("bool shortPair = a && b;");
        await Assert.That(Lf(result)).Contains("bool same = a\n            && b\n            && c;");
        await Assert.That(Lf(result)).Contains("bool mixed = a\n            || b && c\n            || d;");
        await Assert.That(Lf(result)).Contains("bool nested = a\n            || (b && c);");
        await Assert.That(Lf(result)).Contains("bool deep = a\n            || (\n                b\n                && c\n                && d\n            );");
        await Assert.That(Lf(result)).Contains("bool nestedDeep = a\n            || (\n                b\n                && (\n                    c\n                    || d\n                    || e\n                )\n            )\n            || f;");
        await Assert.That(Lf(result)).DoesNotContain("||\n");
        await Assert.That(Lf(result)).Contains("bool Expr(\n");
        await Assert.That(Lf(result)).Contains(") =>\n        a\n            && b\n            && c;");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
        string layoutOnly = CSharpCanonicalizer.ApplyReadabilityLayout(source, out _);
        string[] sourceTokens = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantTokens().Select(token => token.Text).ToArray();
        string[] layoutTokens = CSharpSyntaxTree.ParseText(layoutOnly).GetRoot().DescendantTokens().Select(token => token.Text).ToArray();
        await Assert.That(
            layoutTokens.SequenceEqual(sourceTokens, StringComparer.Ordinal)
        ).IsTrue();
        await Assert.That(CSharpSyntaxTree.ParseText(result).GetDiagnostics().Any(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
        string lf = source.ReplaceLineEndings("\n");
        string crlf = lf.ReplaceLineEndings("\r\n");
        string fromLf = CSharpCanonicalizer.ApplyReadabilityLayout(lf, out _);
        string fromCrlf = CSharpCanonicalizer.ApplyReadabilityLayout(crlf, out _);
        await Assert.That(fromCrlf).IsEqualTo(fromLf.ReplaceLineEndings("\r\n"));
        await Assert.That(fromLf.Contains('\n')).IsTrue();
        await Assert.That(fromLf.Contains('\r')).IsFalse();
        await Assert.That(fromCrlf.Contains("\r\n", StringComparison.Ordinal)).IsTrue();
        await Assert.That(fromCrlf.Replace("\r\n", "", StringComparison.Ordinal).Contains('\n')).IsFalse();
        await Assert.That(fromCrlf.Replace("\r\n", "", StringComparison.Ordinal).Contains('\r')).IsFalse();
        await Assert.That(CSharpCanonicalizer.ApplyReadabilityLayout(fromLf, out _)).IsEqualTo(fromLf);
        await Assert.That(CSharpCanonicalizer.ApplyReadabilityLayout(fromCrlf, out _)).IsEqualTo(fromCrlf);
    }

    [Test]
    public async Task LogicalPatternsAndCatchFiltersWrapAtLeadingOperators()
    {
        const string source = """
            class Sample {
                void Run(Exception error) {
                    if (error is IOException or JsonException or UnauthorizedAccessException) Work();
                    try { Work(); }
                    catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException) { Work(); }
                }
                void Work() { }
                bool IsIo(Exception error) => error is IOException or JsonException or UnauthorizedAccessException;
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(Lf(result)).Contains("if (error is IOException\n            or JsonException\n            or UnauthorizedAccessException) Work();");
        await Assert.That(Lf(result)).Contains("when (\n            ex is IOException\n                || ex is JsonException\n                || ex is UnauthorizedAccessException\n        )");
        await Assert.That(Lf(result)).Contains("bool IsIo(Exception error) =>\n        error is IOException\n            or JsonException\n            or UnauthorizedAccessException;");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
        await Assert.That(CSharpSyntaxTree.ParseText(result).GetDiagnostics().Any(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
    }

    [Test]
    public async Task TopLevelStatementBoundariesTreatUsingDeclarationsAsDeclarations()
    {
        const string source = "int first = 1;\nusing System.IO.MemoryStream stream = new System.IO.MemoryStream();\nint second = 2;\nConsole.WriteLine(first + second);\nif (args.Length > 0) Console.WriteLine(args[0]);";
        string result = Lf(CSharpCanonicalizer.Normalize(source, null, out _));

        await Assert.That(result).Contains("int first = 1;\nusing System.IO.MemoryStream stream = new System.IO.MemoryStream();\nint second = 2;");
        await Assert.That(result).Contains("int second = 2;\n\nConsole.WriteLine(first + second);");
        await Assert.That(result).Contains("Console.WriteLine(first + second);\n\nif (args.Length > 0)");
        await Assert.That(CSharpCanonicalizer.Normalize(result, null, out _)).IsEqualTo(result);
        await Assert.That(CSharpSyntaxTree.ParseText(result).GetDiagnostics().Any(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)).IsFalse();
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
            string upgraded = Lf(File.ReadAllText(config));
            await Assert.That(upgraded.StartsWith(unrelated, StringComparison.Ordinal)).IsTrue();
            await Assert.That(upgraded).Contains("csharp_preserve_single_line_statements = false");
            await Assert.That(upgraded).Contains("csharp_preserve_single_line_blocks = false");
            await Assert.That(upgraded).Contains("csharp_new_line_before_members_in_anonymous_types = true");

            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Ready);
            await Assert.That(Lf(File.ReadAllText(config))).IsEqualTo(upgraded);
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
            string upgraded = Lf(File.ReadAllText(config));
            await Assert.That(upgraded).StartsWith("root = true\n\n# autoformat profile:begin\n[*.cs]\nindent_style = space\n");
            await Assert.That(upgraded).Contains("dotnet_diagnostic.IDE0090.severity = warning\ncsharp_preserve_single_line_statements = false\ncsharp_preserve_single_line_blocks = false\ncsharp_new_line_before_members_in_anonymous_types = true\n# autoformat profile:end");
            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Ready);
        }
        finally { DeleteTree(root); }
    }

    // M0040 (AC-02): the M0034 expanded revision migrates by removing only the two retired owned severities. Content outside the
    // owned block, including a retired setting there, is preserved and no owned layout key is duplicated.
    [Test]
    public async Task ExpandedHistoricalBlockMigratesByRemovingOnlyRetiredSeveritiesAndPreservesOutsideContent()
    {
        string root = CreateRepository();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            const string outside = "root = true\n# user-owned policy\ndotnet_diagnostic.IDE0004.severity = suggestion\n";
            string expanded = Lf(PreviousBlock).Replace(AutoformatPolicy.EndMarker, "csharp_preserve_single_line_statements = false\ncsharp_preserve_single_line_blocks = false\ncsharp_new_line_before_members_in_anonymous_types = true\n" + AutoformatPolicy.EndMarker, StringComparison.Ordinal);
            File.WriteAllText(config, outside + expanded + "\n");

            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Upgraded);
            string upgraded = Lf(File.ReadAllText(config));
            await Assert.That(upgraded.StartsWith(outside, StringComparison.Ordinal)).IsTrue();
            string block = upgraded[upgraded.IndexOf(AutoformatPolicy.StartMarker, StringComparison.Ordinal)..];
            await Assert.That(block).DoesNotContain("dotnet_diagnostic.IDE0005.severity");
            await Assert.That(block).DoesNotContain("dotnet_diagnostic.IDE0004.severity");
            await Assert.That(block).Contains("dotnet_diagnostic.IDE0011.severity = error");
            await Assert.That(CountOccurrences(upgraded, "csharp_preserve_single_line_statements")).IsEqualTo(1);
            await Assert.That(AutoformatPolicy.Initialize(root)).IsEqualTo(AutoformatPolicy.PolicyInitialization.Ready);
        }
        finally { DeleteTree(root); }
    }

    // M0040 (AC-02): standalone formatting never migrates the block; a historical block gets an explicit init instruction and no write.
    [Test]
    public async Task StandalonePolicyCheckRequiresTheCurrentBlockAndNeverMigrates()
    {
        string root = CreateRepository();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            string original = "root = true\n" + Lf(PreviousBlock) + "\n";
            File.WriteAllText(config, original);

            ProductException? error = null;
            try { AutoformatPolicy.RequireCurrentManagedBlock(root); }
            catch (ProductException caught) { error = caught; }
            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("dotnet autoformat init");
            await Assert.That(File.ReadAllText(config)).IsEqualTo(original);

            _ = AutoformatPolicy.Initialize(root);
            AutoformatPolicy.RequireCurrentManagedBlock(root);
        }
        finally { DeleteTree(root); }
    }

    // M0040 (AC-04): a mutation validates the effective policy of its selected sources only; an unrelated conflicting source is not evaluated.
    [Test]
    public async Task SelectedMutationValidatesOnlyTheSelectedSourcesEffectivePolicy()
    {
        string root = CreateRepository();
        try
        {
            _ = AutoformatPolicy.Initialize(root);
            string other = Path.Combine(root, "Other");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, ".editorconfig"), "[*.cs]\ncsharp_preserve_single_line_statements = true\n");
            File.WriteAllText(Path.Combine(other, "Unrelated.cs"), "class Unrelated {}\n");

            using var session = new RepositorySession(root);
            AutoformatPolicy.ValidateSelectedMechanicalSettings(session, [Path.Combine(root, "Fixture.cs")]);

            ProductException? conflict = null;
            try { AutoformatPolicy.ValidateSelectedMechanicalSettings(session, [Path.Combine(other, "Unrelated.cs")]); }
            catch (ProductException error) { conflict = error; }
            await Assert.That(conflict).IsNotNull();
            await Assert.That(conflict!.Message).Contains("csharp_preserve_single_line_statements");
        }
        finally { DeleteTree(root); }
    }

    // M0040 (AC-04): an explicit file owned by its nearest project opens only that project, not every project in the repository.
    [Test]
    public async Task ExplicitFileAcquisitionOpensOnlyTheNearestProject()
    {
        string root = CreateRepository();
        try
        {
            string nested = Path.Combine(root, "Second");
            Directory.CreateDirectory(nested);
            File.WriteAllText(Path.Combine(nested, "Second.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(nested, "Second.cs"), "class Second {}\n");

            using var session = new RepositorySession(root);
            string file = Path.Combine(root, "Fixture.cs");
            var assigned = session.AssignTargets(session.ResolveTargets([file]), [file]);
            await Assert.That(assigned.Count).IsEqualTo(1);
            await Assert.That(session.Workspace.CurrentSolution.Projects.Count()).IsEqualTo(1);
        }
        finally { DeleteTree(root); }
    }

    // M0040 (AC-06): bounded parallel computation publishes notices in stable path order, and a repeat run changes nothing.
    [Test]
    public async Task ParallelFileProcessingPublishesNoticesInStablePathOrder()
    {
        string root = CreateRepository();
        try
        {
            string literal = new string('x', 150);
            var files = new List<string>();
            for (int i = 7; i >= 0; i--)
            {
                string file = Path.Combine(root, $"Long{i:D2}.cs");
                await File.WriteAllTextAsync(file, "class Long" + i + " { void Run() { Console.WriteLine(\"" + literal + "\"); } }\n");
                files.Add(file);
            }

            var seams = new CSharpSeams((_, _, _, _, _, _) => (0, string.Empty), null);
            RewriteResult first = AutoformatCoordinator.RunCSharp(root, "normalize", files.ToArray(), false, ExecutionInvocation.Disabled.Root, false, seams);
            string[] noticePaths = first.Notices.Select(notice => notice[..notice.IndexOf(':')]).ToArray();
            await Assert.That(string.Join(",", noticePaths)).IsEqualTo(string.Join(",", Enumerable.Range(0, 8).Select(i => $"Long{i:D2}.cs")));
            await Assert.That(string.Join(",", first.ChangedPaths)).IsEqualTo(string.Join(",", Enumerable.Range(0, 8).Select(i => $"Long{i:D2}.cs")));

            RewriteResult second = AutoformatCoordinator.RunCSharp(root, "normalize", files.ToArray(), false, ExecutionInvocation.Disabled.Root, false, seams);
            await Assert.That(second.ChangedCount).IsEqualTo(0);
        }
        finally { DeleteTree(root); }
    }

    // M0040 (F03): serial (one worker) and bounded parallel (four workers) processing of the same inputs publish identical bytes,
    // notices and selected/changed path order. The worker count is a per-instance seam over the production computation.
    [Test]
    public async Task SerialAndBoundedParallelProcessingProduceIdenticalOutputNoticesAndOrder()
    {
        string serialRoot = CreateRepository(), parallelRoot = CreateRepository();
        try
        {
            string[] serialFiles = WriteBoundaryInputs(serialRoot), parallelFiles = WriteBoundaryInputs(parallelRoot);
            RewriteResult serial = AutoformatCoordinator.RunCSharp(serialRoot, "normalize", serialFiles, false, ExecutionInvocation.Disabled.Root, false, new CSharpSeams(NoSdkPhase, null, ComputeWorkers: 1));
            RewriteResult parallel = AutoformatCoordinator.RunCSharp(parallelRoot, "normalize", parallelFiles, false, ExecutionInvocation.Disabled.Root, false, new CSharpSeams(NoSdkPhase, null, ComputeWorkers: 4));

            await Assert.That(serial.ChangedCount).IsGreaterThan(0);
            await Assert.That(string.Join("|", parallel.Notices)).IsEqualTo(string.Join("|", serial.Notices));
            await Assert.That(serial.Notices.Count).IsGreaterThan(0);
            await Assert.That(string.Join(",", parallel.SelectedPaths)).IsEqualTo(string.Join(",", serial.SelectedPaths));
            await Assert.That(string.Join(",", parallel.ChangedPaths)).IsEqualTo(string.Join(",", serial.ChangedPaths));
            foreach (string relative in serial.SelectedPaths)
            {
                await Assert.That(File.ReadAllBytes(Path.Combine(parallelRoot, relative)).SequenceEqual(File.ReadAllBytes(Path.Combine(serialRoot, relative)))).IsTrue();
            }
        }
        finally
        {
            DeleteTree(serialRoot);
            DeleteTree(parallelRoot);
        }
    }

    // M0040 (F03): a computation failure in the canonicalization phase publishes no source for that phase, even for files that
    // would have changed. The precondition run shows the same inputs do change without the injected failure.
    [Test]
    public async Task ComputationFailureInCanonicalizationPublishesNoSourceForThatPhase()
    {
        string root = CreateRepository(), control = CreateRepository();
        try
        {
            string[] files = WriteBoundaryInputs(root), controlFiles = WriteBoundaryInputs(control);
            RewriteResult precondition = AutoformatCoordinator.RunCSharp(control, "normalize", controlFiles, false, ExecutionInvocation.Disabled.Root, false, new CSharpSeams(NoSdkPhase, null));
            await Assert.That(precondition.ChangedPaths).Contains("Canon00.cs");

            var before = files.ToDictionary(path => path, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
            var seams = new CSharpSeams(NoSdkPhase, null, 4, (phase, path) =>
            {
                if (phase == "csharp-canonicalization" && path.EndsWith("Canon02.cs", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("injected canonicalization failure");
                }
            });
            await Assert.That(() => AutoformatCoordinator.RunCSharp(root, "normalize", files, false, ExecutionInvocation.Disabled.Root, false, seams)).Throws<InvalidOperationException>();
            foreach (string path in files)
            {
                await Assert.That(File.ReadAllBytes(path).SequenceEqual(before[path])).IsTrue();
            }
        }
        finally
        {
            DeleteTree(root);
            DeleteTree(control);
        }
    }

    // M0040 (F03): a computation failure in the final pass leaves the earlier published phases (canonicalization and the SDK
    // phase) inspectable, and publishes none of the failed final-pass output for any file.
    [Test]
    public async Task ComputationFailureInFinalPassLeavesEarlierPublishedPhasesInspectable()
    {
        string root = CreateRepository();
        try
        {
            string[] files = WriteBoundaryInputs(root);
            var afterSdk = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var seams = new CSharpSeams((_, _, phaseFiles, _, _, _) =>
            {
                foreach (string file in phaseFiles)
                {
                    File.AppendAllText(file, "// sdk-marker\n");
                    afterSdk[file] = File.ReadAllBytes(file);
                }

                return (0, string.Empty);
            }, null, 3, (phase, path) =>
            {
                if (phase == "final-csharp-layout" && path.EndsWith("Canon02.cs", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("injected final-pass failure");
                }
            });

            await Assert.That(() => AutoformatCoordinator.RunCSharp(root, "normalize", files, false, ExecutionInvocation.Disabled.Root, false, seams)).Throws<InvalidOperationException>();
            await Assert.That(afterSdk.Count).IsEqualTo(files.Length);
            foreach (string path in files)
            {
                // The file holds exactly the state the SDK phase published; the failed final pass published nothing.
                await Assert.That(File.ReadAllBytes(path).SequenceEqual(afterSdk[path])).IsTrue();
            }

            // The canonicalization phase was published before the SDK phase: its expression-body rewrite is still on disk.
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Canon00.cs"))).Contains("=>");
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, "Canon00.cs"))).Contains("// sdk-marker");
        }
        finally { DeleteTree(root); }
    }

    private static readonly Func<string, string, string[], string[], bool, string, (int ExitCode, string Output)> NoSdkPhase = (_, _, _, _, _, _) => (0, string.Empty);

    /// <summary>Writes canonicalizable (Canon) and long-line (Long) sources, returned in reverse name order so path ordering is exercised.</summary>
    private static string[] WriteBoundaryInputs(string root)
    {
        string literal = new string('y', 150);
        var files = new List<string>();
        for (int i = 3; i >= 0; i--)
        {
            string file = Path.Combine(root, "Canon" + i.ToString("D2") + ".cs");
            File.WriteAllText(file, "class Canon" + i + "\n{\n    int A() { return " + i + "; }\n}\n");
            files.Add(file);
        }

        for (int i = 7; i >= 0; i--)
        {
            string file = Path.Combine(root, "Long" + i.ToString("D2") + ".cs");
            File.WriteAllText(file, "class Long" + i + " { void Run() { Console.WriteLine(\"" + literal + "\"); } }\n");
            files.Add(file);
        }

        return files.ToArray();
    }

    // Policy (CORR-02): an ambiguous managed block with an owned key conflict is rejected without writing.
    [Test]
    public async Task AmbiguousManagedBlockIsRejectedWithoutChangingTheFile()
    {
        string root = CreateRepository();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            string original = "root = true\n" + Lf(PreviousBlock).Replace("[*.cs]\n", "[*.cs]\ncsharp_preserve_single_line_blocks = true\n", StringComparison.Ordinal) + "\n";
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

    // Real SDK regression (CORR-06): one reusable committed fixture. format and normalize start from the same committed input
    // under the clean-checkpoint rule; committed normalized output is a byte-identical fixed point; protected boundaries survive.
    [Test]
    public async Task SdkFixtureFormatAndNormalizeShareACleanInputAndNormalizeReachesAFixedPoint()
    {
        const string fixture = """
            using System;
            using System.Text;

            public sealed class Probe
            {
                public void Run(int value, bool a, bool b, bool c, bool d)
                {
                    int firstValue = 1; int secondValue = 2;
                    try { value++; } catch (Exception) { Work(); } finally { value = 0; }
                    Action act = () => { Work(); };
                    var items = new int[4];
                    items[0] = value;
                    Configure(firstValue, "text", secondValue > 0);
                    string protectedName = (string)Describe(value, 0, 0);
                    Console.WriteLine(Serialize(new { status = "report-complete", reportJson = "report.json" }, value));
                    Console.WriteLine(Scale(value));
                    Console.WriteLine(Describe(value, /* keep this note */ firstValue, secondValue));
                    bool allowed = a || b && c;
                    Console.WriteLine(allowed);
                    Console.WriteLine(a || b && c);
                    Console.WriteLine(d);
            #if DEBUG
                    Work();
            #endif
                    // autoformat:retain readability.visual-block -- keep this adjacent statement
                    Work();
                }

                private static void Configure(int first, string second, bool third) { }
                private static string Serialize(object payload, int value) => "";
                private static string Describe(int first, int second, int third) => "";
                private static void Work() { }

                // Unrelated eligible IDE0049 candidate (framework type name where a language keyword is preferred). It is outside the
                // allowlist, so the combined invocation must leave the framework name in place.
                private static int Scale(System.Int32 value) => value * 2;

                // Intermediate explicit-type expansion: `var` modernization makes the declaration overlong (126 columns) before
                // IDE0090 shortens the constructor to `new(...)`. The final constructor invocation must stay inline.
                private static ReportDefinitionCollectionBuilder Build(string sourceDocument, string outputPath, bool enabled)
                {
                    var report = new ReportDefinitionCollectionBuilder(sourceDocument, outputPath, enabled);
                    return report;
                }

                // Compact control flow (the ToolInstallationScope shape): the physical line is 127 columns and the constructor starts at
                // column 104, so a preliminary layout pass wraps its arguments. After SDK block expansion the return is short and the
                // corrected single-pass pipeline keeps `return new(null, null, null);` inline.
                private static Result Create(string workingDirectory, string selectedScope, bool enabledForCurrentUser)
                {
                    if (workingDirectory.Length > 0 && selectedScope.Length > 0 && enabledForCurrentUser) { return new(null, null, null); }
                    return default;
                }

                public sealed class ReportDefinitionCollectionBuilder
                {
                    public ReportDefinitionCollectionBuilder(string sourceDocument, string outputPath, bool enabled) { }
                }

                public sealed class Result
                {
                    public Result(string first, string second, string third) { }
                }
            }

            """;
        string root = await CreateGitRepositoryAsync();
        try
        {
            string project = Path.Combine(root, "Fixture.csproj"), source = Path.Combine(root, "Probe.cs");
            File.WriteAllText(source, fixture);
            await GitAsync(root, "add", "-A");
            await GitAsync(root, "commit", "-qm", "fixture input");
            _ = AutoformatPolicy.Initialize(root);
            // Retired severities and an unrelated enabled SDK diagnostic live outside the managed block. IDE0049 is enabled with an explicit
            // preference for predefined language keywords, so `System.Int32` in Scale is an eligible, unselected candidate.
            File.AppendAllText(Path.Combine(root, ".editorconfig"), "dotnet_diagnostic.IDE0049.severity = warning\ndotnet_style_predefined_type_for_locals_parameters_members = true\ndotnet_diagnostic.IDE0004.severity = warning\ndotnet_diagnostic.IDE0005.severity = warning\n");
            await GitAsync(root, "add", "-A");
            await GitAsync(root, "commit", "-qm", "policy checkpoint");
            using (Process restore = Process.Start(new ProcessStartInfo("dotnet", ["restore", project, "--ignore-failed-sources"]) { WorkingDirectory = root, UseShellExecute = false })!)
            {
                await restore.WaitForExitAsync();
                await Assert.That(restore.ExitCode).IsEqualTo(0);
            }

            // format: SDK whitespace only. It must leave compact catch clauses and block lambdas alone.
            RewriteResult formatted = AutoformatCoordinator.RunCSharp(root, "format", [source], false, ExecutionInvocation.Disabled.Root, true, null);
            string formattedText = File.ReadAllText(source).Replace("\r\n", "\n", StringComparison.Ordinal);
            await Assert.That(formatted.Notices.Count).IsEqualTo(0);
            await Assert.That(formattedText).Contains("catch (Exception) { Work(); }");
            await Assert.That(formattedText).Contains("Action act = () => { Work(); };");
            await Assert.That(formattedText).DoesNotContain("Configure(\n");

            // Restore the committed input so normalize starts from exactly the same bytes.
            await GitAsync(root, "checkout", "--", "Probe.cs");
            RewriteResult normalized = AutoformatCoordinator.RunCSharp(root, "normalize", [source], false, ExecutionInvocation.Disabled.Root, true, null);
            string text = File.ReadAllText(source).Replace("\r\n", "\n", StringComparison.Ordinal);
            await Assert.That(normalized.ChangedCount).IsEqualTo(1);
            await Assert.That(text).Contains("private static void Configure(\n        int first,\n        string second,\n        bool third\n    )");
            await Assert.That(text).Contains("catch (Exception)\n        {\n            Work();\n        }");
            await Assert.That(text).Contains("Action act = () =>\n        {\n            Work();\n        };");
            await Assert.That(text).Contains("int[] items = new int[4];");
            // Nested invocation with an anonymous object: the SDK expands the members; final layout keeps the enclosing
            // vertical argument list and the anonymous object's anchor-relative braces and members.
            await Assert.That(text).Contains("        Console.WriteLine(\n            Serialize(\n                new\n                {\n                    status = \"report-complete\",\n");
            await Assert.That(text).Contains("                },\n                value\n            )\n        );");
            // Intermediate explicit-type expansion: the final constructor stays inline (A2 preliminary layout left a vertical list).
            await Assert.That(text).Contains("        ReportDefinitionCollectionBuilder report = new(sourceDocument, outputPath, enabled);\n");
            await Assert.That(text).DoesNotContain("= new(\n");
            // Compact control flow: after SDK block expansion the short constructor return stays inline.
            await Assert.That(text).Contains("            return new(null, null, null);\n");
            await Assert.That(text).DoesNotContain("return new(\n");
            // Protected layout, exactly as the SDK and final layout leave it: the comment stays inside its argument list, the
            // directive keeps its statement on its own line, and the retained annotation sits directly above its statement
            // with no blank line inserted at the boundary.
            await Assert.That(text).Contains("        Console.WriteLine(Describe(value, /* keep this note */ firstValue, secondValue));\n");
            // M0040: the combined root invocation (whitespace then allowlisted style) indents the closing directive with its opening one.
            await Assert.That(text).Contains("        #if DEBUG\n        Work();\n        #endif\n        // autoformat:retain readability.visual-block -- keep this adjacent statement\n        Work();");
            await Assert.That(text).Contains("        bool allowed = a\n            || b && c;\n\n        Console.WriteLine(allowed);");
            await Assert.That(text).Contains("        Console.WriteLine(\n            a\n                || b && c\n        );\n\n        Console.WriteLine(d);");

            // M0040 protected cases: the unused using, the identity cast and the unrelated IDE0049 candidate are not consumed by the
            // retired or unselected rules, while the six allowlisted diagnostics still applied above.
            await Assert.That(text).Contains("using System;\nusing System.Text;\n");
            await Assert.That(text).Contains("string protectedName = (string)Describe(value, 0, 0);");
            await Assert.That(text).Contains("private static int Scale(System.Int32 value) => value * 2;");
            await Assert.That(text).DoesNotContain("Scale(int value)");

            // Commit the first normalized output: a second normalization must change nothing and reproduce the bytes.
            await GitAsync(root, "add", "-A");
            await GitAsync(root, "commit", "-qm", "normalized output");
            byte[] committed = File.ReadAllBytes(source);
            RewriteResult second = AutoformatCoordinator.RunCSharp(root, "normalize", [source], false, ExecutionInvocation.Disabled.Root, true, null);
            await Assert.That(second.ChangedCount).IsEqualTo(0);
            await Assert.That(File.ReadAllBytes(source).SequenceEqual(committed)).IsTrue();
        }
        finally { DeleteTree(root); }
    }


    private static int CountOccurrences(string text, string value) => (text.Length - text.Replace(value, "", StringComparison.Ordinal).Length) / value.Length;

    /// <summary>Newline-normalized text for comparing canonical output with LF expectations; the product output keeps the input's endings.</summary>
    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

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

    // Final-output notices (CORR-04/08): one overlong-line notice per file, from the final bytes, and no phase duplicates.
    [Test]
    public async Task FinalOutputLongLineNoticeIsReportedOncePerFile()
    {
        string root = CreateRepository();
        try
        {
            string file = Path.Combine(root, "Long.cs");
            string literal = new string('x', 150);
            await File.WriteAllTextAsync(file, "class Long { void Run() { Console.WriteLine(\"" + literal + "\"); } }\n");
            var seams = new CSharpSeams((_, _, _, _, _, _) => (0, string.Empty), null);

            RewriteResult result = AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams);

            await Assert.That(result.Notices.Count(notice => notice.Contains("remain over the 120-character", StringComparison.Ordinal))).IsEqualTo(1);
            await Assert.That(result.Notices.Count(notice => notice.StartsWith("Long.cs: ", StringComparison.Ordinal))).IsEqualTo(1);
        }
        finally { DeleteTree(root); }
    }

    // Restore safety (AUTO-04/05): a restore that edits a selected source file stops before any formatter runs and is not overwritten.
    [Test]
    public async Task RestoreThatChangesSourceStopsBeforeAnyFormatterAndIsNotOverwritten()
    {
        string root = CreateRepository();
        try
        {
            string file = Path.Combine(root, "Sample.cs");
            await File.WriteAllTextAsync(file, "class Sample { }\n");
            int phaseCalls = 0;
            var seams = new CSharpSeams((_, _, _, _, _, _) => { phaseCalls++; return (0, string.Empty); },
                workspace => { File.WriteAllText(file, "class Changed { }\n"); return (0, string.Empty); });

            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
            await Assert.That(phaseCalls).IsEqualTo(0);
            await Assert.That(File.ReadAllText(file)).IsEqualTo("class Changed { }\n");
        }
        finally { DeleteTree(root); }
    }

    // AUTO-04: restore that changes tracked configuration (.editorconfig) stops before any formatter and preserves the change.
    [Test]
    public async Task RestoreChangingTrackedEditorConfigStopsBeforeAnyPhaseAndPreservesIt()
    {
        string root = await CreateGitRepositoryAsync();
        try
        {
            string editorConfig = Path.Combine(root, ".editorconfig"), file = Path.Combine(root, "Sample.cs");
            await File.WriteAllTextAsync(editorConfig, "root = true\n");
            await File.WriteAllTextAsync(file, "class Sample { }\n");
            await GitAsync(root, "add", "-A");
            await GitAsync(root, "commit", "-q", "-m", "init");
            int phaseCalls = 0;
            var seams = new CSharpSeams((_, _, _, _, _, _) => { phaseCalls++; return (0, string.Empty); },
                _ => { File.WriteAllText(editorConfig, "root = false\n"); return (0, string.Empty); });

            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains(".editorconfig");
            await Assert.That(phaseCalls).IsEqualTo(0);
            await Assert.That(File.ReadAllText(editorConfig)).IsEqualTo("root = false\n");
        }
        finally { DeleteTree(root); }
    }

    // AUTO-04: restore that changes an unselected tracked source file is also caught, and the change is preserved.
    [Test]
    public async Task RestoreChangingUnselectedTrackedSourceStopsBeforeAnyPhase()
    {
        string root = await CreateGitRepositoryAsync();
        try
        {
            string file = Path.Combine(root, "Sample.cs"), other = Path.Combine(root, "Other.cs");
            await File.WriteAllTextAsync(file, "class Sample { }\n");
            await File.WriteAllTextAsync(other, "class Other { }\n");
            await GitAsync(root, "add", "-A");
            await GitAsync(root, "commit", "-q", "-m", "init");
            int phaseCalls = 0;
            var seams = new CSharpSeams((_, _, _, _, _, _) => { phaseCalls++; return (0, string.Empty); },
                _ => { File.WriteAllText(other, "class OtherChanged { }\n"); return (0, string.Empty); });

            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
            await Assert.That(phaseCalls).IsEqualTo(0);
            await Assert.That(File.ReadAllText(other)).IsEqualTo("class OtherChanged { }\n");
        }
        finally { DeleteTree(root); }
    }

    // AUTO-04: a pre-existing authorized edit to a selected file is not a restore change and does not block formatting.
    [Test]
    public async Task PreExistingAuthorizedEditIsNotTreatedAsARestoreChange()
    {
        string root = await CreateGitRepositoryAsync();
        try
        {
            string file = Path.Combine(root, "Sample.cs");
            await File.WriteAllTextAsync(file, "class Sample { }\n");
            await GitAsync(root, "add", "-A");
            await GitAsync(root, "commit", "-q", "-m", "init");
            await File.WriteAllTextAsync(file, "class Sample { int authorized; }\n");
            int phaseCalls = 0;
            var seams = new CSharpSeams((_, _, _, _, _, _) => { phaseCalls++; return (0, string.Empty); },
                _ => (0, string.Empty));

            AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams);

            await Assert.That(phaseCalls).IsGreaterThan(0);
        }
        finally { DeleteTree(root); }
    }

    // Restore ordering (AUTO-04): every restore root runs once before any SDK phase, and SDK phases then run with --no-restore.
    [Test]
    public async Task RestoreRunsBeforeAnyPhaseAndPhasesSkipRestore()
    {
        string root = CreateRepository();
        try
        {
            string file = Path.Combine(root, "Sample.cs");
            await File.WriteAllTextAsync(file, "class Sample { }\n");
            var events = new List<string>();
            var seams = new CSharpSeams((_, phase, _, _, noRestore, _) => { events.Add($"phase:{phase}:noRestore={noRestore}"); return (0, string.Empty); },
                workspace => { events.Add("restore"); return (0, string.Empty); });

            AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams);

            await Assert.That(events.FirstOrDefault()).IsEqualTo("restore");
            await Assert.That(events.Where(entry => entry.StartsWith("phase:", StringComparison.Ordinal)).All(entry => entry.EndsWith("noRestore=True", StringComparison.Ordinal))).IsTrue();
        }
        finally { DeleteTree(root); }
    }

    // Failed restore (AUTO-04): the run stops before any phase and leaves the source untouched.
    [Test]
    public async Task FailedRestoreStopsBeforeAnyPhaseAndLeavesSourceUntouched()
    {
        string root = CreateRepository();
        try
        {
            string file = Path.Combine(root, "Sample.cs");
            await File.WriteAllTextAsync(file, "class Sample { }\n");
            int phaseCalls = 0;
            var seams = new CSharpSeams((_, _, _, _, _, _) => { phaseCalls++; return (0, string.Empty); },
                _ => (1, "restore failed"));

            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
            await Assert.That(phaseCalls).IsEqualTo(0);
            await Assert.That(File.ReadAllText(file)).IsEqualTo("class Sample { }\n");
        }
        finally { DeleteTree(root); }
    }

    // Partial failure (AUTO-04): a combined SDK mutation that then fails stays inspectable and is named, never reverted.
    [Test]
    public async Task PartialStyleFailureLeavesTheMutationInspectableAndNamesTheFile()
    {
        string root = CreateRepository();
        try
        {
            string file = Path.Combine(root, "Fixture.cs");
            await File.WriteAllTextAsync(file, "class Fixture {}\n");
            var seams = new CSharpSeams((_, phase, _, _, _, _) =>
            {
                if (phase == "sdk-combined") { File.WriteAllText(file, "class StyleMutated { }\n"); return (1, "combined failed"); }
                return (0, string.Empty);
            }, null);

            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("sdk-combined");
            await Assert.That(error.Message).Contains("Fixture.cs");
            await Assert.That(File.ReadAllText(file)).IsEqualTo("class StyleMutated { }\n");
        }
        finally { DeleteTree(root); }
    }

    // One owner per phase (AUTO-02): with two projects under one root, each selected file is in exactly one batch per SDK phase.
    [Test]
    public async Task EachSelectedFileHasExactlyOneOwnerBatchInEverySdkPhase()
    {
        string root = CreateRepository();
        try
        {
            string nested = Path.Combine(root, "Second");
            Directory.CreateDirectory(nested);
            File.WriteAllText(Path.Combine(nested, "Second.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            string second = Path.Combine(nested, "Second.cs");
            File.WriteAllText(second, "class Second {}\n");
            string first = Path.Combine(root, "Fixture.cs");
            var calls = new List<(string Phase, string[] Files)>();
            var seams = new CSharpSeams((_, phase, files, _, _, _) => { calls.Add((phase, files)); return (0, string.Empty); }, null);

            AutoformatCoordinator.RunCSharp(root, "normalize", [first, second], false, ExecutionInvocation.Disabled.Root, false, seams);

            foreach (string phase in new[] { "sdk-combined" })
            {
                string[] owned = calls.Where(call => call.Phase == phase).SelectMany(call => call.Files).Select(Path.GetFullPath).ToArray();
                await Assert.That(owned.Count(path => path.Equals(Path.GetFullPath(first), StringComparison.OrdinalIgnoreCase))).IsEqualTo(1);
                await Assert.That(owned.Count(path => path.Equals(Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase))).IsEqualTo(1);
            }
        }
        finally { DeleteTree(root); }
    }

    // AUTO-04 (fail closed): with an established checkpoint, a failed tracked-state inspection throws; it is never an empty change list.
    [Test]
    public async Task FailedTrackedStateInspectionIsAnErrorWhenACheckpointExistsAndEmptyWithoutOne()
    {
        string root = await CreateGitRepositoryAsync();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "Sample.cs"), "class Sample { }\n");
            await GitAsync(root, "add", "-A");
            await GitAsync(root, "commit", "-q", "-m", "init");
            await File.WriteAllTextAsync(Path.Combine(root, ".git", "index"), "corrupt index");

            Exception? error = null;
            try { AutoformatGit.TrackedChangeFingerprints(ExecutionInvocation.Disabled.Root, root, requiresCheckpoint: true); }
            catch (Exception caught) { error = caught; }
            await Assert.That(error is EnvironmentException).IsTrue();

            // A controlled fixture without a checkpoint has no tracked state to compare; that boundary stays explicit.
            IReadOnlyDictionary<string, string> withoutCheckpoint = AutoformatGit.TrackedChangeFingerprints(ExecutionInvocation.Disabled.Root, root, requiresCheckpoint: false);
            await Assert.That(withoutCheckpoint.Count).IsEqualTo(0);
        }
        finally { DeleteTree(root); }
    }

    // AUTO-04: a restore that leaves the index unreadable stops before any phase; the modified source is preserved.
    [Test]
    public async Task RestoreThatCorruptsTheIndexStopsBeforeAnyPhaseAndPreservesSources()
    {
        string root = await CreateGitRepositoryAsync();
        try
        {
            string file = Path.Combine(root, "Sample.cs");
            await File.WriteAllTextAsync(file, "class Sample { }\n");
            await GitAsync(root, "add", "-A");
            await GitAsync(root, "commit", "-q", "-m", "init");
            int phaseCalls = 0;
            var seams = new CSharpSeams((_, _, _, _, _, _) => { phaseCalls++; return (0, string.Empty); },
                _ => { File.WriteAllText(Path.Combine(root, ".git", "index"), "corrupt index"); return (0, string.Empty); });

            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [file], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
            await Assert.That(phaseCalls).IsEqualTo(0);
            await Assert.That(File.ReadAllText(file)).IsEqualTo("class Sample { }\n");
        }
        finally { DeleteTree(root); }
    }

    // AUTO-01: automatic discovery never inventories a junction or symbolic link, so an outside source is never read or formatted.
    [Test]
    public async Task AutomaticDiscoveryNeverInventoriesALinkedSourceOutsideTheRepository()
    {
        string root = CreateRepository();
        string outside = Path.Combine(Path.GetTempPath(), "autoformat-outside-" + Guid.NewGuid().ToString("N"));
        string link = Path.Combine(root, "Linked");
        try
        {
            Directory.CreateDirectory(outside);
            await File.WriteAllTextAsync(Path.Combine(outside, "Escaped.cs"), "class Escaped { }\n");
            await File.WriteAllTextAsync(Path.Combine(root, "Inside.cs"), "class Inside { }\n");
            using (Process mklink = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, outside]) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
            {
                await mklink.WaitForExitAsync();
                await Assert.That(mklink.ExitCode).IsEqualTo(0);
            }

            using var session = new RepositorySession(root);
            string[] targets = session.ResolveTargets([]);

            await Assert.That(targets.Any(target => target.EndsWith("Escaped.cs", StringComparison.OrdinalIgnoreCase))).IsFalse();
            await Assert.That(targets.Any(target => target.EndsWith("Inside.cs", StringComparison.OrdinalIgnoreCase))).IsTrue();
        }
        finally
        {
            DeleteTree(root);
            if (Directory.Exists(outside)) { Directory.Delete(outside, recursive: true); }
        }
    }

    // AUTO-01: an explicit repository-relative file is owned by its nearest SDK project, even when invoked from a nested working
    // directory. The root project also globs the nested source, so an index-only choice would wrongly pick the shorter root path.
    [Test]
    [NotInParallel]
    public async Task ExplicitRelativeFileIsOwnedByItsNearestProjectRegardlessOfWorkingDirectory()
    {
        string root = CreateRepository();
        string nested = Path.Combine(root, "src", "Nested");
        try
        {
            Directory.CreateDirectory(nested);
            File.WriteAllText(Path.Combine(nested, "Nested.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(nested, "Probe.cs"), "class Probe { }\n");
            // The ownership oracle is the root-relative path with two competing projects (root and nested). The process working directory is
            // deliberately not changed: Environment.CurrentDirectory is process-global and would leak into concurrently running child processes.
            string relative = "src/Nested/Probe.cs";
            using var session = new RepositorySession(root);
            string[] targets = session.ResolveTargets([relative]);
            var assigned = session.AssignTargets(targets, [relative]);

            string owner = assigned[targets[0]].Project.FilePath!;
            await Assert.That(Path.GetFullPath(owner)).IsEqualTo(Path.GetFullPath(Path.Combine(nested, "Nested.csproj")));
        }
        finally { DeleteTree(root); }
    }

    // AUTO-01: one command-scoped inventory serves target selection and project acquisition; repeated use never walks again.
    [Test]
    public async Task RepositoryInventoryIsWalkedOnceAndReusedByTargetsAndProjects()
    {
        string root = CreateRepository();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "Fixture.cs"), "class Fixture {}\n");
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            using var session = new RepositorySession(root, invocation.Root);

            string[] first = session.ResolveTargets([]);
            string[] second = session.ResolveTargets([]);
            session.AssignTargets(first, []);
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

            await Assert.That(first.Length).IsGreaterThan(0);
            await Assert.That(second).IsEquivalentTo(first);
            await Assert.That(record.Spans.Count(span => span.Name == "repositoryInventory")).IsEqualTo(1);
        }
        finally { DeleteTree(root); }
    }

    // Reparse safety (AUTO-01): an explicit target reached through a junction is rejected before any read or phase.
    [Test]
    public async Task ExplicitTargetThroughAJunctionIsRejectedBeforeAnyReadOrPhase()
    {
        string root = CreateRepository();
        string outside = Path.Combine(Path.GetTempPath(), "autoformat-outside-" + Guid.NewGuid().ToString("N"));
        string link = Path.Combine(root, "Linked");
        try
        {
            Directory.CreateDirectory(outside);
            string outsideFile = Path.Combine(outside, "Escaped.cs");
            await File.WriteAllTextAsync(outsideFile, "class Escaped { }\n");
            using (Process mklink = Process.Start(new ProcessStartInfo("cmd", ["/c", "mklink", "/J", link, outside]) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
            {
                await mklink.WaitForExitAsync();
                await Assert.That(mklink.ExitCode).IsEqualTo(0);
            }
            int phaseCalls = 0;
            var seams = new CSharpSeams((_, _, _, _, _, _) => { phaseCalls++; return (0, string.Empty); }, null);

            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [Path.Combine(link, "Escaped.cs")], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
            await Assert.That(error!.Message).Contains("symbolic link or junction");
            await Assert.That(phaseCalls).IsEqualTo(0);
            await Assert.That(File.ReadAllText(outsideFile)).IsEqualTo("class Escaped { }\n");
        }
        finally
        {
            if (Directory.Exists(link)) { Directory.Delete(link, recursive: false); }
            DeleteTree(root);
            DeleteTree(outside);
        }
    }

    // Excluded target (AUTO-01): a selected file that the project removes from compilation is never handed to any SDK phase or rewritten.
    [Test]
    public async Task ExplicitFileRemovedFromCompilationIsNeverFormatted()
    {
        string root = CreateRepository();
        try
        {
            File.WriteAllText(Path.Combine(root, "Fixture.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><Compile Remove=\"Skip.cs\" /></ItemGroup></Project>");
            string skipped = Path.Combine(root, "Skip.cs");
            await File.WriteAllTextAsync(skipped, "class Skip { }\n");
            var phaseFiles = new List<string>();
            var seams = new CSharpSeams((_, _, files, _, _, _) => { phaseFiles.AddRange(files); return (0, string.Empty); }, null);

            try { AutoformatCoordinator.RunCSharp(root, "normalize", [skipped], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (ProductException) { }

            await Assert.That(phaseFiles.Any(path => Path.GetFileName(path).Equals("Skip.cs", StringComparison.OrdinalIgnoreCase))).IsFalse();
            await Assert.That(File.ReadAllText(skipped)).IsEqualTo("class Skip { }\n");
        }
        finally { DeleteTree(root); }
    }

    // Removed target (AUTO-01): an explicit path that no longer exists is rejected before any phase runs.
    [Test]
    public async Task RemovedExplicitTargetIsRejectedBeforeAnyPhase()
    {
        string root = CreateRepository();
        try
        {
            int phaseCalls = 0;
            var seams = new CSharpSeams((_, _, _, _, _, _) => { phaseCalls++; return (0, string.Empty); }, null);

            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(root, "normalize", [Path.Combine(root, "Removed.cs")], false, ExecutionInvocation.Disabled.Root, false, seams); }
            catch (Exception caught) { error = caught; }

            await Assert.That(error).IsNotNull();
            await Assert.That(phaseCalls).IsEqualTo(0);
        }
        finally { DeleteTree(root); }
    }

    // Read count (AUTO-05): snapshot and final pass each read a file exactly once; modernization reuses the snapshot bytes.
    [Test]
    public async Task SourceBytesAreReadOnceInTheSnapshotAndOnceInTheFinalPass()
    {
        string root = CreateRepository();
        try
        {
            string file = Path.Combine(root, "Fixture.cs");
            await File.WriteAllTextAsync(file, "class Fixture {}\n");
            ExecutionInvocation invocation = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            var seams = new CSharpSeams((_, _, _, _, _, _) => (0, string.Empty), _ => (0, string.Empty));

            AutoformatCoordinator.RunCSharp(root, "normalize", [file], true, invocation.Root, false, seams);
            ExecutionRecord record = invocation.Complete(ExecutionOutcome.Complete, 0);

            long Reads(string name) => record.Spans.Where(span => span.Name == name).Sum(span => span.Counters.GetValueOrDefault("fileReads"));
            await Assert.That(Reads("sourceSnapshot")).IsEqualTo(1);
            await Assert.That(Reads("modernize")).IsEqualTo(0);
            await Assert.That(Reads("finalPass")).IsEqualTo(1);
            // Invocation-owned selected-file total is added exactly once for the rewrite.
            await Assert.That(record.Workload.Counters.GetValueOrDefault("selectedFiles")).IsEqualTo(1);
        }
        finally { DeleteTree(root); }
    }

    // Rewrite outcomes (MET-01): a successful zero-target rewrite completes its span; a failed phase records failure, never success.
    [Test]
    public async Task ZeroTargetRewriteCompletesItsSpanAndAFailedPhaseRecordsFailure()
    {
        string empty = Path.Combine(Path.GetTempPath(), "autoformat-empty-" + Guid.NewGuid().ToString("N"));
        string failing = CreateRepository();
        try
        {
            Directory.CreateDirectory(Path.Combine(empty, ".git"));
            File.WriteAllText(Path.Combine(empty, "Fixture.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            ExecutionInvocation zero = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            AutoformatCoordinator.RunCSharp(empty, "normalize", [], false, zero.Root, false, new CSharpSeams((_, _, _, _, _, _) => (0, string.Empty), _ => (0, string.Empty)));
            ExecutionRecord zeroRecord = zero.Complete(ExecutionOutcome.Complete, 0);
            await Assert.That(zeroRecord.Spans.Single(span => span.Name == "rewrite.normalize").Outcome).IsEqualTo("complete");

            ExecutionInvocation failed = ExecutionInvocation.Begin("autoformat", "normalize", "test", null, null, ResourceProbe.Unavailable);
            var seams = new CSharpSeams((_, phase, _, _, _, _) => phase == "sdk-combined" ? (1, "failed") : (0, string.Empty), _ => (0, string.Empty));
            Exception? error = null;
            try { AutoformatCoordinator.RunCSharp(failing, "normalize", [Path.Combine(failing, "Fixture.cs")], true, failed.Root, false, seams); }
            catch (Exception caught) { error = caught; }
            ExecutionRecord failedRecord = failed.Complete(ExecutionOutcome.Failed, 2);

            await Assert.That(error).IsNotNull();
            await Assert.That(failedRecord.Spans.Single(span => span.Name == "rewrite.normalize").Outcome).IsEqualTo("failed");
        }
        finally
        {
            DeleteTree(empty);
            DeleteTree(failing);
        }
    }

    private static async Task<string> CreateGitRepositoryAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "autoformat-sdk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "Fixture.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(root, ".gitignore"), "obj/\nbin/\n");
        await GitAsync(root, "init", "-q", "-b", "main");
        await GitAsync(root, "config", "user.email", "test@example.invalid");
        await GitAsync(root, "config", "user.name", "Test");
        return root;
    }

    private static async Task GitAsync(string root, params string[] args)
    {
        using Process process = Process.Start(new ProcessStartInfo("git", args) { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) { throw new InvalidOperationException(await process.StandardError.ReadToEndAsync()); }
    }

    // Top-level statements (CORR-01): reassignment anywhere in the top-level scope keeps var; a stable top-level local converts.
    [Test]
    public async Task TopLevelReassignedLocalKeepsVarWhileStableTopLevelLocalConverts()
    {
        const string source = """
            var directory = new DirectoryInfo(path);
            Use(directory);
            directory = directory.Parent;
            var stable = new Widget();
            Use(stable);
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("var directory = new DirectoryInfo(path);");
        await Assert.That(result).Contains("Widget stable = new Widget();");
    }

    // Effective policy (CORR-02/05): a nested root = true boundary that removes the managed keys is rejected, and the
    // existing root policy bytes are unchanged.
    [Test]
    public async Task NestedRootBoundaryMissingManagedKeysRejectsUpgradeWithoutChangingPolicyBytes()
    {
        string root = CreateRepository();
        try
        {
            string config = Path.Combine(root, ".editorconfig");
            string original = "root = true\n" + PreviousBlock + "\n";
            File.WriteAllText(config, original);
            string nested = Path.Combine(root, "src");
            Directory.CreateDirectory(nested);
            File.WriteAllText(Path.Combine(nested, ".editorconfig"), "root = true\n[*.cs]\nindent_style = space\n");
            File.WriteAllText(Path.Combine(nested, "Nested.cs"), "class Nested {}\n");

            ProductException? rejected = null;
            try { _ = AutoformatPolicy.Initialize(root); }
            catch (ProductException error) { rejected = error; }

            await Assert.That(rejected).IsNotNull();
            await Assert.That(rejected!.Message).Contains("Missing effective mechanical setting");
            await Assert.That(File.ReadAllText(config)).IsEqualTo(original);
        }
        finally { DeleteTree(root); }
    }

    // Argument wrapping (CORR-04): an object initializer's length does not wrap a short constructor argument list;
    // a genuinely long argument list still uses the vertical layout.
    [Test]
    public async Task InitializerLengthDoesNotWrapAShortConstructorArgumentList()
    {
        const string source = """
            class Sample {
                void Run() {
                    Option<bool> yoloAll = new("--yolo-all") { Description = "A lengthy description that is deliberately long enough to exceed the soft target on its own line" };
                }
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(result).Contains("new(\"--yolo-all\")");
        await Assert.That(result).DoesNotContain("new(\n");
        await Assert.That(result).Contains("Description = \"A lengthy description");
    }

    [Test]
    public async Task GenuinelyLongArgumentListStillUsesTheVerticalLayout()
    {
        const string source = """
            class Sample {
                void Run() {
                    Console.WriteLine("first argument with enough words to make this invocation exceed the soft target", "second argument with enough words to make it longer still");
                }
            }
            """;
        string result = CSharpCanonicalizer.Normalize(source, null, out _);

        await Assert.That(Lf(result)).Contains("Console.WriteLine(\n");
        await Assert.That(Lf(result)).Contains("        \"first argument with enough words");
    }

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
