using System.Text.Json;

namespace DotNetAiWorkbench.AgentTrace.Tests;

/// <summary>Reads named tables from `report --format json` output so assertions target structure rather than prose.</summary>
internal static class ReportTables
{
    public static IReadOnlyList<IReadOnlyDictionary<string, string?>> Rows(string json, string section)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement table = document.RootElement.GetProperty("sections").GetProperty(section);
        string[] columns = table.GetProperty("columns").EnumerateArray().Select(column => column.GetString()!).ToArray();
        var rows = new List<IReadOnlyDictionary<string, string?>>();
        foreach (JsonElement row in table.GetProperty("rows").EnumerateArray())
        {
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            int index = 0;
            foreach (JsonElement value in row.EnumerateArray())
            {
                values[columns[index++]] = value.ValueKind == JsonValueKind.Null ? null : value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            }

            rows.Add(values);
        }

        return rows;
    }
}
