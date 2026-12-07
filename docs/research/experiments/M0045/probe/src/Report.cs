using System.Text;

namespace M0045.Probe;

// Collects PASS/FAIL/INFO lines. Output paths are redacted so retained logs carry no host paths.
internal sealed class Report
{
    private readonly StringBuilder _sb = new();
    private readonly List<(string Root, string Token)> _redact = new();
    public int Failures { get; private set; }
    public int Passes { get; private set; }

    public void AddRedaction(string value, string token)
    {
        if (!string.IsNullOrEmpty(value)) _redact.Add((value, token));
    }

    private string Clean(string s)
    {
        foreach (var (root, token) in _redact) s = s.Replace(root, token, StringComparison.OrdinalIgnoreCase);
        return s;
    }

    public void Info(string text) => Line("INFO", text);

    public void Expect(string id, bool ok, string detail)
    {
        if (ok) Passes++; else Failures++;
        Line(ok ? "PASS" : "FAIL", id + " :: " + detail);
    }

    public void Line(string tag, string text) => _sb.AppendLine("[" + tag + "] " + Clean(text));

    public string Text => _sb.ToString();
}
