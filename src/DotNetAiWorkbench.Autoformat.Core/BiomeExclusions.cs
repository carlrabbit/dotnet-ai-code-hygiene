
namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The consumer-owned file exclusions of one adopted root policy: the root `files.includes` negative patterns (`!` or `!!`), kept in their exact
/// native spelling and compiled once per invocation. A repository-relative file is excluded when a pattern matches the file path or one of its
/// directory ancestors, which is the native formatting semantics. Matching is case-sensitive and works on whole path segments.
/// </summary>
internal sealed class BiomeExclusions
{
    /// <summary>The empty exclusion set: no consumer exclusion applies (absent, unadopted or unrestricted policies).</summary>
    internal static readonly BiomeExclusions None = new([]);

    private readonly CompiledPattern[] patterns;

    private BiomeExclusions(IReadOnlyList<CompiledPattern> patterns)
    {
        this.patterns = patterns.ToArray();
        Spellings = patterns.Select(pattern => pattern.Spelling).ToArray();
    }

    /// <summary>The native spellings of the negative patterns, in their original order.</summary>
    internal IReadOnlyList<string> Spellings { get; }

    /// <summary>The number of consumer exclusion patterns.</summary>
    internal int Count => patterns.Length;

    /// <summary>
    /// Compiles every negative pattern once. An invalid pattern fails with an actionable message naming its spelling and the supported subset; no
    /// approximation is made.
    /// </summary>
    internal static BiomeExclusions Compile(IReadOnlyList<string> negativeSpellings)
    {
        var compiled = new List<CompiledPattern>(negativeSpellings.Count);
        foreach (string spelling in negativeSpellings)
        {
            compiled.Add(new CompiledPattern(spelling, BiomeGlob.Compile(spelling)));
        }

        return compiled.Count == 0 ? None : new BiomeExclusions(compiled);
    }

    /// <summary>Whether a canonical repository-relative, forward-slash path is excluded by any consumer pattern (directly or through an ancestor).</summary>
    internal bool IsExcluded(string relativePath)
    {
        if (patterns.Length == 0) { return false; }
        string[] segments = relativePath.Split('/');
        foreach (CompiledPattern pattern in patterns)
        {
            if (BiomeGlob.MatchesPrefixOf(pattern.Segments, segments)) { return true; }
        }

        return false;
    }

    private sealed record CompiledPattern(string Spelling, string[] Segments);
}

/// <summary>
/// The bounded glob subset of Biome's root negative patterns that Workbench evaluates itself, and its compile-time validation. Supported: literal
/// segments, `*` inside one segment, and `**` as a whole segment matching zero or more segments. Everything else is refused with a precise reason
/// before any configuration is written: braces, character classes and `?`, backslashes, absolute or parent-relative paths, empty segments,
/// trailing slashes, embedded or consecutive globstars, and control characters.
/// </summary>
internal static class BiomeGlob
{
    private const string Globstar = "**";

    /// <summary>The segments of a negative pattern body, validated. Fails with an actionable message for an unsupported spelling.</summary>
    internal static string[] Compile(string spelling)
    {
        string body;
        if (spelling.StartsWith("!!", StringComparison.Ordinal)) { body = spelling[2..]; }
        else if (spelling.StartsWith('!')) { body = spelling[1..]; }
        else { throw Refuse(spelling, "it is not a negative pattern (a root files.includes entry after the canonical positive scope must start with '!' or '!!')"); }

        if (body.Length == 0) { throw Refuse(spelling, "it is empty"); }
        if (body[0] == '!') { throw Refuse(spelling, "a second '!' cannot begin the pattern body"); }
        foreach (char character in body)
        {
            if (character < ' ' || character == '\u007f') { throw Refuse(spelling, "it contains a control character"); }
        }

        if (body.Contains('\\')) { throw Refuse(spelling, "backslashes are not supported; use '/' separators"); }
        if (body.Contains('{') || body.Contains('}')) { throw Refuse(spelling, "brace alternatives are not supported; write one negative pattern per expanded alternative"); }
        if (body.IndexOfAny(['?', '[', ']']) >= 0) { throw Refuse(spelling, "character classes and '?' are not supported; use '*' within one segment"); }
        if (body[0] == '/' || (body.Length >= 2 && body[1] == ':')) { throw Refuse(spelling, "absolute paths are not supported; use a root-relative pattern"); }

        string[] segments = body.Split('/');
        if (segments.Any(segment => segment.Length == 0)) { throw Refuse(spelling, "it has an empty segment (a leading, trailing or doubled '/'); write the directory name without a trailing slash"); }
        if (segments.Any(segment => segment is "." or ".."))
        {
            throw Refuse(spelling, "'.' and '..' segments are not supported; use a root-relative pattern");
        }

        for (int index = 0; index < segments.Length; index++)
        {
            string segment = segments[index];
            if (segment != Globstar && segment.Contains(Globstar, StringComparison.Ordinal))
            {
                throw Refuse(spelling, "'**' must be a whole path segment (embedded globstars are not supported)");
            }

            if (segment == Globstar && index > 0 && segments[index - 1] == Globstar)
            {
                throw Refuse(spelling, "consecutive '**' segments are not supported");
            }
        }

        return segments;
    }

    /// <summary>
    /// Whether the pattern matches the path or one of its non-empty leading prefixes (a directory ancestor or the file). Implemented as a segment
    /// automaton over the pattern: linear in the path length and pattern size, with no backtracking. Native Biome semantics: an interior globstar
    /// matches zero or more segments, while a trailing globstar matches one or more (`dir/**` covers the contents of `dir`, not a file named `dir`).
    /// </summary>
    internal static bool MatchesPrefixOf(string[] pattern, string[] path)
    {
        int m = pattern.Length;
        bool[] current = new bool[m + 1];
        current[0] = true;
        Close(pattern, current);
        for (int index = 0; index < path.Length; index++)
        {
            bool[] next = new bool[m + 1];
            for (int state = 0; state < m; state++)
            {
                if (!current[state]) { continue; }
                if (pattern[state] == Globstar)
                {
                    // A globstar consumes this segment and stays; a trailing one has matched a complete prefix as soon as it consumes a segment.
                    next[state] = true;
                    if (state == m - 1) { next[m] = true; }
                }
                else if (SegmentMatches(pattern[state], path[index]))
                {
                    next[state + 1] = true;
                }
            }

            Close(pattern, next);
            if (next[m]) { return true; }
            current = next;
        }

        return false;
    }

    /// <summary>An interior globstar also matches zero segments: propagate the state past it, in declaration order. A trailing globstar never does.</summary>
    private static void Close(string[] pattern, bool[] states)
    {
        for (int state = 0; state < pattern.Length - 1; state++)
        {
            if (states[state] && pattern[state] == Globstar) { states[state + 1] = true; }
        }
    }

    /// <summary>Ordinal whole-segment match where '*' is any run of characters inside the segment (dotfiles included, as native Biome does).</summary>
    private static bool SegmentMatches(string pattern, string name)
    {
        int p = 0, n = 0, starPattern = -1, starName = -1;
        while (n < name.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                starPattern = p++;
                starName = n;
            }
            else if (p < pattern.Length && pattern[p] == name[n])
            {
                p++;
                n++;
            }
            else if (starPattern >= 0)
            {
                p = starPattern + 1;
                n = ++starName;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*') { p++; }
        return p == pattern.Length;
    }

    private static ProductException Refuse(string spelling, string reason) =>
        new($"Unsupported Biome root exclusion '{spelling}': {reason}. Express it with the supported subset (literal segments, '*' within one segment, and whole-segment '**'), or reconcile the root configuration manually; no changes were made.");
}
