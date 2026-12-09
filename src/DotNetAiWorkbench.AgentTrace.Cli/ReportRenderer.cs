using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>A named, column-typed result set. Cells are strings, numbers, booleans or null (SQL NULL).</summary>
internal sealed record ReportTable(string Name, IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows);

/// <summary>A report: a title, context lines, named tables and disclosure notes. Every output format renders this one shape.</summary>
internal sealed record ReportDocument(string Title, IReadOnlyList<string> Header, IReadOnlyList<ReportTable> Tables, IReadOnlyList<string> Notes);

/// <summary>
/// Text, Markdown, JSON and CSV renderers. Null is shown as NULL in text and Markdown, as an empty field in CSV and as null in
/// JSON. Numbers use invariant formatting. JSON sections keep explicit column lists, so duplicate names stay unambiguous.
/// </summary>
internal static class ReportRenderer
{
    public static string Render(ReportDocument document, string format) => format switch
    {
        "text" => Text(document),
        "markdown" => Markdown(document),
        "json" => Json(document),
        "csv" => Csv(document),
        _ => throw new TraceException("Output format must be text, markdown, json or csv.")
    };

    public static string Cell(object? value) => value switch
    {
        null => "NULL",
        bool flag => flag ? "true" : "false",
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };

    private static string Text(ReportDocument document)
    {
        var builder = new StringBuilder();
        if (document.Title.Length > 0)
        {
            builder.AppendLine(document.Title);
        }

        foreach (string line in document.Header)
        {
            builder.AppendLine(line);
        }

        foreach (ReportTable table in document.Tables)
        {
            builder.AppendLine();
            builder.AppendLine($"== {table.Name} ({table.Rows.Count} row{(table.Rows.Count == 1 ? string.Empty : "s")}) ==");
            if (table.Rows.Count == 0)
            {
                builder.AppendLine("(none)");
                continue;
            }

            string[][] cells = table.Rows.Select(row => row.Select(value => OneLine(Cell(value))).ToArray()).ToArray();
            int[] widths = table.Columns.Select((column, index) => Math.Max(column.Length, cells.Max(row => row[index].Length))).ToArray();
            AppendPaddedRow(builder, table.Columns.ToArray(), widths);
            AppendPaddedRow(builder, widths.Select(width => new string('-', width)).ToArray(), widths);
            foreach (string[] row in cells)
            {
                AppendPaddedRow(builder, row, widths);
            }
        }

        if (document.Notes.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("Notes:");
            foreach (string note in document.Notes)
            {
                builder.AppendLine("- " + note);
            }
        }

        return builder.ToString();
    }

    private static void AppendPaddedRow(StringBuilder builder, string[] cells, int[] widths)
    {
        for (int index = 0; index < cells.Length; index++)
        {
            if (index > 0)
            {
                builder.Append("  ");
            }

            builder.Append(index == cells.Length - 1 ? cells[index] : cells[index].PadRight(widths[index]));
        }

        builder.AppendLine();
    }

    private static string Markdown(ReportDocument document)
    {
        var builder = new StringBuilder();
        if (document.Title.Length > 0)
        {
            builder.AppendLine("# " + document.Title);
            builder.AppendLine();
        }

        foreach (string line in document.Header)
        {
            builder.AppendLine("- " + line);
        }

        foreach (ReportTable table in document.Tables)
        {
            builder.AppendLine();
            builder.AppendLine($"## {table.Name} ({table.Rows.Count} row{(table.Rows.Count == 1 ? string.Empty : "s")})");
            builder.AppendLine();
            if (table.Rows.Count == 0)
            {
                builder.AppendLine("_No rows._");
                continue;
            }

            builder.AppendLine("| " + string.Join(" | ", table.Columns.Select(MarkdownCell)) + " |");
            builder.AppendLine("| " + string.Join(" | ", table.Columns.Select(_ => "---")) + " |");
            foreach (object?[] row in table.Rows)
            {
                builder.AppendLine("| " + string.Join(" | ", row.Select(value => MarkdownCell(Cell(value)))) + " |");
            }
        }

        if (document.Notes.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("## Notes");
            builder.AppendLine();
            foreach (string note in document.Notes)
            {
                builder.AppendLine("- " + note);
            }
        }

        return builder.ToString();
    }

    private static string Json(ReportDocument document)
    {
        var sections = new JsonObject();
        foreach (ReportTable table in document.Tables)
        {
            sections[table.Name] = new JsonObject
            {
                ["columns"] = new JsonArray(table.Columns.Select(column => (JsonNode?)JsonValue.Create(column)).ToArray()),
                ["rows"] = new JsonArray(table.Rows.Select(row => (JsonNode?)new JsonArray(row.Select(ToJsonNode).ToArray())).ToArray())
            };
        }

        var root = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["title"] = document.Title,
            ["header"] = new JsonArray(document.Header.Select(line => (JsonNode?)JsonValue.Create(line)).ToArray()),
            ["sections"] = sections,
            ["notes"] = new JsonArray(document.Notes.Select(note => (JsonNode?)JsonValue.Create(note)).ToArray())
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine;
    }

    /// <summary>
    /// One result set is ordinary CSV. Several result sets, or any context or notes, are sectioned: each section starts with a
    /// "# section: name" line, then its own header row, and sections are separated by a blank line.
    /// </summary>
    private static string Csv(ReportDocument document)
    {
        if (document.Tables.Count == 1 && document.Header.Count == 0 && document.Notes.Count == 0)
        {
            return CsvTable(document.Tables[0]);
        }

        var sections = new List<string>();
        if (document.Header.Count > 0)
        {
            sections.Add("# section: context" + Environment.NewLine + "line" + Environment.NewLine + string.Join(Environment.NewLine, document.Header.Select(line => CsvField(line))) + Environment.NewLine);
        }

        foreach (ReportTable table in document.Tables)
        {
            sections.Add($"# section: {table.Name}{Environment.NewLine}" + CsvTable(table));
        }

        if (document.Notes.Count > 0)
        {
            sections.Add("# section: notes" + Environment.NewLine + "note" + Environment.NewLine + string.Join(Environment.NewLine, document.Notes.Select(note => CsvField(note))) + Environment.NewLine);
        }

        return string.Join(Environment.NewLine, sections);
    }

    private static string CsvTable(ReportTable table)
    {
        var builder = new StringBuilder();
        builder.Append(string.Join(',', table.Columns.Select(CsvField)));
        builder.Append(Environment.NewLine);
        foreach (object?[] row in table.Rows)
        {
            builder.Append(string.Join(',', row.Select(value => value is null ? string.Empty : CsvField(Cell(value)))));
            builder.Append(Environment.NewLine);
        }

        return builder.ToString();
    }

    private static string CsvField(string value)
        => value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 ? value : "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string MarkdownCell(string value) => value.Replace("|", "\\|", StringComparison.Ordinal).Replace("\r\n", "<br>", StringComparison.Ordinal).Replace("\n", "<br>", StringComparison.Ordinal).Replace("\r", "<br>", StringComparison.Ordinal);

    private static string OneLine(string value) => value.Replace("\r\n", "\\n", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal);

    private static JsonNode? ToJsonNode(object? value) => value switch
    {
        null => null,
        bool flag => JsonValue.Create(flag),
        int number => JsonValue.Create(number),
        long number => JsonValue.Create(number),
        double number => JsonValue.Create(number),
        string text => JsonValue.Create(text),
        _ => JsonValue.Create(Cell(value))
    };
}
