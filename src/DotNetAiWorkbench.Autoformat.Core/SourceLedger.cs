using DotNetAiWorkbench.ExecutionMetrics;

namespace DotNetAiWorkbench.Autoformat.Core;

/// <summary>
/// The coordinator-local snapshot ledger of one mutable run. Every guarded source has one entry keyed by its canonical repository-relative path
/// (case-insensitive lookup; reports use ordinal order). An entry records the original bytes, the expected bytes at this moment, the language
/// that owns it (or null for a read-only context or skipped source), and whether its owning phase has completed. Every phase boundary compares
/// the live bytes of every entry with the expected bytes, so a Git-invisible write is caught as well as a tracked one.
/// </summary>
internal sealed class SourceLedger
{
    /// <summary>The owner names, shared with the coordinator's phase order.</summary>
    internal const string CSharpOwner = "csharp";
    internal const string RazorOwner = "razor";
    internal const string BiomeOwner = "biome";

    private readonly string root;
    private readonly Dictionary<string, Entry> entries = new(StringComparer.OrdinalIgnoreCase);

    internal SourceLedger(string root)
    {
        this.root = root;
    }

    /// <summary>One guarded source: its original and expected bytes, its owner (null for read-only context), and the completion state.</summary>
    internal sealed class Entry
    {
        public Entry(string relative, string full, byte[] original, string? owner)
        {
            Relative = relative;
            Full = full;
            Original = original;
            Expected = original;
            Owner = owner;
        }

        public string Relative { get; }
        public string Full { get; }
        public byte[] Original { get; }
        public byte[] Expected { get; set; }
        public string? Owner { get; }
        public bool Completed { get; set; }
    }

    /// <summary>Adds a guarded source. An owner is a mutable language; null marks read-only context or a skipped source.</summary>
    internal void Add(string relative, string full, byte[] original, string? owner)
    {
        if (entries.ContainsKey(relative)) { throw new ProductException($"Internal error: '{relative}' was registered twice in one run."); }
        entries[relative] = new Entry(relative, full, original, owner);
    }

    /// <summary>Entries in ordinal report order.</summary>
    internal IReadOnlyList<Entry> All => entries.Values.OrderBy(entry => entry.Relative, StringComparer.Ordinal).ToArray();

    /// <summary>The original bytes of one owner's sources, keyed by absolute path (the form the C# pipeline reads).</summary>
    internal Dictionary<string, byte[]> OriginalByFullPath(string owner) =>
        All.Where(entry => entry.Owner == owner).ToDictionary(entry => entry.Full, entry => entry.Original, StringComparer.OrdinalIgnoreCase);

    /// <summary>The original bytes of one owner's sources, keyed by repository-relative path (the form the Biome pipeline reads).</summary>
    internal Dictionary<string, byte[]> OriginalByRelative(string owner) =>
        All.Where(entry => entry.Owner == owner).ToDictionary(entry => entry.Relative, entry => entry.Original, StringComparer.Ordinal);

    /// <summary>The expected bytes of one entry, for an owner's pending source before its phase.</summary>
    internal byte[] Expected(string relative) => entries[relative].Expected;

    /// <summary>
    /// Verifies every entry before a restore or a phase starts: each live file holds exactly its expected bytes. The actor names the step that
    /// would have changed it in the failure message.
    /// </summary>
    internal void VerifyBefore(ExecutionScope scope, string actor)
    {
        using ExecutionScope verify = scope.Child("ledgerVerify");
        foreach (Entry entry in All)
        {
            if (!Matches(entry))
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException(Message(actor, entry, phaseBoundary: false));
            }
        }

        verify.AddCount("sourcesVerified", entries.Count);
        verify.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>
    /// The proof after one owner's phase: every entry the phase does not own still holds its expected bytes, then the owner's entries capture their
    /// new bytes as the expected state and complete. A changed, deleted or unexpected non-owner stops the run before any later language.
    /// </summary>
    internal void CompleteOwner(ExecutionScope scope, string actor, string owner)
    {
        using ExecutionScope verify = scope.Child("ledgerBoundary");
        foreach (Entry entry in All)
        {
            if (entry.Owner == owner) { continue; }
            if (!Matches(entry))
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException(Message(actor, entry, phaseBoundary: true));
            }
        }

        foreach (Entry entry in All.Where(entry => entry.Owner == owner))
        {
            if (!File.Exists(entry.Full))
            {
                verify.Finish(ExecutionOutcome.Failed);
                throw new ProductException($"{actor} deleted {Prefix(entry)}source file '{entry.Relative}'; formatting is incomplete and the worktree is left for inspection.");
            }

            entry.Expected = File.ReadAllBytes(entry.Full);
            entry.Completed = true;
        }

        verify.Finish(ExecutionOutcome.Complete);
    }

    /// <summary>Whether the live bytes of one entry equal its expected bytes (a missing file never matches).</summary>
    private bool Matches(Entry entry) => File.Exists(entry.Full) && File.ReadAllBytes(entry.Full).AsSpan().SequenceEqual(entry.Expected);

    private string Message(string actor, Entry entry, bool phaseBoundary)
    {
        if (entry.Owner is null) { return $"{actor} changed context import '{entry.Relative}'; no formatting was applied and the worktree is left for inspection."; }
        if (!File.Exists(entry.Full))
        {
            return phaseBoundary
                ? $"{actor} deleted pending {Prefix(entry)}source file '{entry.Relative}'; formatting is incomplete, and the worktree is left for inspection."
                : $"{actor} deleted {Prefix(entry)}source file '{entry.Relative}'; no formatting was applied and the worktree is left for inspection.";
        }

        if (!phaseBoundary) { return $"{actor} changed {Prefix(entry)}source file '{entry.Relative}'; no formatting was applied and the worktree is left for inspection."; }
        if (entry.Completed)
        {
            return $"{actor} changed the {Language(entry)} source '{entry.Relative}' that {Language(entry)} formatting had already processed; formatting is incomplete and the worktree is left for inspection.";
        }

        return $"{actor} changed pending {Prefix(entry)}source file '{entry.Relative}'; formatting is incomplete, no {Language(entry)} formatting was applied, and the worktree is left for inspection.";
    }

    private static string Prefix(Entry entry) => entry.Owner switch
    {
        RazorOwner => "Razor ",
        BiomeOwner => "Biome ",
        _ => string.Empty,
    };

    private static string Language(Entry entry) => entry.Owner switch
    {
        RazorOwner => "Razor",
        BiomeOwner => "Biome",
        _ => "C#",
    };

    /// <summary>The repository-relative spelling of an absolute path, the form every report uses.</summary>
    internal string Relative(string full) => Path.GetRelativePath(root, full).Replace('\\', '/');
}
