using System.Text.RegularExpressions;
using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The narrow Git line-ending preflight (M0050). In a Git repository, ordinary tracked text must follow the platform-native policy: the index
/// stores LF, the Windows working tree is CRLF under effective <c>core.autocrlf=true</c>, and Linux/macOS working trees are LF. The check is one
/// read-only Git inspection per invocation: the effective <c>core.autocrlf</c> value and <c>git ls-files --eol -z</c>, which reports the index,
/// working-tree and attribute state of every tracked entry. Binary (<c>-text</c>) entries, absent or deleted entries and entries without line
/// breaks are not violations. The preflight never checks out, renormalizes, configures or stages anything, and it is not a source-format or
/// native-configuration validator. A directory that is not a Git repository is not checked.
/// </summary>
public static class LineEndingPolicy
{
    private static readonly Regex EntryPattern = new(@"^i/(\S*)\s+w/(\S*)\s+attr/(.*)$", RegexOptions.CultureInvariant);
    private const int ExamplesPerProblem = 3;

    /// <summary>
    /// Refuses the repository at <paramref name="root"/> when its ordinary-text line-ending state violates the policy, before any caller writes.
    /// The failure is a <see cref="ProductException"/> with the existing exit convention. A non-Git root returns without any inspection.
    /// </summary>
    public static void Require(ExecutionScope parent, string root)
    {
        if (!Directory.Exists(Path.Combine(root, ".git")) && !File.Exists(Path.Combine(root, ".git"))) { return; }
        using ExecutionScope span = parent.Child("gitLineEndingPolicy");
        // Git decides whether the root is a working tree; an entry Git does not accept as a repository is not a Git checkout to police.
        if (AutoformatGit.TryGit(span, root, "rev-parse", "--is-inside-work-tree").Trim() != "true")
        {
            span.Finish(ExecutionOutcome.Complete);
            return;
        }

        string autocrlf = EffectiveAutocrlf(span, root);
        string listing = AutoformatGit.Git(span, root, "ls-files", "--eol", "-z");
        IReadOnlyList<string> problems = Evaluate(OperatingSystem.IsWindows(), autocrlf, listing.Split('\0', StringSplitOptions.RemoveEmptyEntries));
        if (problems.Count > 0)
        {
            span.Finish(ExecutionOutcome.Failed);
            throw new ProductException("Git line-ending policy failed; no changes were made. " + string.Join(" ", problems)
                + " Autoformat does not check out, renormalize, configure or stage files; correct the repository state and rerun.");
        }

        span.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// The effective <c>core.autocrlf</c> in Git's own terms. <c>git config --bool</c> normalizes Git's boolean spellings (true, yes, on, 1 and
    /// false, no, off, 0, empty) exactly as Git does. Any other value, including Git's special value <c>input</c>, is returned as written; a value
    /// Git cannot parse as a boolean never satisfies the Windows requirement. An unset key returns an empty string.
    /// </summary>
    private static string EffectiveAutocrlf(ExecutionScope span, string root)
    {
        string boolean = AutoformatGit.TryGit(span, root, "config", "--bool", "--get", "core.autocrlf").Trim();
        if (boolean.Length > 0) { return boolean; }
        return AutoformatGit.TryGit(span, root, "config", "--get", "core.autocrlf").Trim();
    }

    /// <summary>
    /// The pure policy decision over one inspection: the effective autocrlf value and the NUL-separated <c>git ls-files --eol</c> records. Each
    /// returned string is one short, actionable problem with representative paths; an empty result is a pass.
    /// </summary>
    internal static IReadOnlyList<string> Evaluate(bool windows, string autocrlf, IEnumerable<string> records)
    {
        string native = windows ? "crlf" : "lf";
        var problems = new List<string>();
        bool autocrlfTrue = autocrlf.Equals("true", StringComparison.OrdinalIgnoreCase);
        if (windows && !autocrlfTrue)
        {
            problems.Add($"Effective core.autocrlf is '{(autocrlf.Length == 0 ? "unset" : autocrlf)}'; Windows requires 'true' (git config core.autocrlf true).");
        }
        else if (!windows && autocrlfTrue)
        {
            problems.Add("Effective core.autocrlf is 'true', which forces CRLF checkouts on this platform; use 'input' or leave it unset.");
        }

        var index = new List<(string Path, string State)>();
        var working = new List<(string Path, string State)>();
        var attributes = new List<(string Path, string Eol)>();
        foreach (string record in records)
        {
            int tab = record.IndexOf('\t');
            Match match = tab < 0 ? Match.Empty : EntryPattern.Match(record[..tab]);
            if (!match.Success) { throw new EnvironmentException("Git line-ending inspection returned an unrecognized record."); }
            string path = record[(tab + 1)..];
            string indexState = match.Groups[1].Value, workingState = match.Groups[2].Value;
            string[] tokens = match.Groups[3].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // Binary and explicitly non-text entries are fixture or data classification, never ordinary text; absent or deleted entries have no state.
            if (tokens.Contains("-text") || indexState == "-text" || workingState == "-text" || workingState.Length == 0) { continue; }
            if (indexState is not ("lf" or "none")) { index.Add((path, "index " + indexState)); }
            // A file without line breaks is compatible with any policy; ordinary text with breaks must match the platform.
            if (workingState != "none" && workingState != native) { working.Add((path, "working " + workingState)); }
            foreach (string token in tokens.Where(token => token.StartsWith("eol=", StringComparison.Ordinal)))
            {
                string eol = token["eol=".Length..];
                if (eol != native && eol is "lf" or "crlf") { attributes.Add((path, token)); }
            }
        }

        if (index.Count > 0)
        {
            problems.Add(Summary(index, "tracked text entry stores a non-LF line ending in the index (expected LF)", "tracked text entries store a non-LF line ending in the index (expected LF)"));
        }

        if (working.Count > 0)
        {
            problems.Add(Summary(working, $"tracked text file has a non-native working-tree line ending (expected {native.ToUpperInvariant()} on this platform); restore it with a clean checkout or fresh clone", $"tracked text files have a non-native working-tree line ending (expected {native.ToUpperInvariant()} on this platform); restore them with a clean checkout or fresh clone"));
        }

        if (attributes.Count > 0)
        {
            problems.Add(Summary(attributes, $"tracked text entry sets an eol attribute that contradicts the native policy (expected {native.ToUpperInvariant()}); remove it from .gitattributes", $"tracked text entries set an eol attribute that contradicts the native policy (expected {native.ToUpperInvariant()}); remove it from .gitattributes"));
        }

        return problems;
    }

    /// <summary>One problem sentence: the count, the singular or plural finding, and up to <see cref="ExamplesPerProblem"/> representative paths with their state.</summary>
    private static string Summary(IReadOnlyCollection<(string Path, string State)> entries, string singular, string plural)
    {
        string examples = string.Join(", ", entries.Take(ExamplesPerProblem).Select(entry => $"'{entry.Path}' ({entry.State})"));
        string more = entries.Count > ExamplesPerProblem ? ", and more" : "";
        return $"{entries.Count} {(entries.Count == 1 ? singular : plural)}: {examples}{more}.";
    }
}
