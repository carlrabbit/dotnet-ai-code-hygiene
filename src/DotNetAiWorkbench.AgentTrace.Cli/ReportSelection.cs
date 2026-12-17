using System.Globalization;
using System.Text.RegularExpressions;

namespace DotNetAiWorkbench.AgentTrace;

/// <summary>Report options as the command line supplied them. <see cref="Present"/> names the options actually given.</summary>
internal sealed record ReportRequest(
    string? Report,
    string? Session,
    string? Last,
    bool All,
    bool Today,
    bool Yesterday,
    string? Since,
    string? Until,
    string? Actor,
    string? Source,
    string? Command,
    string? Kind,
    string? Status,
    string? MinDuration,
    string? Top,
    bool Detailed,
    string? Format,
    IReadOnlySet<string> Present
);

internal enum SessionScopeKind
{
    /// <summary>The N most recently active sessions.</summary>
    Last,

    /// <summary>Every session in the store.</summary>
    All,

    /// <summary>One exact session key.</summary>
    Explicit
}

/// <summary>
/// A validated selection. Session scope is resolved before any activity predicate; the window is half-open [Lower, Upper)
/// with the bounds absent when open. Activity predicates are exact, and each one is documented where it applies.
/// </summary>
internal sealed record ReportSelection(
    SessionScopeKind Scope,
    string? SessionKey,
    int LastCount,
    string ScopeDescription,
    DateTimeOffset? Lower,
    DateTimeOffset? Upper,
    string WindowDescription,
    string? Actor,
    string? Source,
    string? Command,
    string? Kind,
    string? Status,
    double? MinDurationMs,
    int? Top,
    bool Detailed
)
{
    /// <summary>The whole store with no predicates: used for the complete SQL dataset.</summary>
    public static ReportSelection Unfiltered { get; } = new(
        SessionScopeKind.All,
        null,
        0,
        "all sessions",
        null,
        null,
        "all time",
        null,
        null,
        null,
        null,
        null,
        null,
        null,
        false
    );

    public bool HasWindow => Lower is not null || Upper is not null;

    public bool HasFamilyFilter => Command is not null || Kind is not null;

    public string FilterDescription
    {
        get
        {
            List<string> parts = new();

            if (Actor is not null)
            {
                parts.Add($"actor={Actor}");
            }

            if (Source is not null)
            {
                parts.Add($"source={Source}");
            }

            if (Command is not null)
            {
                parts.Add($"command contains \"{Command}\"");
            }

            if (Kind is not null)
            {
                parts.Add($"kind={Kind}");
            }

            if (Status is not null)
            {
                parts.Add($"status={Status}");
            }

            if (MinDurationMs is not null)
            {
                parts.Add($"min-duration={MinDurationMs.Value.ToString("R", CultureInfo.InvariantCulture)}ms");
            }

            if (Top is not null)
            {
                parts.Add($"top={Top}");
            }

            return parts.Count == 0 ? "none" : string.Join("; ", parts);
        }
    }
}

/// <summary>Validates report options and resolves them into a <see cref="ReportSelection"/>. Pure: the clock and zone are injected.</summary>
internal static class ReportPlanner
{
    public const string Summary = "summary";

    public static readonly string[] ReportNames = [
        "summary",
        "commands",
        "operations",
        "timeline",
        "failures",
        "sessions",
        "gaps",
        "raw",
        "tokens"
    ];

    public static readonly string[] Formats = ["text", "markdown", "json", "csv"];

    private const string SessionOpt = "--session", LastOpt = "--last", AllOpt = "--all", TodayOpt = "--today", YesterdayOpt = "--yesterday";
    private const string SinceOpt = "--since", UntilOpt = "--until", ActorOpt = "--actor", SourceOpt = "--source", CommandOpt = "--command";
    private const string KindOpt = "--kind", StatusOpt = "--status", MinOpt = "--min-duration", TopOpt = "--top", DetailedOpt = "--detailed";

    private static readonly string[] SessionSet = [SessionOpt, LastOpt, AllOpt];
    private static readonly string[] TimeSet = [TodayOpt, YesterdayOpt, SinceOpt, UntilOpt];
    private static readonly string[] Shared = [ActorOpt, SourceOpt];
    private static readonly string[] Common = ["--repo", "--format", "--out"];

    /// <summary>The selection options each report accepts. Anything else is refused explicitly, never silently ignored.</summary>
    private static readonly Dictionary<string, string[]> Accepted = new(StringComparer.Ordinal)
    {
        ["summary"] = [
            .. SessionSet,
            .. TimeSet,
            .. Shared,
            CommandOpt,
            KindOpt,
            StatusOpt,
            MinOpt,
            TopOpt,
            DetailedOpt
        ],
        ["commands"] = [.. SessionSet, .. TimeSet, .. Shared, CommandOpt, StatusOpt, MinOpt, TopOpt],
        ["operations"] = [.. SessionSet, .. TimeSet, .. Shared, KindOpt, StatusOpt, MinOpt, TopOpt],
        ["timeline"] = [.. SessionSet, .. TimeSet, .. Shared, CommandOpt, KindOpt, StatusOpt, MinOpt],
        ["failures"] = [.. SessionSet, .. TimeSet, .. Shared, CommandOpt, KindOpt, StatusOpt, MinOpt],
        ["sessions"] = [.. SessionSet, .. TimeSet, .. Shared, CommandOpt, KindOpt, StatusOpt, MinOpt],
        ["gaps"] = [.. SessionSet, .. TimeSet, .. Shared],
        ["raw"] = [.. SessionSet, .. TimeSet, .. Shared, CommandOpt, KindOpt, StatusOpt],
        ["tokens"] = [.. SessionSet, .. TimeSet, .. Shared],
    };

    /// <summary>Report-specific help derived from the same option matrix used for validation.</summary>
    public static string DescribeOptions()
    {
        string[] shared = [.. SessionSet, .. TimeSet, .. Shared, .. Common];
        List<string> lines = ["All reports accept: " + string.Join(", ", shared) + ".", "Additional options by report:"];

        foreach (string report in ReportNames)
        {
            string[] additional = Accepted[report].Except(shared, StringComparer.Ordinal).ToArray();

            lines.Add($"  {report}: {(additional.Length == 0 ? "none" : string.Join(", ", additional))}");

            if (report == "tokens")
            {
                lines.Add(
                    "    Uses provider-native counters and capture quality; command, kind, status, duration, top and detailed filters have no token meaning."
                );
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    public static ReportSelection Plan(
        ReportRequest request,
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        string report = request.Report ?? Summary;

        if (!Accepted.TryGetValue(report, out string[]? accepted))
        {
            throw new TraceException($"Unknown report '{report}'. Expected one of: {string.Join(", ", ReportNames)}.");
        }

        string format = request.Format ?? "text";

        if (!Formats.Contains(format, StringComparer.Ordinal))
        {
            throw new TraceException("report --format must be text, markdown, json or csv.");
        }

        foreach (string option in request.Present)
        {
            if (!accepted.Contains(option, StringComparer.Ordinal) && !Common.Contains(option, StringComparer.Ordinal))
            {
                throw new TraceException(
                    $"report {report} does not accept {option}. Applicable options: {string.Join(", ", accepted)}."
                );
            }
        }

        if (request.Present.Count(option => SessionSet.Contains(option)) > 1)
        {
            throw new TraceException("report accepts only one of --session, --last or --all; choose one.");
        }

        if (request.Today && request.Yesterday)
        {
            throw new TraceException("--today and --yesterday are mutually exclusive.");
        }

        if ((request.Today || request.Yesterday)
            && (request.Since is not null || request.Until is not null))
        {
            throw new TraceException("--today and --yesterday cannot be combined with --since or --until.");
        }

        if (request.Session is not null && string.IsNullOrWhiteSpace(request.Session))
        {
            throw new TraceException("--session must be a nonempty session key.");
        }

        RejectBlank(request.Actor, ActorOpt);
        RejectBlank(request.Command, CommandOpt);
        RejectBlank(request.Kind, KindOpt);
        RejectBlank(request.Status, StatusOpt);

        if (request.Source is not null
            && !request.Source.Equals("claude", StringComparison.Ordinal)
            && !request.Source.Equals("codex", StringComparison.Ordinal)
            && !request.Source.Equals("manual", StringComparison.Ordinal))
        {
            throw new TraceException("--source must be claude, codex or manual.");
        }

        int? top = request.Top is null ? null : ParsePositive(request.Top, TopOpt);
        int lastCount = request.Present.Contains(LastOpt) ? ParsePositive(request.Last ?? "1", LastOpt) : 1;

        double? minDuration = request.MinDuration is null
            ? null
            : ParseDuration(request.MinDuration, MinOpt).TotalMilliseconds;

        (DateTimeOffset? lower, DateTimeOffset? upper, string windowDescription) = Window(request, now, zone);

        SessionScopeKind scope;
        string? key = null;
        string scopeDescription;

        if (request.Present.Contains(SessionOpt))
        {
            scope = SessionScopeKind.Explicit;
            key = request.Session;
            scopeDescription = $"session '{key}'";
        }
        else if (request.Present.Contains(AllOpt))
        {
            scope = SessionScopeKind.All;
            scopeDescription = "all sessions";
        }
        else if (request.Present.Contains(LastOpt))
        {
            scope = SessionScopeKind.Last;
            scopeDescription = $"last {lastCount} most recently active session(s)";
        }
        else if (lower is not null || upper is not null)
        {
            scope = SessionScopeKind.All;
            lastCount = 0;
            scopeDescription = "all sessions (a time window selects across sessions)";
        }
        else
        {
            scope = SessionScopeKind.Last;
            lastCount = 1;
            scopeDescription = "most recently active session (default)";
        }

        return new ReportSelection(
            scope,
            key,
            lastCount,
            scopeDescription,
            lower,
            upper,
            windowDescription,
            request.Actor,
            request.Source,
            request.Command,
            request.Kind,
            request.Status,
            minDuration,
            top,
            request.Detailed
        );
    }

    private static void RejectBlank(string? value, string option)
    {
        if (value is not null && string.IsNullOrWhiteSpace(value))
        {
            throw new TraceException($"{option} must be a nonempty value.");
        }
    }

    private static int ParsePositive(string value, string option)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number <= 0)
        {
            throw new TraceException($"{option} must be a positive integer.");
        }

        return number;
    }

    /// <summary>Durations such as 10s, 500ms, 30m, 12h or 7d. Only lowercase unit suffixes are accepted.</summary>
    public static TimeSpan ParseDuration(string value, string option)
    {
        Match match = DurationPattern.Match(value.Trim());

        if (!match.Success)
        {
            throw new TraceException($"{option} must be a duration such as 10s, 500ms, 30m, 12h or 7d.");
        }

        double amount = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);

        double milliseconds = match.Groups[2].Value switch
        {
            "ms" => amount,
            "s" => amount * 1000,
            "m" => amount * 60_000,
            "h" => amount * 3_600_000,
            _ => amount * 86_400_000
        };

        return TimeSpan.FromMilliseconds(milliseconds);
    }

    private static readonly Regex DurationPattern = new(@"^(\d+(?:\.\d+)?)(ms|s|m|h|d)$", RegexOptions.CultureInvariant);

    private static readonly Regex OffsetPattern = new(
        @"\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:?\d{2})$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
    );

    private static (DateTimeOffset? Lower, DateTimeOffset? Upper, string Description) Window(
        ReportRequest request,
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        if (request.Today || request.Yesterday)
        {
            DateTime today = TimeZoneInfo.ConvertTime(now, zone).DateTime.Date;
            DateTime day = request.Yesterday ? today.AddDays(-1) : today;
            DateTimeOffset lower = LocalMidnight(day, zone), upper = LocalMidnight(day.AddDays(1), zone);

            return (lower, upper, $"local calendar date {day:yyyy-MM-dd} ({zone.Id}): [{CommandDisplay.Utc(lower)}, {CommandDisplay.Utc(
                upper
            )})");
        }

        DateTimeOffset? since = request.Since is null ? null : ParseSince(request.Since, now, zone);
        DateTimeOffset? until = request.Until is null ? null : ParseInstant(request.Until, zone, UntilOpt);

        if (since is not null
            && until is not null
            && since >= until)
        {
            throw new TraceException("--since must be earlier than --until; the window is empty or reversed.");
        }

        if (since is null && until is null)
        {
            return (null, null, "all time");
        }

        return (since, until, $"[{(since is null ? "start" : CommandDisplay.Utc(since.Value))}, {(until is null
            ? "end"
            : CommandDisplay.Utc(until.Value))}) (since inclusive, until exclusive)");
    }

    private static DateTimeOffset ParseSince(
        string value,
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        Match match = DurationPattern.Match(value.Trim());

        return match.Success ? now - ParseDuration(value, SinceOpt) : ParseInstant(value, zone, SinceOpt);
    }

    /// <summary>
    /// An ISO date or time. A date or an offsetless time is interpreted in the supplied zone; an explicit offset or Z is
    /// honored exactly.
    /// </summary>
    public static DateTimeOffset ParseInstant(
        string value,
        TimeZoneInfo zone,
        string option
    )
    {
        string text = value.Trim();

        if (OffsetPattern.IsMatch(text))
        {
            if (DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTimeOffset explicitOffset
            ))
            {
                return explicitOffset.ToUniversalTime();
            }
        }
        else if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime local))
        {
            return LocalMidnightOrTime(local, zone);
        }

        throw new TraceException(
            $"{option} must be an ISO date or time, or for --since a duration such as 7d, 12h, 30m, 10s or 500ms."
        );
    }

    private static DateTimeOffset LocalMidnight(DateTime day, TimeZoneInfo zone) => LocalMidnightOrTime(day.Date, zone);

    private static DateTimeOffset LocalMidnightOrTime(DateTime local, TimeZoneInfo zone)
    {
        try
        {
            return new DateTimeOffset(
                TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone),
                TimeSpan.Zero
            );
        }
        catch (ArgumentException)
        {
            throw new TraceException(
                $"The local time '{local:O}' does not exist in zone {zone.Id}; choose another time."
            );
        }
    }
}
