using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DotNetAiCodeHygiene.Core;

/// <summary>
/// Bounds the evidence of one candidate: at most eight excerpts and 24,000 UTF-8 bytes per candidate. The bound limits payload
/// per candidate, never the number of candidates. Anything left out is disclosed in <see cref="ReviewItem.MissingEvidence"/>.
/// </summary>
internal static class ReviewEvidenceBuilder
{
    internal const int MaximumExcerpts = 8;
    internal const int MaximumUtf8Bytes = 24_000;

    internal static ReviewItem Build(
        RuleContext context,
        ReviewItem item,
        ReviewAnchor? primary,
        IReadOnlyList<ReviewAnchor>? related,
        string? question,
        string? legitimateCase,
        string? signal,
        string? evidenceLimitation = null
    )
    {
        primary ??= new ReviewAnchor("", item.Path, item.Line, item.Column, item.Symbol, "primary");

        ReviewAnchor[] relatedAnchors = (related ?? []).DistinctBy(
            a => (a.Project, a.Path, a.Line, a.Symbol, a.Relation)
        ).ToArray();

        var anchors = new[] { primary }.Concat(relatedAnchors).DistinctBy(
            a => (a.Project, a.Path, a.Line, a.Symbol, a.Relation)
        ).ToArray();

        List<ReviewEvidenceExcerpt> excerpts = new();
        List<string> missing = new();
        int missingCount = string.IsNullOrWhiteSpace(evidenceLimitation) ? 0 : 1;

        if (!string.IsNullOrWhiteSpace(evidenceLimitation))
        {
            missing.Add(Bound(evidenceLimitation, 800));
        }

        ReviewAnchor[] representedAnchors = relatedAnchors.Take(12).Select(BoundAnchor).ToArray();

        if (relatedAnchors.Length > representedAnchors.Length)
        {
            int omittedAnchors = relatedAnchors.Length - representedAnchors.Length;

            missingCount += omittedAnchors;
            missing.Add($"{omittedAnchors} additional related anchors omitted by payload bound");
        }

        ReviewItem bounded = item with
        {
            Path = Bound(item.Path, 1_024),
            Symbol = Bound(item.Symbol, 512),
            Summary = Bound(item.Summary, 1_000),
            Declaration = Bound(item.Declaration, 1_000),
            Question = Bound(question, 1_000),
            LegitimateCase = Bound(legitimateCase, 700),
            ObservedSignal = Bound(signal, 1_000),
            PrimaryAnchor = BoundAnchor(primary),
            RelatedAnchors = representedAnchors
        };

        foreach (ReviewAnchor anchor in anchors)
        {
            string label = $"{anchor.Project}:{anchor.Path}:{anchor.Line}:{anchor.Symbol}";

            if (context.EvidenceFile(anchor.Path) is not EvidenceSource source)
            {
                missingCount++;
                AddMissing($"{label} (source unavailable)");
                continue;
            }

            if (excerpts.Count >= MaximumExcerpts)
            {
                missingCount++;
                AddMissing($"{label} (excerpt limit {MaximumExcerpts} reached)");
                continue;
            }

            (string text, int first, int last) = RequiredSourceExcerpt(source, anchor.Line);

            ReviewEvidenceExcerpt excerpt = new(
                Bound(anchor.Project, 1_024),
                Bound(anchor.Path, 1_024),
                first + 1,
                last + 1,
                Bound(anchor.Symbol, 512),
                text,
                source.Sha256
            );

            ReviewEvidenceExcerpt candidate = excerpt;

            ReviewItem probe = bounded with
            {
                Evidence = excerpts.Append(candidate).ToArray(),
                ContextStatus = "available",
                MissingEvidence = []
            };

            if (Size(probe) > MaximumUtf8Bytes)
            {
                string shortened = text;

                while (shortened.Length > 0)
                {
                    int target = Math.Max(0, (int)(Encoding.UTF8.GetByteCount(shortened) * 0.75));

                    shortened = TruncateUtf8(shortened, target);

                    candidate = excerpt with
                    {
                        Text = shortened
                    };

                    probe = bounded with
                    {
                        Evidence = excerpts.Append(candidate).ToArray(),
                        ContextStatus = "partial",
                        MissingEvidence = [
                            "Required source context was truncated to fit the 24,000 UTF-8 byte candidate bound."
                        ]
                    };

                    if (Size(probe) <= MaximumUtf8Bytes || target == 0)
                    {
                        break;
                    }
                }

                if (Size(probe) > MaximumUtf8Bytes)
                {
                    missingCount++;

                    AddMissing(
                        $"{label} (omitted because required context does not fit the 24,000 UTF-8 byte candidate bound)"
                    );

                    continue;
                }

                missingCount++;
                AddMissing($"{label} (excerpt truncated to fit the 24,000 UTF-8 byte candidate bound)");
            }

            excerpts.Add(candidate);
        }

        if (missingCount > missing.Count)
        {
            string summary = $"{missingCount - missing.Count} additional omissions omitted from the bounded detail list.";

            if (missing.Count == 8)
            {
                missing[^1] = summary;
            }
            else
            {
                missing.Add(summary);
            }
        }

        string status = excerpts.Count == 0
            ? "unavailable"
            : missing.Count == 0
                ? "available"
                : "partial";

        ReviewItem result = bounded with
        {
            ContextStatus = status,
            RelatedAnchors = representedAnchors,
            Evidence = excerpts,
            MissingEvidence = missing.Take(8).Select(value => Bound(value, 800)).ToArray()
        };

        if (Size(result) > MaximumUtf8Bytes)
        {
            result = result with
            {
                Summary = Bound(result.Summary, 500),
                Declaration = Bound(result.Declaration, 500),
                RelatedAnchors = [],
                MissingEvidence = [
                    "Context metadata was bounded to keep the complete candidate within 24,000 UTF-8 bytes."
                ]
            };

            while (result.Evidence is { Count: > 0 } && Size(result) > MaximumUtf8Bytes)
            {
                result = result with
                {
                    Evidence = result.Evidence.Take(result.Evidence.Count - 1).ToArray(),
                    MissingEvidence = [
                        "One or more required excerpts were omitted to satisfy the 24,000 UTF-8 byte candidate bound."
                    ]
                };
            }

            result = result with
            {
                ContextStatus = result.Evidence is { Count: > 0 } ? "partial" : "unavailable"
            };
        }

        return result;

        void AddMissing(string value)
        {
            if (missing.Count < 8)
            {
                missing.Add(Bound(value, 800));
            }
        }
    }

    private static int Size(ReviewItem item) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(item).Length;

    private static (string Text, int FirstLine, int LastLine) RequiredSourceExcerpt(EvidenceSource source, int anchorLine)
    {
        int line = Math.Clamp(anchorLine - 1, 0, Math.Max(0, source.Text.Lines.Count - 1));
        SyntaxNode root = source.Tree.GetRoot();
        SyntaxToken token = root.FindToken(source.Text.Lines[line].Start);

        SyntaxNode? node = token.Parent?.AncestorsAndSelf().FirstOrDefault(
            candidate => candidate is MemberDeclarationSyntax
                or LocalFunctionStatementSyntax
                or AccessorDeclarationSyntax
        )
            ?? token.Parent?.AncestorsAndSelf().FirstOrDefault(candidate => candidate is BaseTypeDeclarationSyntax);

        if (node is null)
        {
            return (source.Text.Lines[line].ToString(), line, line);
        }

        Microsoft.CodeAnalysis.Text.LinePositionSpan span = source.Tree.GetLineSpan(node.Span).Span;

        return (node.ToFullString(), span.Start.Line, span.End.Line);
    }

    private static string Bound(string? value, int maximumChars) =>
        string.IsNullOrEmpty(value) || value.Length <= maximumChars ? value ?? "" : value[..maximumChars] + "…";

    private static ReviewAnchor BoundAnchor(ReviewAnchor anchor) => anchor with
    {
        Project = Bound(anchor.Project, 256),
        Path = Bound(anchor.Path, 256),
        Symbol = Bound(anchor.Symbol, 128),
        Relation = Bound(anchor.Relation, 128)
    };

    private static string TruncateUtf8(string value, int maximumBytes)
    {
        if (Encoding.UTF8.GetByteCount(value) <= maximumBytes)
        {
            return value;
        }

        int low = 0, high = value.Length;

        while (low < high)
        {
            int middle = low + (high - low + 1) / 2;

            if (Encoding.UTF8.GetByteCount(value.AsSpan(0, middle)) <= maximumBytes)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return value[..low];
    }
}

/// <summary>Shared enumeration of explicit summary-carrier subjects for the two summary-prose review rules; each rule supplies its own locality contract.</summary>
internal static class SummaryReviewPopulation
{
    internal static RuleModuleResult CreatePopulation(
        RuleContext context,
        bool includeContract,
        string reason
    )
    {
        List<ReviewSubject> subjects = new();

        foreach (Document document in context.ScanDocuments)
        {
            string path = context.RelativePath(document);
            SyntaxTree tree = context.Tree(document);

            foreach (DocumentationSummarySubject subject in context.DocumentationSubjects(document).SummarySubjects)
            {
                if (string.IsNullOrWhiteSpace(subject.Summary))
                {
                    continue;
                }

                string? locality = SummaryLocality.Admit(context, document, subject, includeContract, reason);

                if (locality is null)
                {
                    continue;
                }

                var position = tree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(subject.SourceOffset, 0)).StartLinePosition;
                string reviewSymbol, declaration;

                if (subject.IsPositionalRecordProperty)
                {
                    ISymbol recordSymbol = context.SemanticModel(document).GetDeclaredSymbol(subject.Declaration)!;

                    reviewSymbol = subject.Anchor;
                    declaration = recordSymbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
                }
                else
                {
                    reviewSymbol = subject.Symbol.ToDisplayString();
                    declaration = subject.Symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
                }

                ReviewItem item = new(
                    path,
                    position.Line + 1,
                    position.Character + 1,
                    reviewSymbol,
                    subject.Summary,
                    declaration
                );

                subjects.Add(
                    new ReviewSubject(
                        context.ProjectIdentity(document) + "\0" + path + "\0" + subject.Anchor,
                        item,
                        locality
                    )
                );
            }
        }

        return RuleModuleResult.Subjects(subjects);
    }
}

/// <summary>Locality contract of the summary rules: the subject's own carrier (and, where the rule judges accuracy, its declared contract) compared with old syntax.</summary>
internal static class SummaryLocality
{
    internal static string Carrier(SyntaxNode node) =>
        node is MemberDeclarationSyntax member
            ? DocumentationSubjects.GetSummaryContent(member) + "|" + (DocumentationSubjects.HasInheritdoc(member)
                ? "inheritdoc"
                : "")
            : "";

    internal static string PositionalParameter(
        SyntaxNode node,
        string name,
        bool includeContract
    )
    {
        if (node is not RecordDeclarationSyntax record)
        {
            return "";
        }

        ParameterSyntax? parameter = record.ParameterList?.Parameters.FirstOrDefault(
            candidate => candidate.Identifier.ValueText == name
        );

        string declaration = includeContract ? Projections.Tokens(parameter) : "";

        return declaration + "|" + DocumentationSubjects.GetParamContent(record, name) + "|" + (DocumentationSubjects.HasInheritdoc(
            record
        )
            ? "inheritdoc"
            : "");
    }

    /// <summary>
    /// A subject is in scope when its own carrier changed or, with <paramref name="includeContract"/>, its declared contract changed. A
    /// positional record property is compared through its own parameter declaration and parameter documentation only; another
    /// parameter's change is not a change of this subject. Body, member-list and trivia edits are not.
    /// </summary>
    internal static string? Admit(
        RuleContext context,
        Document document,
        DocumentationSummarySubject subject,
        bool includeContract,
        string reason
    ) =>
        subject.IsPositionalRecordProperty
            ? context.Admit(
                document,
                subject.Declaration,
                reason,
                node => PositionalParameter(node, subject.ParameterName!, includeContract)
            )
            : context.Admit(
                document,
                subject.Declaration,
                reason,
                node => (includeContract
                    ? Projections.Header(node)
                    : "") + "|" + Carrier(node)
            );
}
