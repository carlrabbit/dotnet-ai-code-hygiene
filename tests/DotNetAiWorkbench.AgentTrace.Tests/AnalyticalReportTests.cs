using System.Text.Json;
using DotNetAiWorkbench.AgentTrace;

namespace DotNetAiWorkbench.AgentTrace.Tests;

/// <summary>M0051 analytical surfaces: `report` structure, `sql` over a transient copy, and deterministic time planning.</summary>
public sealed class AnalyticalReportTests
{
    private static async Task<TemporaryRepository> RecordedRepositoryAsync()
    {
        TemporaryRepository repo = new();

        await repo.Cli("command", "start", "--session", "analysis", "--actor", "a", "--command", "dotnet build");

        await repo.Cli(
            "command",
            "end",
            "--session",
            "analysis",
            "--actor",
            "a",
            "--command",
            "dotnet build",
            "--exit-code",
            "0"
        );

        return repo;
    }

    [Test]
    public async Task SqlInlineRunsOverTransientCopyAndReturnsEachResultSet()
    {
        using TemporaryRepository repo = await RecordedRepositoryAsync();

        ProcessResult result = await repo.Cli(
            "sql",
            "SELECT COUNT(*) AS n FROM commands WHERE pairing_status = 'matched'; SELECT COUNT(*) AS m FROM events",
            "--format",
            "json"
        );

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(ReportTables.Rows(result.Stdout, "result-1").Single()["n"]).IsEqualTo("1");
        await Assert.That(ReportTables.Rows(result.Stdout, "result-2").Single()["m"]).IsEqualTo("2");
    }

    [Test]
    public async Task SqlFileRunsSameStatementsAsInline()
    {
        using TemporaryRepository repo = await RecordedRepositoryAsync();

        File.WriteAllText(System.IO.Path.Combine(repo.Path, "count.sql"), "SELECT COUNT(*) AS n FROM sessions;");

        ProcessResult result = await repo.Cli("sql", "--file", "count.sql", "--format", "json");

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(ReportTables.Rows(result.Stdout, "result-1").Single()["n"]).IsEqualTo("1");
    }

    [Test]
    public async Task SqlSchemaWorksOnEmptyStoreAndListsAnalyticalTables()
    {
        using TemporaryRepository repo = new();
        ProcessResult result = await repo.Cli("sql", "--schema");

        await Assert.That(result.ExitCode).IsEqualTo(0);

        foreach (string table in new[] {
            "events",
            "commands",
            "operations",
            "sessions",
            "actors",
            "gaps",
            "claude_usage",
            "codex_usage",
            "token_captures"
        })
        {
            await Assert.That(result.Stdout.Contains(table, StringComparison.Ordinal)).IsTrue();
        }
    }

    [Test]
    public async Task TokenReportRejectsActivityFiltersAndStatesNoDataDistinctFromZero()
    {
        using TemporaryRepository repo = await RecordedRepositoryAsync();
        ProcessResult tokens = await repo.Cli("report", "tokens", "--session", "analysis", "--format", "json");

        await Assert.That(tokens.ExitCode).IsEqualTo(0);

        await Assert.That(
            tokens.Stdout.Contains(
                "No token usage or capture data matched the selection; no data is not zero consumption.",
                StringComparison.Ordinal
            )
        ).IsTrue();

        ProcessResult text = await repo.Cli("report", "tokens", "--session", "analysis");

        await Assert.That(text.ExitCode).IsEqualTo(0);
        await Assert.That(text.Stdout.Contains("no data is not zero consumption", StringComparison.Ordinal)).IsTrue();

        ProcessResult csv = await repo.Cli("report", "tokens", "--session", "analysis", "--format", "csv");

        await Assert.That(csv.ExitCode).IsEqualTo(0);
        await Assert.That(csv.Stdout.Contains("# section: claude_usage", StringComparison.Ordinal)).IsTrue();
        await Assert.That(csv.Stdout.Contains("# section: capture_quality", StringComparison.Ordinal)).IsTrue();

        ProcessResult invalid = await repo.Cli("report", "tokens", "--command", "dotnet");

        await Assert.That(invalid.ExitCode).IsNotEqualTo(0);
        await Assert.That(invalid.Stderr.Contains("does not accept --command", StringComparison.Ordinal)).IsTrue();

        ProcessResult schema = await repo.Cli("sql", "--schema", "--format", "json");

        await Assert.That(schema.Stdout.Contains("cache_write_input_tokens", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task SqlMalformedStatementFailsWithNonzeroExitAndStderr()
    {
        using TemporaryRepository repo = await RecordedRepositoryAsync();
        ProcessResult result = await repo.Cli("sql", "SELECT FROM nowhere");

        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(string.IsNullOrWhiteSpace(result.Stderr)).IsFalse();
    }

    [Test]
    public async Task SqlMutationsNeverReachTheStore()
    {
        using TemporaryRepository repo = await RecordedRepositoryAsync();
        ProcessResult mutate = await repo.Cli("sql", "DELETE FROM events; DROP TABLE commands");

        await Assert.That(mutate.ExitCode).IsEqualTo(0);

        using JsonDocument export = JsonDocument.Parse((await repo.Cli("export", "--session", "analysis")).Stdout);

        await Assert.That(export.RootElement.GetProperty("events").GetArrayLength()).IsEqualTo(2);

        ProcessResult stillQueryable = await repo.Cli("sql", "SELECT COUNT(*) AS n FROM commands", "--format", "json");

        await Assert.That(ReportTables.Rows(stillQueryable.Stdout, "result-1").Single()["n"]).IsEqualTo("1");
    }

    [Test]
    public async Task ReportJsonAndCsvExposeNamedSections()
    {
        using TemporaryRepository repo = await RecordedRepositoryAsync();
        ProcessResult json = await repo.Cli("report", "--session", "analysis", "--format", "json");

        await Assert.That(json.ExitCode).IsEqualTo(0);

        var sessions = ReportTables.Rows(json.Stdout, "sessions");

        await Assert.That(sessions.Single()["session"]).IsEqualTo("analysis");
        await Assert.That(sessions.Single()["command_pairs"]).IsEqualTo("1");

        ProcessResult csv = await repo.Cli("report", "--session", "analysis", "--format", "csv");

        await Assert.That(csv.ExitCode).IsEqualTo(0);
        await Assert.That(csv.Stdout.Contains("# section: sessions", StringComparison.Ordinal)).IsTrue();
        await Assert.That(csv.Stdout.Contains("# section: notes", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task TodayAndYesterdayUseInjectedClockAndZone()
    {
        TimeZoneInfo utc = TimeZoneInfo.Utc;

        DateTimeOffset now = DateTimeOffset.Parse(
            "2026-12-09T23:59:00+00:00",
            System.Globalization.CultureInfo.InvariantCulture
        );

        ReportSelection today = ReportPlanner.Plan(Request("--today"), now, utc);

        await Assert.That(today.Lower).IsEqualTo(
            DateTimeOffset.Parse("2026-12-09T00:00:00+00:00", System.Globalization.CultureInfo.InvariantCulture)
        );

        await Assert.That(today.Upper).IsEqualTo(
            DateTimeOffset.Parse("2026-12-10T00:00:00+00:00", System.Globalization.CultureInfo.InvariantCulture)
        );

        ReportSelection yesterday = ReportPlanner.Plan(Request("--yesterday"), now, utc);

        await Assert.That(yesterday.Lower).IsEqualTo(
            DateTimeOffset.Parse("2026-12-08T00:00:00+00:00", System.Globalization.CultureInfo.InvariantCulture)
        );

        await Assert.That(yesterday.Upper).IsEqualTo(
            DateTimeOffset.Parse("2026-12-09T00:00:00+00:00", System.Globalization.CultureInfo.InvariantCulture)
        );
    }

    [Test]
    public async Task TodayAndYesterdayAreMutuallyExclusive()
    {
        DateTimeOffset now = DateTimeOffset.Parse(
            "2026-12-09T12:00:00+00:00",
            System.Globalization.CultureInfo.InvariantCulture
        );

        await Assert.That(() => ReportPlanner.Plan(Request("--today", "--yesterday"), now, TimeZoneInfo.Utc)).Throws<TraceException>();
    }

    private static ReportRequest Request(params string[] present)
    {
        HashSet<string> options = new(present, StringComparer.Ordinal);

        return new ReportRequest(
            Report: "summary",
            Session: null,
            Last: null,
            All: true,
            Today: options.Contains("--today"),
            Yesterday: options.Contains("--yesterday"),
            Since: null,
            Until: null,
            Actor: null,
            Source: null,
            Command: null,
            Kind: null,
            Status: null,
            MinDuration: null,
            Top: null,
            Detailed: false,
            Format: "text",
            Present: options
        );
    }
}
