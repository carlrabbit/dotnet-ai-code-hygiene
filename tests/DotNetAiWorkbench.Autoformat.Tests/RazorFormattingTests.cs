using System.Text;
using DotNetAiWorkbench.Autoformat.Core;
using DotNetAiWorkbench.Autoformat.Core.Razor;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Tests;

/// <summary>
/// The in-process Razor layout contract through the real SDK parser: the independent oracles A–D, the E contrasts, the layout mechanics, the
/// encoding and newline rules, the post-edit proofs (which must reject injected illegal plans and outputs), the eligibility distinctions and the
/// discovery and host retry rules. Expected outputs are literal text from the milestone, never recorded from the formatter.
/// </summary>
public sealed class RazorFormattingTests
{
    internal const string OracleABefore = "<div class=\"editor\"><Toolbar><SaveButton/><CancelButton /></Toolbar><DocumentEditor Document=\"document\" IsReadOnly=\"isReadOnly\" OnChanged=\"HandleChangeAsync\"/></div>\n";
    internal const string OracleAAfter = "<div class=\"editor\">\n    <Toolbar>\n        <SaveButton />\n        <CancelButton />\n    </Toolbar>\n    <DocumentEditor\n        Document=\"document\"\n        IsReadOnly=\"isReadOnly\"\n        OnChanged=\"HandleChangeAsync\" />\n</div>\n";
    internal const string OracleBBefore = "@using  System.Collections.Generic\n@typeparam TItem\n@if (CanDisplay<TItem>()&&showEditor){\n<DocumentEditor Item=\"item\" />\n}else{\n<span>Loading...</span>\n}\n";
    internal const string OracleBAfter = "@using System.Collections.Generic\n@typeparam TItem\n\n@if (CanDisplay<TItem>() && showEditor)\n{\n    <DocumentEditor Item=\"item\" />\n}\nelse\n{\n    <span>Loading...</span>\n}\n";
    internal const string OracleCBefore = "@code {\nprivate int Count;\nprivate void Increment(){var value=Count+1;Count=value;}\n}\n";
    internal const string OracleCAfter = "@code\n{\n    private int Count;\n    private void Increment()\n    {\n        var value = Count + 1;\n        Count = value;\n    }\n}\n";
    internal const string OracleDBefore = "<div><input /><Component></Component><First/><Second/></div>\n<p>Hello <strong  class=\"name\">@Name</strong>!  @@literal</p>\n<pre>first\n  second</pre>\n";
    internal const string OracleDAfter = "<div>\n    <input />\n    <Component></Component>\n    <First />\n    <Second />\n</div>\n<p>Hello <strong class=\"name\">@Name</strong>!  @@literal</p>\n<pre>first\n  second</pre>\n";

    [Test]
    public async Task OracleAFormatsToTheLiteralExpectedStructure()
    {
        await Assert.That(RazorTestSupport.Format(OracleABefore)).IsEqualTo(OracleAAfter);
    }

    [Test]
    public async Task OracleBFormatsDirectivesAndControlFlowToTheLiteralExpectedStructure()
    {
        await Assert.That(RazorTestSupport.Format(OracleBBefore)).IsEqualTo(OracleBAfter);
    }

    [Test]
    public async Task OracleCFormatsMembersAndLeavesVarUnchanged()
    {
        await Assert.That(RazorTestSupport.Format(OracleCBefore)).IsEqualTo(OracleCAfter);
    }

    [Test]
    public async Task OracleDKeepsProtectedContrastsAndVoidAndPairedForms()
    {
        await Assert.That(RazorTestSupport.Format(OracleDBefore)).IsEqualTo(OracleDAfter);
    }

    [Test]
    public async Task FormattedOutputIsAFixedPointOfTwoFreshPlansOfTheSameInput()
    {
        string first = RazorTestSupport.Format(OracleABefore);
        string second = RazorTestSupport.Format(OracleABefore);
        await Assert.That(second).IsEqualTo(first);
    }

    [Test]
    public async Task AlreadyCanonicalSourceHasZeroEditsAndIsUnchanged()
    {
        RazorLayoutPlan plan = RazorTestSupport.Plan(OracleAAfter);
        await Assert.That(plan.Changed).IsFalse();
        await Assert.That(plan.Edits.Count).IsEqualTo(0);
    }

    [Test]
    public async Task LongTwoAttributeTagWrapsAtTheOneHundredTwentyColumnThreshold()
    {
        string alpha = new('a', 60);
        string beta = new('b', 40);
        string input = $"<Widget Alpha=\"{alpha}\" Beta=\"{beta}\" />\n";
        string expected = $"<Widget\n    Alpha=\"{alpha}\"\n    Beta=\"{beta}\" />\n";
        await Assert.That(RazorTestSupport.Format(input)).IsEqualTo(expected);
    }

    [Test]
    public async Task TwoAttributesStayOnOneLineWhileTheyFit()
    {
        await Assert.That(RazorTestSupport.Format("<Widget A=\"1\"   B=\"2\"/>\n")).IsEqualTo("<Widget A=\"1\" B=\"2\" />\n");
    }

    [Test]
    public async Task AttributeSpacingAroundEqualsIsRemovedAndValueBytesArePreserved()
    {
        // The exact example of the amendment: spaces around '=' are tag syntax, the doubled spaces inside values are value bytes.
        string actual = RazorTestSupport.Format("<Widget A = \"a  b\" B=\"@(x +  y)\" C=\"c\"/>\n");
        await Assert.That(actual).IsEqualTo("<Widget\n    A=\"a  b\"\n    B=\"@(x +  y)\"\n    C=\"c\" />\n");
    }

    [Test]
    public async Task DirectiveAndAttributeKeysAndLambdasAreWrappedWithoutChangingTheirContents()
    {
        string input = "<DocumentEditor @key=\"item.Id\" Item=\"item\" OnChanged=\"@(() => Handle(item))\" @attributes=\"attributes\"></DocumentEditor>\n";
        string expected = "<DocumentEditor\n    @key=\"item.Id\"\n    Item=\"item\"\n    OnChanged=\"@(() => Handle(item))\"\n    @attributes=\"attributes\"></DocumentEditor>\n";
        await Assert.That(RazorTestSupport.Format(input)).IsEqualTo(expected);
    }

    [Test]
    public async Task ExplicitExpressionInATextOnlyElementGetsInternalLayoutOnly()
    {
        await Assert.That(RazorTestSupport.Format("<span>@(1+2)</span>\n")).IsEqualTo("<span>@(1 + 2)</span>\n");
    }

    [Test]
    public async Task ExplicitExpressionInMixedContentIsProtected()
    {
        await Assert.That(RazorTestSupport.Format("<p>Total @(1+2) now</p>\n")).IsEqualTo("<p>Total @(1+2) now</p>\n");
    }

    [Test]
    public async Task OpaquePreBodyAndItsDescendantTagKeepTheirExactBytesInsideMixedContent()
    {
        const string input = "<div>Before <pre><b  class=\"x\">z</b></pre> after</div>\n";
        await Assert.That(RazorTestSupport.Format(input)).IsEqualTo(input);
    }

    [Test]
    public async Task OpaqueTextareaBodyWithDoubledSpacesAndNestedTagIsNotRewrittenInMixedContent()
    {
        const string input = "<p>Hi <textarea>  a  <b  class=\"x\">z</b>  </textarea> there</p>\n";
        await Assert.That(RazorTestSupport.Format(input)).IsEqualTo(input);
    }

    [Test]
    public async Task EmptyElementSequenceInsideSectionNormalizesToMultilineChildren()
    {
        await Assert.That(RazorTestSupport.Format("<section><A/><B/></section>\n"))
            .IsEqualTo("<section>\n    <A />\n    <B />\n</section>\n");
    }

    [Test]
    public async Task TextIslandInAnOrdinaryContainerKeepsItsBytesWhileSiblingsFormat()
    {
        await Assert.That(RazorTestSupport.Format("<div>\n<text>a  <b  class=\"x\">z</b></text>\n<span>x</span></div>\n"))
            .IsEqualTo("<div>\n    <text>a  <b  class=\"x\">z</b></text>\n    <span>x</span>\n</div>\n");
    }

    [Test]
    public async Task TextIslandAndAtColonLiteralInsideAControlBodyKeepTheirBytes()
    {
        string output = RazorTestSupport.Format("@if (ready)\n{\n<text>literal  <b  class=\"x\">z</b></text>\n  @:literal  text\n}\n");
        await Assert.That(output).Contains("<text>literal  <b  class=\"x\">z</b></text>");
        await Assert.That(output).Contains("  @:literal  text");
    }

    [Test]
    public async Task DirectiveSpacingIsCanonicalizedOnlyAfterTheDirectiveName()
    {
        await Assert.That(RazorTestSupport.Format("@inject  IFoo  Foo\n")).IsEqualTo("@inject IFoo  Foo\n");
    }

    [Test]
    public async Task MalformedElementSkipsTheWholeFileWithItsPosition()
    {
        RazorLayoutPlan plan = RazorTestSupport.Plan("<div>\n<DocumentEditor><span>x</span>\n</div>\n");
        await Assert.That(plan.Skip).IsNotNull();
        await Assert.That(plan.Skip!.Line).IsEqualTo(2);
        await Assert.That(plan.Skip.Column).IsEqualTo(1);
        await Assert.That(plan.Changed).IsFalse();
    }

    [Test]
    public async Task CaseSensitiveComponentWithoutEndTagSkipsButLowercaseVoidElementIsAccepted()
    {
        await Assert.That(RazorTestSupport.Plan("<div><Input></div>\n").Skip).IsNotNull();
        RazorLayoutPlan lowercase = RazorTestSupport.Plan("<div><input></div>\n");
        await Assert.That(lowercase.Skip).IsNull();
        await Assert.That(lowercase.Proposed).IsEqualTo("<div>\n    <input>\n</div>\n");
    }

    [Test]
    public async Task RawStringWithFakeTagsAndBracesKeepsItsBytesWhileSiblingMarkupFormats()
    {
        string input = "@code {\n    private string Example = \"\"\"<FakeTag /> } \"\"\";\n}\n<div><span>x</span></div>\n";
        RazorLayoutPlan plan = RazorTestSupport.Plan(input);
        await Assert.That(plan.Skip).IsNull();
        await Assert.That(plan.Proposed.Contains("\"\"\"<FakeTag /> } \"\"\";", StringComparison.Ordinal)).IsTrue();
        await Assert.That(plan.Proposed.Contains("<div>\n    <span>x</span>\n</div>", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task ModernRoslynTokenizerIsEffectiveOnTheRealSdkHost()
    {
        await Assert.That(RazorTestSupport.Host.EffectiveRoslynTokenizer).IsTrue();
    }

    [Test]
    public async Task MultiLineRawStringInsideCodeIsEligibleWithItsLiteralKeptAndTheSiblingFormatted()
    {
        // A6: the same input that the former tokenizer-false configuration reported as unterminated now parses with no diagnostics.
        const string input = "@code {\n    private string A = \"\"\"\n<FakeTag /> \n\"\"\";\n}\n<div><span>x</span></div>\n";
        await Assert.That(RazorTestSupport.Host.Parse(input, "Probe.razor").HasDiagnostics).IsFalse();
        RazorLayoutPlan plan = RazorTestSupport.Plan(input);
        await Assert.That(plan.Skip).IsNull();
        await Assert.That(plan.Proposed.Contains("\"\"\"\n<FakeTag /> \n\"\"\";", StringComparison.Ordinal)).IsTrue();
        await Assert.That(plan.Proposed.Contains("<div>\n    <span>x</span>\n</div>\n", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task InactiveConditionalBranchWithFakeMarkupIsProtectedAndTheSectionFormats()
    {
        const string conditional = "#if false\n    <FakeTag  X=\"a  b\"/>\n#else\n    private int Count;\n#endif";
        RazorLayoutPlan plan = RazorTestSupport.Plan("@code {\n" + conditional + "\n}\n<section><A/><B/></section>\n");
        await Assert.That(plan.Skip).IsNull();
        await Assert.That(plan.Proposed.Contains(conditional, StringComparison.Ordinal)).IsTrue();
        await Assert.That(plan.Proposed.Contains("<section>\n    <A />\n    <B />\n</section>\n", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task MisplacedPreprocessorDirectiveAwayFromLineStartIsSkippedWithItsPosition()
    {
        // A non-leading #if is a real parser error on the modern host: the file is skipped, not repaired.
        RazorLayoutPlan plan = RazorTestSupport.Plan("@code {\n    private int A; #if DEBUG\n    private int B;\n#endif\n}\n<div><span>x</span></div>\n");
        await Assert.That(plan.Skip).IsNotNull();
    }

    [Test]
    public async Task EmbeddedMultiLineLiteralKeepsTheMemberBlockUnchangedWithANotice()
    {
        RazorLayoutPlan plan = RazorTestSupport.Plan("@code {\n    private string s = @\"<FakeTag />\n  keep   spacing\";\n    private int Add(int a,int b){return a+b;}\n}\n");
        await Assert.That(plan.Skip).IsNull();
        await Assert.That(plan.Proposed.Contains("  keep   spacing", StringComparison.Ordinal)).IsTrue();
        await Assert.That(plan.Notices.Count).IsEqualTo(1);
        await Assert.That(plan.Notices[0].Contains("kept unchanged", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task CrlfSourceReceivesCrlfStructuralBreaksAndKeepsItsEndingAtEndOfFile()
    {
        string actual = RazorTestSupport.Format("<div><A/><B/></div>\r\n");
        await Assert.That(actual).IsEqualTo("<div>\r\n    <A />\r\n    <B />\r\n</div>\r\n");
    }

    [Test]
    public async Task LfSourceStaysLfWhenItHasNoNewline()
    {
        await Assert.That(RazorTestSupport.Format("<div><A/></div>")).IsEqualTo("<div>\n    <A />\n</div>");
    }

    [Test]
    public async Task SurrogatePairInProtectedMarkupIsPreservedExactly()
    {
        const string input = "<p>\U0001F600 @Name</p>\n";
        await Assert.That(RazorTestSupport.Format(input)).IsEqualTo(input);
    }

    [Test]
    public async Task ProtectedSpanBoundariesMapInsertionsAtStartAndEndAsSpecified()
    {
        var edits = new[] { new RazorEdit(5, 5, "ZZ", "gap") };
        // An insertion at the start of a span lies before its bytes, so the start moves; an insertion at its end lies after them.
        await Assert.That(RazorLayoutVerifier.MapStart(5, edits)).IsEqualTo(7);
        await Assert.That(RazorLayoutVerifier.MapEnd(5, edits)).IsEqualTo(5);
        await Assert.That(RazorLayoutVerifier.MapEnd(9, edits)).IsEqualTo(11);
    }

    [Test]
    public async Task OverlappingEditsAreRejectedAndNothingIsPublished()
    {
        var edits = new List<RazorEdit> { new(0, 4, "a", "gap"), new(3, 6, "b", "tag") };
        await Assert.That(() => RazorLayoutPlanner.OrderEdits(edits, [])).Throws<RazorAdapterException>();
    }

    [Test]
    public async Task EditCrossingAProtectedSpanIsRejected()
    {
        var edits = new List<RazorEdit> { new(2, 8, "x", "gap") };
        await Assert.That(() => RazorLayoutPlanner.OrderEdits(edits, [(5, 10)])).Throws<RazorAdapterException>();
    }

    [Test]
    public async Task VerifierRejectsAChangedAttributeValueEvenWhenEveryTokenKindIsKept()
    {
        RazorDocument original = RazorTestSupport.Host.Parse("<div class=\"a  b\"></div>\n", "T.razor");
        await Assert.That(() => RazorLayoutVerifier.Verify(original, "<div class=\"a b\"></div>\n", [], [], text => RazorTestSupport.Host.Parse(text, "T.razor"))).Throws<RazorAdapterException>();
    }

    [Test]
    public async Task VerifierRejectsAReparentedElement()
    {
        RazorDocument original = RazorTestSupport.Host.Parse("<div><A /></div>\n", "T.razor");
        await Assert.That(() => RazorLayoutVerifier.Verify(original, "<div></div><A />\n", [], [], text => RazorTestSupport.Host.Parse(text, "T.razor"))).Throws<RazorAdapterException>();
    }

    [Test]
    public async Task VerifierRejectsAnOutputThatIntroducesAParserError()
    {
        RazorDocument original = RazorTestSupport.Host.Parse("<div><span></span></div>\n", "T.razor");
        await Assert.That(() => RazorLayoutVerifier.Verify(original, "<div><span></div></span>\n", [], [], text => RazorTestSupport.Host.Parse(text, "T.razor"))).Throws<RazorAdapterException>();
    }

    [Test]
    public async Task VerifierAcceptsALayoutOnlyChange()
    {
        RazorDocument original = RazorTestSupport.Host.Parse("<div><A /></div>\n", "T.razor");
        string proposed = "<div>\n    <A />\n</div>\n";
        RazorLayoutVerifier.Verify(original, proposed, [], [], text => RazorTestSupport.Host.Parse(text, "T.razor"));
        await Assert.That(proposed.Contains("<A />", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task WarningOnlyDiagnosticDoesNotDisqualifyASafeFile()
    {
        RazorDocument document = RazorTestSupport.Host.Parse("<div><span>x</span></div>\n", "T.razor");
        RazorDocument warned = document with { Diagnostics = [new RazorDiagnostic(0, 1, "Warning", "warning only")] };
        await Assert.That(RazorSourceEligibility.Classify(warned)).IsNull();
        RazorDocument errored = document with { Diagnostics = [new RazorDiagnostic(0, 1, "Error", "a real error")] };
        await Assert.That(RazorSourceEligibility.Classify(errored)).IsNotNull();
    }

    [Test]
    public async Task UtfEightBomRoundTripsExactly()
    {
        byte[] bytes = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("<p>x</p>\n")];
        await Assert.That(RazorEncoding.TryDecode(bytes, out RazorText? text, out _)).IsTrue();
        await Assert.That(text!.Encode(text.Text).AsSpan().SequenceEqual(bytes)).IsTrue();
    }

    [Test]
    public async Task Utf16LittleEndianBomRoundTripsExactly()
    {
        byte[] bytes = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("<p>\U0001F600</p>\n")];
        await Assert.That(RazorEncoding.TryDecode(bytes, out RazorText? text, out _)).IsTrue();
        await Assert.That(text!.Text).IsEqualTo("<p>\U0001F600</p>\n");
        await Assert.That(text.Encode(text.Text).AsSpan().SequenceEqual(bytes)).IsTrue();
    }

    [Test]
    public async Task InvalidUtfEightIsUnsupportedAndNotDecoded()
    {
        bool decoded = RazorEncoding.TryDecode([0x3C, 0xFF, 0x3E], out RazorText? text, out string reason);
        await Assert.That(decoded).IsFalse();
        await Assert.That(text).IsNull();
        await Assert.That(reason.Length > 0).IsTrue();
    }

    [Test]
    public async Task PreservewhitespaceTextMidLineIsAParserErrorAndTheFileIsSkippedFailClosed()
    {
        // The SDK parser treats a `preservewhitespace` directive that is not at line start as malformed, so the planner skips the file.
        // A comment that holds the same text on its own line is not a directive and is not the subject of this test.
        RazorLayoutPlan plan = RazorTestSupport.Plan("<p>\"@preservewhitespace true\"</p>\n");
        await Assert.That(plan.Skip).IsNotNull();
        await Assert.That(plan.Skip!.Reason.Contains("preservewhitespace", StringComparison.Ordinal)).IsTrue();
        await Assert.That(plan.Changed).IsFalse();
    }

    [Test]
    public async Task DiscoveryParsesTheEnglishBasePathWithSpacesAndRequiresTheFiles()
    {
        string sdk = CreateSdkLayout("sdk with spaces", "11.0.100");
        string output = $".NET SDK:\n Version:           11.0.100\n Commit:            x\n\nRuntime Environment:\n  OS Name:     Windows\n  Base Path:   {sdk}\\\n";
        RazorSdkIdentity identity = RazorSdkDiscovery.Parse(output);
        await Assert.That(identity.Version).IsEqualTo("11.0.100");
        await Assert.That(identity.BasePath).IsEqualTo(sdk);
    }

    [Test]
    public async Task DiscoveryRefusesAMissingOrAmbiguousBasePath()
    {
        string sdk = CreateSdkLayout("ambiguous", "11.0.100");
        string missing = ".NET SDK:\n Version: 11.0.100\n\nRuntime Environment:\n  OS Name: Windows\n";
        string ambiguous = $".NET SDK:\n Version: 11.0.100\n\nRuntime Environment:\n  Base Path: {sdk}\n  Base Path: {sdk}\n";
        await Assert.That(() => RazorSdkDiscovery.Parse(missing)).Throws<EnvironmentException>();
        await Assert.That(() => RazorSdkDiscovery.Parse(ambiguous)).Throws<EnvironmentException>();
    }

    [Test]
    public async Task DiscoveryRefusesAVersionDirectoryThatDisagreesWithTheReportedVersion()
    {
        string sdk = CreateSdkLayout("11.0.100", "11.0.100");
        string output = $".NET SDK:\n Version: 11.0.101\n\nRuntime Environment:\n  Base Path: {sdk}\n";
        await Assert.That(() => RazorSdkDiscovery.Parse(output)).Throws<EnvironmentException>();
    }

    [Test]
    public async Task HostProviderRetriesDiscoveryOnceAndSucceeds()
    {
        int discoveries = 0;
        RazorCompilerHost? created = null;
        var seams = new RazorSeams(
            (_, root) =>
            {
                discoveries++;
                if (discoveries == 1) { throw new EnvironmentException("first discovery failed"); }
                return RazorSdkDiscovery.Discover(ExecutionInvocation.Disabled.Root, root);
            },
            (identity, root) => created = RazorCompilerHost.Create(identity, root));
        using var provider = new RazorHostProvider(Path.GetTempPath(), ExecutionInvocation.Disabled.Root, seams);
        RazorCompilerHost host = provider.Host;
        await Assert.That(host).IsNotNull();
        await Assert.That(discoveries).IsEqualTo(2);
        await Assert.That(provider.DiscoveryAttempts).IsEqualTo(2);
        await Assert.That(created).IsNotNull();
    }

    [Test]
    public async Task HostProviderRetriesInitializationOnceAndSucceeds()
    {
        int creations = 0;
        var seams = new RazorSeams(
            (_, root) => RazorSdkDiscovery.Discover(ExecutionInvocation.Disabled.Root, root),
            (identity, root) =>
            {
                creations++;
                if (creations == 1) { throw new RazorAdapterException("first initialization failed"); }
                return RazorCompilerHost.Create(identity, root);
            });
        using var provider = new RazorHostProvider(Path.GetTempPath(), ExecutionInvocation.Disabled.Root, seams);
        await Assert.That(provider.Host).IsNotNull();
        await Assert.That(creations).IsEqualTo(2);
    }

    [Test]
    public async Task HostProviderDoubleFailureMakesExactlyTwoDiscoveriesAndNamesBothReasons()
    {
        int discoveries = 0;
        var seams = new RazorSeams((_, _) => { discoveries++; throw new EnvironmentException($"attempt {discoveries} failed"); }, (identity, root) => throw new RazorAdapterException("unused"));
        using var provider = new RazorHostProvider(Path.GetTempPath(), ExecutionInvocation.Disabled.Root, seams);
        ProductException? error = LifecycleTestSupport.Capture(() => _ = provider.Host);
        await Assert.That(discoveries).IsEqualTo(2);
        await Assert.That(error).IsNotNull();
        await Assert.That(error!.Message.Contains("First attempt: attempt 1 failed", StringComparison.Ordinal)).IsTrue();
        await Assert.That(error.Message.Contains("Second attempt: attempt 2 failed", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task ControlFlowAndNestedGenericExpressionsKeepTheirTokensLiteralsAndComments()
    {
        // Header and clause gaps are laid out; the generic expression, the string literal with doubled spaces and the trailing comment are preserved.
        const string input = "@code {\n    private void Run(List<Dictionary<string, int>> items){try{Work<List<int>>(\"a  b\"); // keep\n}catch(Exception ex){Log(ex);}finally{Done();}foreach(var item in items){Use(item);}}\n}\n";
        RazorLayoutPlan plan = RazorTestSupport.Plan(input);
        await Assert.That(plan.Skip).IsNull();
        string output = plan.Proposed;
        await Assert.That(output.Contains("catch (Exception ex)", StringComparison.Ordinal)).IsTrue();
        await Assert.That(output.Contains("finally", StringComparison.Ordinal)).IsTrue();
        await Assert.That(output.Contains("foreach (var item in items)", StringComparison.Ordinal)).IsTrue();
        await Assert.That(output.Contains("Work<List<int>>(\"a  b\")", StringComparison.Ordinal)).IsTrue();
        await Assert.That(output.Contains("// keep", StringComparison.Ordinal)).IsTrue();
        await Assert.That(RazorTestSupport.Plan(output).Proposed).IsEqualTo(output);
    }

    [Test]
    public async Task M0045F2RawStringFixtureParsesCleanlyAndKeepsItsLiteralBytesWithTheDirectiveRemoved()
    {
        // A2 item 6: the accepted M0045 F2 fixture, with the strict directive removed so the parser/layout check is not masked by policy.
        string fixture = NativeText.ReadAllTextLf(RepositoryFile("docs/research/experiments/M0045/probe/inputs/f2-protected-lf.razor"));
        string withoutDirective = fixture.Replace("@preservewhitespace true\n", string.Empty, StringComparison.Ordinal);
        RazorLayoutPlan plan = RazorTestSupport.Plan(withoutDirective);
        await Assert.That(plan.Skip).IsNull();
        await Assert.That(plan.Proposed.Contains("private string Example = \"\"\"<FakeTag /> } \"\"\";", StringComparison.Ordinal)).IsTrue();
        await Assert.That(plan.Proposed.Contains("@* <NotMarkup /> *@", StringComparison.Ordinal)).IsTrue();
        await Assert.That(plan.Proposed.Contains("<!-- <AlsoNotMarkup /> -->", StringComparison.Ordinal)).IsTrue();
        await Assert.That(plan.Proposed.Contains("private string Other = \"<FakeAgain />\";", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task M0045F2RawStringFixtureWithTheDirectivePresentIsNotMisclassifiedByTheParser()
    {
        // The directive is a policy concern for the workflow; the parser must still accept the fixture, so the plan is not a parser skip.
        string fixture = NativeText.ReadAllTextLf(RepositoryFile("docs/research/experiments/M0045/probe/inputs/f2-protected-lf.razor"));
        RazorLayoutPlan plan = RazorTestSupport.Plan(fixture);
        await Assert.That(plan.Skip).IsNull();
    }

    /// <summary>Finds a repository-relative file by walking up from the test assembly directory to the directory that holds the solution.</summary>
    private static string RepositoryFile(string relative)
    {
        for (string? directory = AppContext.BaseDirectory; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            string candidate = Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate)) { return candidate; }
        }

        throw new FileNotFoundException("Repository fixture not found: " + relative);
    }

    /// <summary>A directory with the four files the adapter requires, under a root of the given name (the leaf names the version).</summary>
    private static string CreateSdkLayout(string leaf, string version)
    {
        string directory = Path.Combine(Path.GetTempPath(), "razor-sdk-" + Guid.NewGuid().ToString("N"), leaf);
        foreach (string relative in new[]
        {
            RazorSdkDiscovery.CompilerRelativePath, RazorSdkDiscovery.UtilitiesRelativePath, RazorSdkDiscovery.RoslynCoreRelativePath, RazorSdkDiscovery.RoslynCSharpRelativePath,
        })
        {
            string full = Path.Combine(directory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            NativeText.WriteAllText(full, string.Empty);
        }

        _ = version;
        return directory;
    }
}

/// <summary>The shared real SDK host and the planning helpers of the in-process Razor tests.</summary>
internal static class RazorTestSupport
{
    private static readonly Lazy<RazorCompilerHost> Shared = new(() =>
    {
        string root = Path.GetTempPath();
        return RazorCompilerHost.Create(RazorSdkDiscovery.Discover(ExecutionInvocation.Disabled.Root, root), root);
    });

    /// <summary>The one real host of the test process, initialized against the consumer's SDK.</summary>
    internal static RazorCompilerHost Host => Shared.Value;

    internal static RazorLayoutPlan Plan(string text)
    {
        RazorDocument document = Host.Parse(text, "Test.razor");
        return RazorLayoutPlanner.Plan(document, candidate => Host.Parse(candidate, "Test.razor"));
    }

    internal static string Format(string text)
    {
        RazorLayoutPlan plan = Plan(text);
        if (plan.Skip is not null) { throw new InvalidOperationException($"Unexpected skip: {plan.Skip.Reason}"); }
        return plan.Proposed;
    }
}
