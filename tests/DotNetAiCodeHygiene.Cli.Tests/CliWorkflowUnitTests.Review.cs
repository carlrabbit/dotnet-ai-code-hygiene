using System.Text.Json;
using DotNetAiCodeHygiene.Core;

namespace DotNetAiCodeHygiene.Cli.Tests;

public sealed partial class CliWorkflowUnitTests
{
    private const string ProjectFile = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>";

    [Test]
    public async Task IsolatedRepositorySupportsJsonExplainAndIgnoreLifecycle()
    {
        using var workspace = CliWorkspace.Create("hygiene-cli");
        string repo = workspace.Root;

        workspace.Write("src/Fixture.csproj", ProjectFile);

        workspace.Write(
            "src/Fixture.cs",
            "public class Fixture { public string Long = \"" + new string('x', 205) + "\"; public void Run() { } }\n/// <summary>Die Fixture beschreibt eine ausgewählte Testressource.</summary>\npublic class ReviewedFixture { }\n"
        );

        // Establish the profile and accepted baseline explicitly: the lifecycle assertions below depend on a supported profile
        // state, not on whatever the test host happens to contain before the first check.
        await workspace.PrepareAcceptedBaselineAsync();

        ProcessResult first = await workspace.Run("check", "--output", "json");

        await Assert.That(first.ExitCode).IsEqualTo(0);

        using JsonDocument json = JsonDocument.Parse(first.StandardOutput);

        // Select the deterministic finding by rule, path and symbol rather than by array position: the mandatory profile
        // finding is never ignorable, and docs.summary.required also reports a second symbol in the same file.
        JsonElement firstFinding = json.RootElement.GetProperty("findings").EnumerateArray()
            .Single(
                finding => finding.GetProperty("ruleId").GetString() == "docs.summary.required"
                    && finding.GetProperty("path").GetString() == "src/Fixture.cs"
                    && finding.GetProperty("symbol").GetString() == "Fixture"
            );

        string finding = firstFinding.GetProperty("id").GetString()!;
        string run = json.RootElement.GetProperty("runId").GetString()!;

        await Assert.That(firstFinding.TryGetProperty("path", out _)).IsTrue();
        await Assert.That(firstFinding.TryGetProperty("line", out _)).IsTrue();
        await Assert.That(firstFinding.TryGetProperty("column", out _)).IsTrue();
        await Assert.That(firstFinding.TryGetProperty("fingerprint", out _)).IsFalse();

        JsonElement batchJson = json.RootElement.GetProperty("reviewBatches").EnumerateArray().Single(
            batch => batch.GetProperty("ruleId").GetString() == "docs.summary.quality.review"
        );

        await Assert.That(batchJson.GetProperty("reviewerClass").GetString()).IsEqualTo("implementer");
        await Assert.That(batchJson.GetProperty("mode").GetString()).IsEqualTo("sample");
        await Assert.That(batchJson.GetProperty("populationCount").GetInt32()).IsEqualTo(1);

        // A bare full check selects zero general semantic work: the population is visible but nothing is sampled.
        await Assert.That(
            json.RootElement.GetProperty("reviewBatches").EnumerateArray()
                .All(
                    batch => batch.GetProperty("sampleCount").GetInt32() == 0
                        && batch.GetProperty("items").GetArrayLength() == 0
                )
        ).IsTrue();

        await Assert.That(batchJson.TryGetProperty("populationFingerprint", out _)).IsFalse();
        await Assert.That(first.StandardError).IsEmpty();

        string latestPath = Path.Combine(repo, ".hygiene", ".state", "latest-run.json");
        string latestBeforeExplain = await File.ReadAllTextAsync(latestPath);
        string batchHandle = batchJson.GetProperty("handle").GetString()!;
        // Bare-handle coverage uses the batch identifier the run actually emitted, not a fixed sequence number.
        string bareBatch = batchHandle.Substring(batchHandle.LastIndexOf('/') + 1);
        ProcessResult expandedBare = await workspace.Run("review", "expand", bareBatch, "--output", "json");

        await Assert.That(expandedBare.ExitCode).IsEqualTo(0);

        using (JsonDocument expandedJson = JsonDocument.Parse(expandedBare.StandardOutput))
        {
            JsonElement expandedBatch = expandedJson.RootElement.GetProperty("reviewBatch");

            await Assert.That(expandedBatch.GetProperty("mode").GetString()).IsEqualTo("expanded");
            await Assert.That(expandedBatch.GetProperty("reviewerClass").GetString()).IsEqualTo("frontier");

            await Assert.That(expandedBatch.GetProperty("sampleCount").GetInt32()).IsEqualTo(
                expandedBatch.GetProperty("populationCount").GetInt32()
            );

            await Assert.That(expandedBatch.GetProperty("items")[0].TryGetProperty("summary", out _)).IsTrue();
        }

        await Assert.That(await File.ReadAllTextAsync(latestPath)).IsEqualTo(latestBeforeExplain);

        ProcessResult expandedQualified = await workspace.Run("review", "expand", batchHandle, "--output", "json");

        await Assert.That(expandedQualified.ExitCode).IsEqualTo(0);
        await Assert.That((await workspace.Run("review", "expand", "R-OLD/B-1")).ExitCode).IsEqualTo(3);
        await Assert.That((await workspace.Run("ignore", "B-1")).ExitCode).IsEqualTo(3);

        await Assert.That(
            Directory.GetFiles(Path.Combine(repo, ".hygiene"), "*review*", SearchOption.AllDirectories).Length
        ).IsEqualTo(
            0
        );

        ProcessResult bareExplanation = await workspace.Run("explain", finding, "--output", "json");

        await Assert.That(bareExplanation.ExitCode).IsEqualTo(0);

        ProcessResult explanation = await workspace.Run("explain", run + "/" + finding, "--output", "json");

        await Assert.That(explanation.ExitCode).IsEqualTo(0);

        using (JsonDocument explanationJson = JsonDocument.Parse(explanation.StandardOutput))
        {
            JsonElement value = explanationJson.RootElement;

            foreach (string field in new[] {
                "schemaVersion",
                "ruleId",
                "ruleVersion",
                "classification",
                "path",
                "line",
                "column",
                "observation",
                "reason",
                "suggestion",
                "constraint"
            })
            {
                await Assert.That(value.TryGetProperty(field, out _)).IsTrue();
            }
        }

        ProcessResult textExplanation = await workspace.Run("explain", finding);

        await Assert.That(textExplanation.ExitCode).IsEqualTo(0);
        await Assert.That(textExplanation.StandardOutput).Contains("Observation:");
        await Assert.That(textExplanation.StandardOutput).Contains("Why:");
        await Assert.That(textExplanation.StandardOutput).Contains("Suggestion:");
        await Assert.That(textExplanation.StandardOutput).Contains("Constraint:");
        await Assert.That(await File.ReadAllTextAsync(latestPath)).IsEqualTo(latestBeforeExplain);

        ProcessResult ignored = await workspace.Run("ignore", finding, "--reason", "Reviewed");

        await Assert.That(ignored.ExitCode).IsEqualTo(0);

        using (JsonDocument decisions = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(repo, ".hygiene", "decisions.json"))
        ))
        {
            await Assert.That(decisions.RootElement.TryGetProperty("schemaVersion", out _)).IsTrue();

            JsonElement persistedDecision = decisions.RootElement.GetProperty("decisions")[0];

            await Assert.That(
                persistedDecision.GetProperty("id").GetString()!.StartsWith("I-", StringComparison.Ordinal)
            ).IsTrue();

            await Assert.That(persistedDecision.GetProperty("ruleId").GetString()).IsEqualTo(
                firstFinding.GetProperty("ruleId").GetString()
            );

            await Assert.That(persistedDecision.GetProperty("ruleVersion").GetInt32()).IsEqualTo(2);
            await Assert.That(persistedDecision.GetProperty("path").GetString()).IsEqualTo("src/Fixture.cs");
            await Assert.That(persistedDecision.GetProperty("anchor").GetString()).IsNotEmpty();
            await Assert.That(persistedDecision.GetProperty("fingerprint").GetString()!.Length).IsEqualTo(64);
            await Assert.That(persistedDecision.GetProperty("reason").GetString()).IsEqualTo("Reviewed");
            await Assert.That(DateTimeOffset.TryParse(persistedDecision.GetProperty("createdAt").GetString(), out _)).IsTrue();
        }

        ProcessResult second = await workspace.Run("check", "--output", "json");
        using JsonDocument after = JsonDocument.Parse(second.StandardOutput);

        await Assert.That(after.RootElement.GetProperty("ignoredCount").GetInt32()).IsEqualTo(1);

        ProcessResult list = await workspace.Run("ignores", "--output", "json");

        await Assert.That(list.StandardOutput).Contains("active");

        string ignoreId = JsonDocument.Parse(list.StandardOutput).RootElement.GetProperty("ignores")[0].GetProperty(
            "id"
        ).GetString()!;

        ProcessResult fileFiltered = await workspace.Run("ignores", "src/Fixture.cs", "--output", "json");
        using JsonDocument filteredFile = JsonDocument.Parse(fileFiltered.StandardOutput);

        await Assert.That(filteredFile.RootElement.GetProperty("ignores").GetArrayLength()).IsEqualTo(1);

        ProcessResult directoryFiltered = await workspace.Run("ignores", "src", "--output", "json");
        using JsonDocument filteredDirectory = JsonDocument.Parse(directoryFiltered.StandardOutput);

        await Assert.That(filteredDirectory.RootElement.GetProperty("ignores").GetArrayLength()).IsEqualTo(1);
        await Assert.That((await workspace.Run("unignore", ignoreId)).ExitCode).IsEqualTo(0);

        ProcessResult staleHandle = await workspace.Run("explain", "R-OLD/F-1");

        await Assert.That(staleHandle.ExitCode).IsEqualTo(3);

        // Semantic review is requested explicitly by path, which is the only scope that samples general obligations here.
        ProcessResult explicitReview = await workspace.Run("check", "src/Fixture.cs", "--output", "json");

        if (explicitReview.ExitCode != 0)
        {
            throw new InvalidOperationException($"Explicit-path review check failed: {explicitReview.StandardError}");
        }

        using (JsonDocument explicitJson = JsonDocument.Parse(explicitReview.StandardOutput))
        {
            JsonElement explicitBatch = explicitJson.RootElement.GetProperty("reviewBatches").EnumerateArray()
                .Single(
                    batch => batch.GetProperty("ruleId").GetString() == "docs.summary.quality.review"
                );

            await Assert.That(explicitBatch.GetProperty("sampleCount").GetInt32()).IsEqualTo(1);

            await Assert.That(explicitBatch.GetProperty("items")[0].GetProperty("summary").GetString()).Contains(
                "Fixture"
            );

            string explicitHandle = explicitBatch.GetProperty("handle").GetString()!;
            string explicitLatest = await File.ReadAllTextAsync(latestPath);

            ProcessResult explicitExpansion = await workspace.Run(
                "review",
                "expand",
                explicitHandle,
                "--output",
                "json"
            );

            if (explicitExpansion.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Explicit batch expansion failed: {explicitExpansion.StandardError}"
                );
            }

            await Assert.That(await File.ReadAllTextAsync(latestPath)).IsEqualTo(explicitLatest);
        }

        ProcessResult text = await workspace.Run("check", "--output", "text");

        await Assert.That(text.ExitCode).IsEqualTo(0);
        await Assert.That(text.StandardError).IsEmpty();
        await Assert.That(text.StandardOutput).Contains("Run R-");
        await Assert.That(text.StandardOutput).Contains("finding(s)");
        // Physical line length and control-flow layout are Autoformat mechanical rules now; bare text output reports the
        // deterministic Hygiene findings with their identities and locations.
        await Assert.That(text.StandardOutput).Contains("F-");
        await Assert.That(text.StandardOutput).Contains("docs.summary.required");
        await Assert.That(text.StandardOutput).Contains("src/Fixture.cs:");
        await Assert.That((await workspace.Run("rules", "disable", "docs.summary.required")).ExitCode).IsEqualTo(0);

        ProcessResult empty = await workspace.Run("check", "--output", "json");
        using JsonDocument noFindings = JsonDocument.Parse(empty.StandardOutput);

        await Assert.That(noFindings.RootElement.GetProperty("schemaVersion").GetInt32()).IsEqualTo(2);

        await Assert.That(
            noFindings.RootElement.GetProperty("runId").GetString()!.StartsWith("R-", StringComparison.Ordinal)
        ).IsTrue();

        // The disabled deterministic rule no longer reports; the mandatory profile analysis finding is a separate contract.
        await Assert.That(
            noFindings.RootElement.GetProperty("findings").EnumerateArray()
                .Any(
                    finding => finding.GetProperty("ruleId").GetString() == "docs.summary.required"
                )
        ).IsFalse();

        await Assert.That(noFindings.RootElement.GetProperty("ignoredCount").GetInt32()).IsEqualTo(0);
        await Assert.That(noFindings.RootElement.GetProperty("reviewBatches").GetArrayLength()).IsEqualTo(26);

        await Assert.That((await workspace.Run("rules", "disable", "docs.summary.quality.review")).ExitCode).IsEqualTo(
            0
        );

        ProcessResult reviewDisabled = await workspace.Run("check", "--output", "json");
        using JsonDocument reviewDisabledJson = JsonDocument.Parse(reviewDisabled.StandardOutput);

        await Assert.That(reviewDisabledJson.RootElement.GetProperty("reviewBatches").GetArrayLength()).IsEqualTo(25);

        await Assert.That(
            reviewDisabledJson.RootElement.GetProperty("reviewBatches")[0].GetProperty("ruleId").GetString()
        ).IsEqualTo(
            "modernization.var-style"
        );

        await Assert.That(reviewDisabledJson.RootElement.GetProperty("findings").GetArrayLength()).IsEqualTo(
            noFindings.RootElement.GetProperty("findings").GetArrayLength()
        );

        await Assert.That((await workspace.Run("rules", "enable", "docs.summary.required")).ExitCode).IsEqualTo(0);
        await Assert.That((await workspace.Run("rules", "enable", "docs.summary.required")).ExitCode).IsEqualTo(0);

        ProcessResult enabledAgain = await workspace.Run("check", "--output", "json");
        using JsonDocument enabledResult = JsonDocument.Parse(enabledAgain.StandardOutput);

        await Assert.That(enabledResult.RootElement.GetProperty("findings").GetArrayLength()).IsGreaterThan(0);

        ProcessResult unknownRule = await workspace.Run("rules", "enable", "unknown.rule");

        await Assert.That(unknownRule.ExitCode).IsEqualTo(3);

        ProcessResult conflictingTargets = await workspace.Run("check", "src/Fixture.cs", "--changed");

        await Assert.That(conflictingTargets.ExitCode).IsEqualTo(2);

        ProcessResult invalidTarget = await workspace.Run("check", "missing.cs");

        await Assert.That(invalidTarget.ExitCode).IsEqualTo(3);

        ProcessResult noGit = await workspace.RunWithoutGit("check", "--changed");

        await Assert.That(noGit.ExitCode).IsEqualTo(4);

        string configPath = Path.Combine(repo, ".hygiene", "config.json");
        const string malformedConfig = "{\"schemaVersion\":99,\"disabledRules\":[]}";

        await File.WriteAllTextAsync(configPath, malformedConfig);

        ProcessResult badState = await workspace.Run("rules");

        await Assert.That(badState.ExitCode).IsEqualTo(3);
        await Assert.That(await File.ReadAllTextAsync(configPath)).IsEqualTo(malformedConfig);
        File.Delete(configPath);

        string decisionsPath = Path.Combine(repo, ".hygiene", "decisions.json");
        const string malformedDecisions = "{\"schemaVersion\":99,\"decisions\":[]}";

        await File.WriteAllTextAsync(decisionsPath, malformedDecisions);
        badState = await workspace.Run("check", "--output", "json");
        await Assert.That(badState.ExitCode).IsEqualTo(3);
        await Assert.That(await File.ReadAllTextAsync(decisionsPath)).IsEqualTo(malformedDecisions);
    }

    [Test]
    public async Task PositionalRecordReviewItemFieldsPersistAcrossCheckExpandAndHandoff()
    {
        // The repository is unborn: the record review identities must not depend on a valid HEAD being present.
        using var workspace = await CliWorkspace.CreateBootstrappedAsync("hygiene-record-review-cli");

        workspace.Write("src/Fixture.csproj", ProjectFile);

        const string apiSource = "/// <summary>Ein gültiger Typ.</summary>\n/// <param name=\"Name\">Der Anzeigename.</param>\npublic record Person(string Name);\n";

        workspace.Write("src/Api.cs", apiSource);

        ProcessResult check = await workspace.Run("check", "src/Api.cs", "--output", "json");

        if (check.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Explicit-path check on an unborn repository failed ({check.ExitCode}): {check.StandardError}"
            );
        }

        using JsonDocument checkJson = JsonDocument.Parse(check.StandardOutput);

        JsonElement checkBatch = checkJson.RootElement.GetProperty("reviewBatches").EnumerateArray()
            .Single(
                batch => batch.GetProperty("ruleId").GetString() == "docs.summary.quality.review"
            );

        JsonElement checkItem = checkBatch.GetProperty("items").EnumerateArray()
            .FirstOrDefault(
                item => item.GetProperty("symbol").GetString() == "T:Person.Name"
            );

        if (checkItem.ValueKind == JsonValueKind.Undefined)
        {
            throw new InvalidOperationException("Explicit-path gate did not select the positional-record subject.");
        }

        AssertPositionalReviewItem(checkItem);

        ProcessResult expanded = await workspace.Run("review", "expand", "B-34", "--output", "json");

        await Assert.That(expanded.ExitCode).IsEqualTo(0);

        using JsonDocument expandedJson = JsonDocument.Parse(expanded.StandardOutput);

        JsonElement expandedItem = expandedJson.RootElement.GetProperty("reviewBatch").GetProperty("items").EnumerateArray()
            .Single(
                item => item.GetProperty("symbol").GetString() == "T:Person.Name"
            );

        AssertPositionalReviewItem(expandedItem);

        ProcessResult handoff = await workspace.Run("review", "handoff", "B-34");

        if (handoff.ExitCode != 0)
        {
            throw new InvalidOperationException(handoff.StandardError);
        }

        await Assert.That(handoff.ExitCode).IsEqualTo(0);

        string handoffLine = handoff.StandardOutput.Split('\n').Single(
            line => line.TrimStart().StartsWith("Review handoff written: ", StringComparison.Ordinal)
        );

        string handoffPath = handoffLine[(handoffLine.IndexOf("Review handoff written: ", StringComparison.Ordinal) + "Review handoff written: ".Length)..].Trim();
        using JsonDocument handoffJson = JsonDocument.Parse(await File.ReadAllTextAsync(handoffPath));

        JsonElement handoffItem = handoffJson.RootElement.GetProperty("items").EnumerateArray()
            .Single(
                item => item.GetProperty("symbol").GetString() == "T:Person.Name"
            );

        AssertPositionalReviewItem(handoffItem);
    }

    private static void AssertPositionalReviewItem(JsonElement item)
    {
        if (item.GetProperty("id").GetString() != "RI-2"
            || item.GetProperty("path").GetString() != "src/Api.cs"
            || item.GetProperty("line").GetInt32() != 3
            || item.GetProperty("column").GetInt32() != 22
            || item.GetProperty("symbol").GetString() != "T:Person.Name"
            || item.GetProperty("summary").GetString() != "Der Anzeigename."
            || item.GetProperty("declaration").GetString() != "Person")
        {
            throw new InvalidOperationException(
                "Positional-record review item differs from the accepted M0006 public representation."
            );
        }
    }

    [Test]
    public async Task ReviewAcceptReportsOnlyCurrentNormalSampleItems()
    {
        using var workspace = CliWorkspace.Create("hygiene-cli-review-accept");
        string repo = workspace.Root;

        workspace.Write("src/Fixture.csproj", ProjectFile);

        string source = string.Join(
            "\n",
            Enumerable.Range(0, 32).Select(
                i => $"/// <summary>A useful API description for item {i}.</summary>\npublic class Subject{i} {{ }}"
            )
        );

        workspace.Write("src/Fixture.cs", source);
        workspace.Commit("initial review population");

        ProcessResult bootstrap = await workspace.Run("bootstrap", "--output", "json");

        await Assert.That(bootstrap.ExitCode).IsEqualTo(0);

        string[] portfolioRules = [
            "architecture.abstraction.necessity",
            "architecture.indirection.value",
            "architecture.responsibility.cohesion",
            "architecture.boundary.ownership",
            "architecture.authority.uniqueness",
            "architecture.lifecycle.binding",
            "architecture.mechanism.explicitness",
            "behavior.error.contract",
            "behavior.validation.boundary",
            "behavior.state.consistency",
            "behavior.resource.ownership",
            "tests.assertion.effectiveness",
            "tests.change-contract.coverage",
            "tests.isolation.coupling",
            "docs.summary.language.german.review",
            "comments.intent.review"
        ];

        foreach (string ruleId in portfolioRules)
        {
            ProcessResult disabledRule = await workspace.Run("rules", "disable", ruleId);

            await Assert.That(disabledRule.ExitCode).IsEqualTo(0);
        }

        ProcessResult check = await workspace.Run("check", "--review-all", "--output", "json");

        await Assert.That(check.ExitCode).IsEqualTo(0);

        using JsonDocument checkedOutput = JsonDocument.Parse(check.StandardOutput);

        JsonElement quality = checkedOutput.RootElement.GetProperty("reviewBatches").EnumerateArray().Single(
            x => x.GetProperty("ruleId").GetString() == "docs.summary.quality.review"
        );

        await Assert.That(quality.GetProperty("populationCount").GetInt32()).IsEqualTo(32);
        await Assert.That(quality.GetProperty("sampleCount").GetInt32()).IsEqualTo(10);

        string handle = quality.GetProperty("handle").GetString()!;
        string itemId = quality.GetProperty("items")[0].GetProperty("id").GetString()!;
        ProcessResult mixed = await workspace.Run("review", "accept", handle, itemId, "--all");

        await Assert.That(mixed.ExitCode).IsEqualTo(2);
        await Assert.That(mixed.StandardError).Contains("Use either item IDs or --all");

        ProcessResult accepted = await workspace.Run("review", "accept", handle, itemId, "--output", "json");

        await Assert.That(accepted.ExitCode).IsEqualTo(0);

        using (JsonDocument json = JsonDocument.Parse(accepted.StandardOutput))
        {
            JsonElement result = json.RootElement;

            await Assert.That(result.GetProperty("schemaVersion").GetInt32()).IsEqualTo(1);
            await Assert.That(result.GetProperty("batchHandle").GetString()).IsEqualTo(handle);
            await Assert.That(result.GetProperty("ruleId").GetString()).IsEqualTo("docs.summary.quality.review");
            await Assert.That(result.GetProperty("acceptedCount").GetInt32()).IsEqualTo(1);
            await Assert.That(result.GetProperty("acceptedItemIds")[0].GetString()).IsEqualTo(itemId);
            await Assert.That(accepted.StandardOutput.Contains("ticket", StringComparison.OrdinalIgnoreCase)).IsFalse();
        }

        ProcessResult duplicate = await workspace.Run("review", "accept", handle, itemId);

        await Assert.That(duplicate.ExitCode).IsEqualTo(3);
        await Assert.That(duplicate.StandardError).Contains("rerun hygiene check");

        ProcessResult nextCheck = await workspace.Run("check", "--review-all", "--output", "json");

        await Assert.That(nextCheck.ExitCode).IsEqualTo(0);

        using JsonDocument next = JsonDocument.Parse(nextCheck.StandardOutput);

        JsonElement nextQuality = next.RootElement.GetProperty("reviewBatches").EnumerateArray().Single(
            x => x.GetProperty("ruleId").GetString() == "docs.summary.quality.review"
        );

        ProcessResult acceptAll = await workspace.Run(
            "review",
            "accept",
            nextQuality.GetProperty("handle").GetString()!,
            "--all",
            "--output",
            "json"
        );

        await Assert.That(acceptAll.ExitCode).IsEqualTo(0);

        using JsonDocument allResult = JsonDocument.Parse(acceptAll.StandardOutput);

        await Assert.That(allResult.RootElement.GetProperty("acceptedCount").GetInt32()).IsEqualTo(
            nextQuality.GetProperty("sampleCount").GetInt32()
        );

        _ = repo;
    }

    [Test]
    public async Task ModernizationReviewDecideRecordsOneOccurrenceAndItemAcceptanceIsRejected()
    {
        using var workspace = CliWorkspace.Create("hygiene-cli-modernization-decision");

        workspace.Write("src/Fixture.csproj", ProjectFile);

        string sourcePath = Path.Combine(workspace.Root, "src", "Fixture.cs");

        workspace.Write("src/Fixture.cs", "public class Fixture { public void Run() { } }\n");

        workspace.Write(
            ".editorconfig",
            "root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = false:warning\ncsharp_style_var_when_type_is_apparent = false:warning\ncsharp_style_var_elsewhere = false:warning\n"
        );

        workspace.Commit("source exception review checkpoint");

        ProcessResult bootstrap = await workspace.Run("bootstrap", "--output", "json");

        await Assert.That(bootstrap.ExitCode).IsEqualTo(0);
        workspace.Commit("source exception profile checkpoint");

        // Bootstrap canonicalizes literal var declarations, so the noncanonical review input is introduced after the baseline.
        workspace.Edit(
            "src/Fixture.cs",
            "public class Fixture { public void Run() { var first = 1; var second = 2; } }\n"
        );

        ProcessResult check = await workspace.Run("check", "src/Fixture.cs", "--output", "json");

        await Assert.That(check.ExitCode).IsEqualTo(0);

        using JsonDocument checkedResult = JsonDocument.Parse(check.StandardOutput);

        JsonElement batch = checkedResult.RootElement.GetProperty("reviewBatches").EnumerateArray()
            .Single(
                candidate => candidate.GetProperty("ruleId").GetString() == "modernization.var-style"
            );

        JsonElement item = batch.GetProperty("items")[0];
        JsonElement occurrences = item.GetProperty("occurrences");

        await Assert.That(occurrences.GetArrayLength()).IsEqualTo(2);

        string handle = batch.GetProperty("handle").GetString()!;
        string occurrenceId = occurrences[0].GetProperty("id").GetString()!;
        string itemId = item.GetProperty("id").GetString()!;

        ProcessResult decision = await workspace.Run(
            "review",
            "decide",
            handle,
            occurrenceId,
            "--verdict",
            "retain",
            "--output",
            "json"
        );

        await Assert.That(decision.ExitCode).IsEqualTo(3);
        await Assert.That(decision.StandardError).Contains("source-local suppression");

        ProcessResult invalidAccept = await workspace.Run("review", "accept", handle, itemId);

        await Assert.That(invalidAccept.ExitCode).IsEqualTo(3);
        await Assert.That(invalidAccept.StandardError).Contains("independent occurrence decisions");

        ProcessResult repeat = await workspace.Run("check", "src/Fixture.cs", "--output", "json");
        using JsonDocument repeated = JsonDocument.Parse(repeat.StandardOutput);

        JsonElement repeatedBatch = repeated.RootElement.GetProperty("reviewBatches").EnumerateArray()
            .Single(
                candidate => candidate.GetProperty("ruleId").GetString() == "modernization.var-style"
            );

        await Assert.That(
            repeatedBatch.GetProperty("items")[0].GetProperty("occurrences")[0].TryGetProperty("decision", out _)
        ).IsFalse();

        _ = sourcePath;
    }

    [Test]
    public async Task CheckBaseAndReviewAllAreExplicitGateModesWithProcessErrors()
    {
        using var workspace = CliWorkspace.Create("hygiene-cli-gate-modes", "main");

        workspace.Write("src/Fixture.csproj", ProjectFile);

        workspace.Write(
            "src/Api.cs",
            "/// <summary>A useful API description.</summary>\npublic class Api { public int Value => 1; }"
        );

        workspace.Commit("gate input checkpoint");

        ProcessResult bootstrap = await workspace.Run("bootstrap");

        await Assert.That(bootstrap.ExitCode).IsEqualTo(0);
        workspace.Commit("gate baseline");

        string gateBaseline = workspace.Git.Head;

        workspace.Git.Reference("main", gateBaseline).Related("main");

        string sourcePath = Path.Combine(workspace.Root, "src", "Api.cs");

        workspace.Edit(
            "src/Api.cs",
            "/// <summary>A useful API description.</summary>\npublic class Api { public int Value => 2; }\n/// <summary>A second useful API description.</summary>\npublic class ApiTwo { }"
        );

        // The worktree diff against the base is one hunk covering the changed declaration and the added second type.
        workspace.Git.ChangedSince("main", "src/Api.cs").Hunk("main", "src/Api.cs", new ChangedHunk(2, 3));

        ProcessResult bare = await workspace.Run("check", "--output", "json");

        using (JsonDocument output = JsonDocument.Parse(bare.StandardOutput))
        {
            await Assert.That(
                output.RootElement.GetProperty("reviewBatches").EnumerateArray().All(
                    batch => batch.GetProperty("sampleCount").GetInt32() == 0
                )
            ).IsTrue();
        }

        ProcessResult pr = await workspace.Run("check", "--base", "main", "--output", "json");

        await Assert.That(pr.ExitCode).IsEqualTo(0);

        using (JsonDocument output = JsonDocument.Parse(pr.StandardOutput))
        {
            JsonElement quality = output.RootElement.GetProperty("reviewBatches").EnumerateArray().Single(
                batch => batch.GetProperty("ruleId").GetString() == "docs.summary.quality.review"
            );

            await Assert.That(quality.GetProperty("populationCount").GetInt32()).IsEqualTo(2);

            await Assert.That(
                output.RootElement.GetProperty("reviewBatches").EnumerateArray().Where(
                    batch => batch.GetProperty("ruleId").GetString()!.StartsWith(
                        "architecture.",
                        StringComparison.Ordinal
                    )
                        || batch.GetProperty("ruleId").GetString()!.StartsWith("behavior.", StringComparison.Ordinal)
                        || batch.GetProperty("ruleId").GetString()!.StartsWith("tests.", StringComparison.Ordinal)
                        || batch.GetProperty("ruleId").GetString()!.StartsWith(
                            "docs.summary.",
                            StringComparison.Ordinal
                        )
                        || batch.GetProperty("ruleId").GetString() == "comments.intent.review"
                ).Sum(
                    batch => batch.GetProperty("sampleCount").GetInt32()
                )
            ).IsGreaterThan(
                0
            );

            await Assert.That(quality.GetProperty("sampleCount").GetInt32()).IsLessThanOrEqualTo(10);
        }

        ProcessResult all = await workspace.Run("check", "--review-all", "--output", "json");

        await Assert.That(all.ExitCode).IsEqualTo(0);

        using (JsonDocument output = JsonDocument.Parse(all.StandardOutput))
        {
            await Assert.That(
                output.RootElement.GetProperty("reviewBatches").EnumerateArray().Sum(
                    batch => batch.GetProperty("sampleCount").GetInt32()
                )
            ).IsGreaterThan(
                0
            );
        }

        ProcessResult badRef = await workspace.Run("check", "--base", "no-such-ref");

        await Assert.That(badRef.ExitCode).IsEqualTo(3);
        await Assert.That(badRef.StandardError).Contains("invalid or has no merge base");
        await Assert.That((await workspace.Run("check", "src/Api.cs", "--base", "main")).ExitCode).IsEqualTo(2);
        await Assert.That((await workspace.Run("check", "--changed", "--review-all")).ExitCode).IsEqualTo(2);
        await Assert.That((await workspace.Run("check", "src/Api.cs", "--review-all")).ExitCode).IsEqualTo(2);
        _ = sourcePath;
    }

    [Test]
    public async Task HandoffCommandWritesDefaultAndExternalRequestsAgainstStableGitGate()
    {
        using var workspace = await CliWorkspace.CreateBootstrappedAsync("hygiene-cli-handoff");
        string repo = workspace.Root;

        string external = Path.Combine(
            Path.GetTempPath(),
            "hygiene-cli-handoff-outside-" + Guid.NewGuid().ToString("N")
        );

        try
        {
            workspace.Write("src/Fixture.csproj", ProjectFile);

            workspace.Write(
                "src/Fixture.cs",
                "/// <summary>Eine verständliche Fixturebeschreibung.</summary>\npublic class Fixture { }\n"
            );

            ProcessResult check = await workspace.Run("check", "--review-all", "--output", "json");

            if (check.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Review-all check on an unborn repository failed ({check.ExitCode}): {check.StandardError}"
                );
            }

            using JsonDocument json = JsonDocument.Parse(check.StandardOutput);

            string handle = json.RootElement.GetProperty("reviewBatches").EnumerateArray()
                .Single(
                    batch => batch.GetProperty("ruleId").GetString() == "docs.summary.quality.review"
                ).GetProperty(
                    "handle"
                ).GetString()!;

            ProcessResult defaultHandoff = await workspace.Run("review", "handoff", "B-34");

            if (defaultHandoff.ExitCode != 0)
            {
                throw new InvalidOperationException(defaultHandoff.StandardError);
            }

            await Assert.That(defaultHandoff.ExitCode).IsEqualTo(0);
            await Assert.That(defaultHandoff.StandardOutput).Contains(".hygiene");
            await Assert.That(defaultHandoff.StandardOutput).Contains("Status: escalation-required");

            string handoffLine = defaultHandoff.StandardOutput.Split('\n').Single(
                line => line.TrimStart().StartsWith("Review handoff written: ", StringComparison.Ordinal)
            );

            string defaultPath = handoffLine[(handoffLine.IndexOf("Review handoff written: ", StringComparison.Ordinal) + "Review handoff written: ".Length)..].Trim();

            await Assert.That(File.Exists(defaultPath)).IsTrue();

            string externalPath = Path.Combine(external, "nested", "request.json");

            ProcessResult externalHandoff = await workspace.Run(
                "review",
                "handoff",
                handle,
                "--file",
                externalPath,
                "--output",
                "json"
            );

            await Assert.That(externalHandoff.ExitCode).IsEqualTo(0);
            await Assert.That(File.Exists(externalPath)).IsTrue();

            using JsonDocument handoffReport = JsonDocument.Parse(externalHandoff.StandardOutput);

            await Assert.That(handoffReport.RootElement.GetProperty("status").GetString()).IsEqualTo(
                "escalation-required"
            );

            await Assert.That(handoffReport.RootElement.GetProperty("reviewerClass").GetString()).IsNotNull();

            using JsonDocument externalJson = JsonDocument.Parse(await File.ReadAllTextAsync(externalPath));

            await Assert.That(externalJson.RootElement.GetProperty("mode").GetString()).IsEqualTo("expanded");

            string stalePath = Path.Combine(external, "stale", "request.json");

            workspace.Edit(
                "src/Fixture.cs",
                "/// <summary>Eine geänderte verständliche Fixturebeschreibung.</summary>\npublic class Fixture { }\n"
            );

            ProcessResult stale = await workspace.Run("review", "handoff", "B-34", "--file", stalePath);

            await Assert.That(stale.ExitCode).IsEqualTo(3);
            await Assert.That(stale.StandardError).Contains("rerun hygiene check");
            await Assert.That(File.Exists(stalePath)).IsFalse();
        }
        finally
        {
            if (Directory.Exists(external))
            {
                CliTestFiles.DeleteTree(external);
            }
        }

        _ = repo;
    }

    [Test]
    public async Task HelpForAgentsListsTheWorkflowContract()
    {
        using var workspace = CliWorkspace.Create("hygiene-help-agent");
        ProcessResult help = await workspace.Run("help", "--agent");

        await Assert.That(help.ExitCode).IsEqualTo(0);
        await Assert.That(help.StandardOutput).Contains("Workflow:");

        foreach (string required in new[] {
            "Semantic check targets:",
            "--base",
            "--review-all",
            "Exit 0",
            "--output text|json",
            "without mutation",
            "--changed",
            "mutate source",
            "formatter preview",
            "disposable clean checkout",
            "valid Git HEAD recovery checkpoint",
            "findings",
            "review accept",
            "hygiene:retain modernization.",
            "review expand",
            "review handoff",
            "17 focused",
            ".hygiene",
            "no model/provider",
            "dotnet hygiene"
        })
        {
            await Assert.That(help.StandardOutput).Contains(required);
        }
    }
}
