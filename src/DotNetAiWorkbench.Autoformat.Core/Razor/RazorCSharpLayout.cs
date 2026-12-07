using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Formatting;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Options;

namespace DotNetAiWorkbench.Autoformat.Core.Razor;

/// <summary>
/// Layout-only formatting of embedded C# fragments with Roslyn's whitespace formatter (four spaces, Allman braces, the selected newline). A
/// fragment is wrapped in a synthetic class or method, parsed at the supported language version, and formatted; the formatted tokens must equal
/// the original tokens, and only the anchored fragment is returned, with the wrapper indentation removed. No wrapper text reaches the source.
/// </summary>
internal static class RazorCSharpLayout
{
    private const string MembersPrefix = "class __RazorMembers\n{\n";
    private const string MembersSuffix = "\n}\n";
    private const string StatementsPrefix = "class __RazorStatements\n{\nvoid __RazorMethod()\n{\n";
    private const string StatementsSuffix = "\n}\n}\n";

    /// <summary>The class members of one @code or @functions body, formatted, one string per line without the wrapper indentation; null when unsafe.</summary>
    internal static IReadOnlyList<string>? FormatMembers(string inner)
    {
        // Leading and trailing trivia of the fragment is removed so the wrapper alone decides the boundary lines.
        string wrapped = MembersPrefix + inner.Trim() + MembersSuffix;
        (SyntaxNode? formatted, SyntaxTree? original) = FormatWrapped(wrapped);
        if (formatted is null || original is null) { return null; }
        if (!SameTokens(original.GetRoot(), formatted)) { return null; }
        if (formatted.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault() is not { } klass) { return null; }
        return BodyLines(formatted.ToFullString(), klass.OpenBraceToken.Span.End, klass.CloseBraceToken.SpanStart, 4);
    }

    /// <summary>The statements of one complete @{ ... } block, formatted, one string per line without the wrapper indentation; null when unsafe.</summary>
    internal static IReadOnlyList<string>? FormatStatements(string inner)
    {
        string wrapped = StatementsPrefix + inner.Trim() + StatementsSuffix;
        (SyntaxNode? formatted, SyntaxTree? original) = FormatWrapped(wrapped);
        if (formatted is null || original is null) { return null; }
        if (!SameTokens(original.GetRoot(), formatted)) { return null; }
        if (formatted.DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Body is not { } body) { return null; }
        return BodyLines(formatted.ToFullString(), body.OpenBraceToken.Span.End, body.CloseBraceToken.SpanStart, 8);
    }

    /// <summary>
    /// The formatted header of one control statement (for example `if (a&amp;&amp;b)`), or null when the header cannot be formatted without
    /// changing its tokens. The header is single-line; the Allman brace that Roslyn places after it is not part of the result.
    /// </summary>
    internal static string? FormatHeader(string header)
    {
        if (header.Contains('\n') || header.Contains('\r')) { return null; }
        string wrapped = "class __RazorHeader { void __RazorMethod() { " + header + " { } } }";
        (SyntaxNode? formatted, SyntaxTree? original) = FormatWrapped(wrapped);
        if (formatted is null || original is null) { return null; }
        if (!SameTokens(original.GetRoot(), formatted)) { return null; }
        StatementSyntax? statement = formatted.DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Body?.Statements.FirstOrDefault();
        if (statement is null) { return null; }
        // The header ends where the statement's own block begins; a statement without a brace block is not a control header.
        int end = statement switch
        {
            SwitchStatementSyntax switchStatement => switchStatement.OpenBraceToken.SpanStart,
            IfStatementSyntax ifStatement when ifStatement.Statement is BlockSyntax block => block.OpenBraceToken.SpanStart,
            ForStatementSyntax forStatement when forStatement.Statement is BlockSyntax block => block.OpenBraceToken.SpanStart,
            ForEachStatementSyntax forEachStatement when forEachStatement.Statement is BlockSyntax block => block.OpenBraceToken.SpanStart,
            WhileStatementSyntax whileStatement when whileStatement.Statement is BlockSyntax block => block.OpenBraceToken.SpanStart,
            UsingStatementSyntax usingStatement when usingStatement.Statement is BlockSyntax block => block.OpenBraceToken.SpanStart,
            LockStatementSyntax lockStatement when lockStatement.Statement is BlockSyntax block => block.OpenBraceToken.SpanStart,
            _ => -1,
        };
        if (end < 0) { return null; }
        string full = formatted.ToFullString();
        string result = full[statement.SpanStart..end].TrimEnd(' ', '\t', '\r', '\n');
        if (result.Contains('\n') || result.Contains('\r')) { return null; }
        return result;
    }

    /// <summary>
    /// The formatted content of one explicit expression (the text between `@(` and `)`), or null when it cannot be formatted without changing
    /// its tokens, its comments, or its structure. The expression is the initializer of a synthetic declaration; the wrapper never reaches the
    /// source.
    /// </summary>
    internal static string? FormatExpression(string inner)
    {
        if (inner.Contains('\n') || inner.Contains('\r')) { return null; }
        string wrapped = "class __RazorExpression { object __RazorValue = (" + inner + "); }";
        (SyntaxNode? formatted, SyntaxTree? original) = FormatWrapped(wrapped);
        if (formatted is null || original is null) { return null; }
        if (!SameTokens(original.GetRoot(), formatted)) { return null; }
        // The declaration's initializer must be the parenthesis of this wrapper itself, so a fragment such as `a) + (b` is never accepted.
        if (formatted.DescendantNodes().OfType<EqualsValueClauseSyntax>().FirstOrDefault()?.Value is not ParenthesizedExpressionSyntax parenthesized) { return null; }
        string full = formatted.ToFullString();
        int start = parenthesized.OpenParenToken.Span.End;
        int end = parenthesized.CloseParenToken.SpanStart;
        string result = full[start..end].Trim();
        if (result.Contains('\n') || result.Contains('\r')) { return null; }
        return result;
    }

    private static (SyntaxNode? Formatted, SyntaxTree? Original) FormatWrapped(string wrapped)
    {
        SyntaxTree original = CSharpSyntaxTree.ParseText(wrapped, new CSharpParseOptions(LanguageVersion.Latest));
        // A syntax error in the wrapper means the fragment is not valid C# as written: it is left unchanged rather than repaired.
        if (original.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)) { return (null, null); }
        // A multi-line literal or block comment has content whose continuation lines must not be re-indented: the fragment stays unchanged.
        if (HasMultiLineLiteralOrComment(original.GetRoot())) { return (null, null); }
        // A preprocessor directive (#if, #else, #endif and the rest) makes the layout depend on symbols and on branch text that may be inactive.
        // Parser-owned directive trivia is detected here, so no raw-text search is involved; the region stays byte-for-byte unchanged (A6).
        if (original.GetRoot().DescendantTrivia(descendIntoTrivia: true).Any(trivia => trivia.IsDirective)) { return (null, null); }
        using var workspace = new AdhocWorkspace();
        // Allman placement for every brace context, so Roslyn's whitespace layout matches the Razor contract.
        OptionSet options = workspace.Options
            // Single-line constructs are kept by default; the Razor layout contract wraps them, so both preservation options are off.
            .WithChangedOption(CSharpFormattingOptions.WrappingPreserveSingleLine, false)
            .WithChangedOption(CSharpFormattingOptions.WrappingKeepStatementsOnSingleLine, false)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInTypes, true)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInMethods, true)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInProperties, true)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInAccessors, true)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInAnonymousMethods, true)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInControlBlocks, true)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInAnonymousTypes, true)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInObjectCollectionArrayInitializers, true)
            .WithChangedOption(CSharpFormattingOptions.NewLinesForBracesInLambdaExpressionBody, true);
        SyntaxNode formatted = Formatter.Format(original.GetRoot(), workspace, options);
        return (formatted, original);
    }

    /// <summary>True when any token or trivia spans more than one line (a verbatim, raw or interpolated literal, or a block comment).</summary>
    internal static bool HasMultiLineLiteralOrComment(SyntaxNode root)
    {
        foreach (SyntaxToken token in root.DescendantTokens(descendIntoTrivia: true))
        {
            if (token.Text.Contains('\n')) { return true; }
            foreach (SyntaxTrivia trivia in token.LeadingTrivia.Concat(token.TrailingTrivia))
            {
                if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) && trivia.ToString().Contains('\n')) { return true; }
            }
        }

        return false;
    }

    /// <summary>Tokens of the wrapped original and of the formatted tree must agree in kind and text; only trivia may change.</summary>
    private static bool SameTokens(SyntaxNode original, SyntaxNode formatted)
    {
        var before = original.DescendantTokens().Select(token => (token.Kind(), token.Text)).ToArray();
        var after = formatted.DescendantTokens().Select(token => (token.Kind(), token.Text)).ToArray();
        if (!before.AsSpan().SequenceEqual(after.AsSpan())) { return false; }
        // Comment trivia carries content that is not a token: its exact text, in order, must also be unchanged.
        return Comments(original).SequenceEqual(Comments(formatted), StringComparer.Ordinal);
    }

    /// <summary>The text of every comment trivia in order (single-line, multi-line and documentation comments).</summary>
    private static List<string> Comments(SyntaxNode root)
    {
        var comments = new List<string>();
        foreach (SyntaxToken token in root.DescendantTokens(descendIntoTrivia: true))
        {
            foreach (SyntaxTrivia trivia in token.LeadingTrivia.Concat(token.TrailingTrivia))
            {
                if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
                {
                    comments.Add(trivia.ToString());
                }
            }
        }

        return comments;
    }

    /// <summary>The lines of a formatted body between its braces, de-indented by the wrapper depth. Blank first and last fragment lines are dropped.</summary>
    private static List<string> BodyLines(string formatted, int openEnd, int closeStart, int wrapperIndent)
    {
        string body = formatted[openEnd..closeStart].Replace("\r\n", "\n", StringComparison.Ordinal);
        string[] lines = body.Split('\n');
        var result = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            // The first line is the remainder of the opening brace line and the last is the closing brace's own indentation.
            if (i == 0 || i == lines.Length - 1)
            {
                if (line.Trim().Length == 0) { continue; }
            }

            int strip = 0;
            while (strip < wrapperIndent && strip < line.Length && line[strip] == ' ') { strip++; }
            result.Add(line[strip..].TrimEnd());
        }

        while (result.Count > 0 && result[^1].Length == 0) { result.RemoveAt(result.Count - 1); }
        return result;
    }
}
