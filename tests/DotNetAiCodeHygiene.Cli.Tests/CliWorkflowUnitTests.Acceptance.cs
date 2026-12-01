using System.Text.Json;

namespace DotNetAiCodeHygiene.Cli.Tests;

public sealed partial class CliWorkflowUnitTests
{
    [Test]
    public async Task NativeSuppressionsAreValidatedSeparatelyAndDoNotDisableOtherSdkFixes()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-native-suppression-" + Guid.NewGuid().ToString("N"));
        using var ws = CliWorkspace.Adopt(repo);

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string sourcePath = Path.Combine(repo, "src", "Fixture.cs");
            string varStylePath = Path.Combine(repo, "src", "VarStyle.cs");
            string exactStylePath = Path.Combine(repo, "src", "ExactStyle.cs");
            const string valid = "public class Native\n{\n#pragma warning disable IDE0090 // This explicit construction is required by the serializer contract.\n    public object Explicit = new object();\n#pragma warning restore IDE0090\n    public object Ordinary = new object();\n    public int Count = default(int);\n}\n";
            const string hygieneSemantic = "public class VarStyle\n{\n    public void Run()\n    {\n        // hygiene:retain modernization.var-style -- This explicit local type documents the interop boundary.\n        var retained = 1; var ordinary = 2;\n    }\n}\n";
            const string exactDiagnosticIdentity = "#pragma warning disable IDE0007 // An explicit local type is required at this interoperability boundary.\npublic class ExactStyle { public void Run() { var apparent = new Widget(); int retained = 1; } }\n#pragma warning restore IDE0007\npublic class Widget { }\n";

            await File.WriteAllTextAsync(sourcePath, valid);
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", ".editorconfig"),
                "[*.cs]\ncsharp_style_var_for_built_in_types = false:warning\ncsharp_style_var_when_type_is_apparent = false:warning\ncsharp_style_var_elsewhere = false:warning\n[ExactStyle.cs]\ncsharp_style_var_for_built_in_types = true:warning\ncsharp_style_var_when_type_is_apparent = false:warning\n"
            );
            Directory.CreateDirectory(Path.Combine(repo, ".hygiene"));
            await File.WriteAllTextAsync(
                Path.Combine(repo, ".hygiene", "config.json"),
                "{\"schemaVersion\":1,\"disabledRules\":[\"modernization.expression-body\",\"modernization.collection-expression\",\"modernization.primary-constructor\",\"modernization.switch-expression\",\"modernization.conditional\",\"modernization.object-initializer\",\"modernization.readonly-field\",\"modernization.inline-declaration\"]}\n"
            );
            await ws.PrepareAcceptedBaselineAsync();
            // Bootstrap canonicalizes literal var declarations and would strip the retention comments' subjects, so the semantic
            // candidate fixtures are introduced only after the accepted baseline.
            await File.WriteAllTextAsync(varStylePath, hygieneSemantic);
            await File.WriteAllTextAsync(exactStylePath, exactDiagnosticIdentity);

            ProcessResult validCheck = await ws.Run("check", "--output", "json");

            if (validCheck.ExitCode != 0)
            {
                throw new InvalidOperationException($"Hygiene check failed: {validCheck.StandardError}");
            }

            await Assert.That(validCheck.ExitCode).IsEqualTo(0);

            if (string.IsNullOrWhiteSpace(validCheck.StandardOutput))
            {
                throw new InvalidOperationException(
                    $"Hygiene check returned no JSON. stderr={validCheck.StandardError}"
                );
            }
            using (JsonDocument validJson = JsonDocument.Parse(validCheck.StandardOutput))
            {
                string[] sourceExceptionMessages = validJson.RootElement.GetProperty("findings").EnumerateArray()
                    .Where(
                        finding => finding.GetProperty("ruleId").GetString() == "modernization.source-exception"
                    )
                    .Select(
                        finding => finding.GetProperty("message").GetString()!
                    ).ToArray();

                await Assert.That(sourceExceptionMessages).IsEmpty();
                await Assert.That(validJson.RootElement.GetProperty("reviewBatches").ToString()).DoesNotContain(
                    "VarStyle.cs"
                );
            }

            string closingBracePath = Path.Combine(repo, "src", "ClosingBrace.cs");
            const string closingBraceSource = "public class ClosingBrace\n{\n    public void Run()\n    {\n        var earlier = 42;\n\n        // hygiene:retain modernization.var-style -- Explicit typing is required by an interoperability constraint.\n    }\n}\n";

            await File.WriteAllTextAsync(closingBracePath, closingBraceSource);

            ProcessResult closingBraceCheck = await ws.Run("check", "--review-all", "--output", "json");

            if (closingBraceCheck.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Explicit review-all check on the closing-brace fixture failed: {closingBraceCheck.StandardError}"
                );
            }
            using (JsonDocument closingJson = JsonDocument.Parse(closingBraceCheck.StandardOutput))
            {
                await Assert.That(
                    closingJson.RootElement.GetProperty("findings").EnumerateArray().Any(
                        finding =>
                            finding.GetProperty("ruleId").GetString() == "modernization.source-exception"
                            &&
                                finding.GetProperty("path").GetString() == "src/ClosingBrace.cs"
                            &&
                                finding.GetProperty("message").GetString()!.Contains(
                                    "Malformed",
                                    StringComparison.Ordinal
                                )
                    )
                ).IsTrue();

                JsonElement closingBatch = closingJson.RootElement.GetProperty("reviewBatches").EnumerateArray()
                    .Single(
                        batch => batch.GetProperty("ruleId").GetString() == "modernization.var-style"
                    );

                await Assert.That(
                    closingBatch.GetProperty("items").EnumerateArray()
                        .SelectMany(
                            item => item.GetProperty("occurrences").EnumerateArray()
                        )
                        .Any(
                            occurrence => occurrence.GetProperty("path").GetString() == "src/ClosingBrace.cs"
                                &&
                                occurrence.GetProperty("originalSyntax").GetString()!.Contains(
                                    "earlier = 42",
                                    StringComparison.Ordinal
                                )
                        )
                ).IsTrue();
            }

            ProcessResult boundedReview = await ws.Run("check", "--review-all", "--output", "json");

            if (boundedReview.ExitCode != 0)
            {
                throw new InvalidOperationException($"Bounded review-all check failed: {boundedReview.StandardError}");
            }
            using (JsonDocument reviewJson = JsonDocument.Parse(boundedReview.StandardOutput))
            {
                JsonElement varStyle = reviewJson.RootElement.GetProperty("reviewBatches").EnumerateArray()
                    .Single(
                        batch => batch.GetProperty("ruleId").GetString() == "modernization.var-style"
                    );
                JsonElement[] sampledOccurrences = varStyle.GetProperty("items").EnumerateArray()
                    .SelectMany(
                        item => item.GetProperty("occurrences").EnumerateArray()
                    ).ToArray();

                await Assert.That(
                    sampledOccurrences.Any(
                        item => item.GetProperty("path").GetString() == "src/VarStyle.cs"
                            &&
                            item.GetProperty("originalSyntax").GetString()!.Contains(
                                "ordinary = 2",
                                StringComparison.Ordinal
                            )
                    )
                ).IsTrue();
                await Assert.That(
                    sampledOccurrences.Any(
                        item => item.GetProperty("path").GetString() == "src/VarStyle.cs"
                            &&
                            item.GetProperty("originalSyntax").GetString()!.Contains(
                                "retained = 1",
                                StringComparison.Ordinal
                            )
                    )
                ).IsFalse();
                await Assert.That(
                    sampledOccurrences.Any(
                        item => item.GetProperty("path").GetString() == "src/ExactStyle.cs"
                            &&
                            item.GetProperty("diagnosticId").GetString() == "IDE0008"
                    )
                ).IsTrue();
                await Assert.That(
                    sampledOccurrences.Any(
                        item => item.GetProperty("path").GetString() == "src/ExactStyle.cs"
                            &&
                            item.GetProperty("diagnosticId").GetString() == "IDE0007"
                    )
                ).IsFalse();
                await Assert.That(
                    sampledOccurrences.Any(
                        item => item.GetProperty("path").GetString() == "src/ClosingBrace.cs"
                            &&
                            item.GetProperty("originalSyntax").GetString()!.Contains(
                                "earlier = 42",
                                StringComparison.Ordinal
                            )
                    )
                ).IsTrue();
            }

            string auditReport = Path.Combine(
                Path.GetTempPath(),
                "hygiene-source-exception-audit-" + Guid.NewGuid().ToString("N")
            );

            try
            {
                ProcessResult audit = await ws.Run(
                    "--yolo-all",
                    "--attest-explicit-task",
                    "--report-dir",
                    auditReport,
                    "--output",
                    "json"
                );

                await Assert.That(audit.ExitCode).IsEqualTo(0);

                using JsonDocument inventory = JsonDocument.Parse(
                    await File.ReadAllTextAsync(Path.Combine(auditReport, "inventory.json"))
                );
                JsonElement obligations = inventory.RootElement.GetProperty("obligations");
                JsonElement[] varOccurrences = obligations.EnumerateArray()
                    .Where(
                        item => item.GetProperty("ruleId").GetString() == "modernization.var-style"
                            &&
                            item.GetProperty("sourcePath").GetString() == "src/VarStyle.cs"
                    )
                    .ToArray();

                await Assert.That(varOccurrences.Length).IsEqualTo(2);
                await Assert.That(
                    varOccurrences.Any(
                        item => item.GetProperty("subject").ToString().Contains(
                            "retained = 1",
                            StringComparison.Ordinal
                        )
                    )
                ).IsTrue();
                await Assert.That(
                    varOccurrences.Any(
                        item => item.GetProperty("subject").ToString().Contains(
                            "ordinary = 2",
                            StringComparison.Ordinal
                        )
                    )
                ).IsTrue();

                JsonElement[] exactOccurrences = obligations.EnumerateArray()
                    .Where(
                        item => item.GetProperty("ruleId").GetString() == "modernization.var-style"
                            &&
                            item.GetProperty("sourcePath").GetString() == "src/ExactStyle.cs"
                    )
                    .ToArray();

                await Assert.That(exactOccurrences.Length).IsEqualTo(2);
                await Assert.That(
                    exactOccurrences.Any(
                        item => item.GetProperty("subject").ToString().Contains(
                            "sourceExceptionReason",
                            StringComparison.Ordinal
                        )
                    )
                ).IsTrue();
                await Assert.That(
                    exactOccurrences.All(
                        item => item.GetProperty("subject").ToString().Contains(
                            "sourceExceptionReason",
                            StringComparison.Ordinal
                        )
                    )
                ).IsFalse();

                JsonElement closingObligation = obligations.EnumerateArray().Single(
                    item => item.GetProperty("ruleId").GetString() == "modernization.var-style"
                        &&
                        item.GetProperty("sourcePath").GetString() == "src/ClosingBrace.cs"
                );

                await Assert.That(
                    closingObligation.GetProperty("subject").ToString().Contains(
                        "earlier = 42",
                        StringComparison.Ordinal
                    )
                ).IsTrue();
                await Assert.That(
                    closingObligation.GetProperty("subject").ToString().Contains(
                        "sourceExceptionReason",
                        StringComparison.Ordinal
                    )
                ).IsFalse();
                await Assert.That(
                    inventory.RootElement.GetProperty("findings").EnumerateArray().Any(
                        finding =>
                            finding.GetProperty("ruleId").GetString() == "modernization.source-exception"
                            &&
                                finding.GetProperty("finding").GetProperty("path").GetString() == "src/ClosingBrace.cs"
                    )
                ).IsTrue();
            }
            finally
            {
                CliTestFiles.DeleteTree(auditReport);
            }

            string[] invalidSources =
            [
                "#pragma warning disable IDE0090\nclass Native { object Value = new object(); }\n#pragma warning restore IDE0090\n",
                "#pragma warning disable IDE0090, IDE0034 // This exception must name only one focused diagnostic.\nclass Native { object Value = new object(); }\n#pragma warning restore IDE0090, IDE0034\n",
                "#pragma warning disable IDE0090 // This explicit construction is required by the serializer contract.\nclass Native { object Value = new object(); }\n",
                "#pragma warning disable IDE0090 // This explicit construction is required by the serializer contract.\n" + string.Join(
                    "\n",
                    Enumerable.Repeat("// bounded context", 13)
                ) + "\n#pragma warning restore IDE0090\n"
            ];

            foreach (string invalid in invalidSources)
            {
                await File.WriteAllTextAsync(sourcePath, invalid);

                ProcessResult check = await ws.Run("check", "--output", "json");

                if (check.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        $"Invalid-suppression check failed for fixture '{invalid}': {check.StandardError}"
                    );
                }

                using JsonDocument json = JsonDocument.Parse(check.StandardOutput);

                await Assert.That(
                    json.RootElement.GetProperty("findings").EnumerateArray().Any(
                        finding =>
                            finding.GetProperty("ruleId").GetString() == "modernization.source-exception"
                    )
                ).IsTrue();
            }

            const string stale = "#pragma warning disable IDE0090 // This explicit construction is required by the serializer contract.\nclass Native { object Value = new(); }\n#pragma warning restore IDE0090\n";

            await File.WriteAllTextAsync(sourcePath, stale);

            ProcessResult staleCheck = await ws.Run("check", "--output", "json");

            if (staleCheck.ExitCode != 0)
            {
                throw new InvalidOperationException($"Stale-suppression check failed: {staleCheck.StandardError}");
            }

            using JsonDocument staleJson = JsonDocument.Parse(staleCheck.StandardOutput);

            await Assert.That(
                staleJson.RootElement.GetProperty("findings").EnumerateArray().Any(
                    finding =>
                        finding.GetProperty("ruleId").GetString() == "modernization.source-exception"
                        &&
                            finding.GetProperty("message").GetString()!.Contains(
                                "Ineffective or stale",
                                StringComparison.Ordinal
                            )
                )
            ).IsTrue();

            await File.WriteAllTextAsync(
                varStylePath,
                hygieneSemantic.Replace("var retained = 1;", "int retained = 1;", StringComparison.Ordinal)
            );

            ProcessResult staleSemantic = await ws.Run("check", "--output", "json");

            if (staleSemantic.ExitCode != 0)
            {
                throw new InvalidOperationException($"Stale-retention check failed: {staleSemantic.StandardError}");
            }

            using JsonDocument staleSemanticJson = JsonDocument.Parse(staleSemantic.StandardOutput);

            await Assert.That(
                staleSemanticJson.RootElement.GetProperty("findings").EnumerateArray().Any(
                    finding =>
                        finding.GetProperty("ruleId").GetString() == "modernization.source-exception"
                        &&
                            finding.GetProperty("message").GetString()!.Contains(
                                "Stale modernization retention",
                                StringComparison.Ordinal
                            )
                )
            ).IsTrue();
        }
        finally
        {
            CliTestFiles.DeleteTree(repo);
        }
    }

    [Test]
    public async Task ExhaustiveAuditRequiresAttestationResumesJudgmentsAndPreservesNormalState()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-yolo-cli-" + Guid.NewGuid().ToString("N"));
        using var ws = CliWorkspace.Adopt(repo);
        string report = Path.Combine(Path.GetTempPath(), "hygiene-yolo-report-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(repo, "src"));

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repo, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );

            string sourcePath = Path.Combine(repo, "src", "Fixture.cs");

            await File.WriteAllTextAsync(
                sourcePath,
                "/// <summary>Returns a stable value for callers.</summary>\n// Explain the public value contract.\npublic class Fixture { public int ReadValue() => 1; }\n"
            );
            Directory.CreateDirectory(Path.Combine(repo, ".hygiene"));
            await File.WriteAllTextAsync(
                Path.Combine(repo, ".hygiene", "profile.json"),
                "{\"schemaVersion\":1,\"profile\":\"dotnet-11\",\"version\":3}"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repo, ".hygiene", "config.json"),
                "{\"schemaVersion\":1,\"disabledRules\":[\"docs.summary.language.german.review\",\"docs.text.sentence\"]}"
            );
            await ws.PrepareAcceptedBaselineAsync();
            await File.AppendAllTextAsync(sourcePath, "\npublic sealed class UndocumentedApi{public int Value=>3;}\n");
            ws.Commit("accepted audit fixture baseline");
            await File.AppendAllTextAsync(sourcePath, "\n");
            ws.Git.Modify("src/Fixture.cs");

            ProcessResult normalCheck = await ws.Run("check", "--output", "json");
            using JsonDocument normalJson = JsonDocument.Parse(normalCheck.StandardOutput);
            string ignoredHandle = normalJson.RootElement.GetProperty("findings").EnumerateArray()
                .Single(
                    finding => finding.GetProperty("ruleId").GetString() == "docs.summary.required" &&
                        finding.GetProperty("path").GetString() == "src/Fixture.cs" &&
                        finding.GetProperty("symbol").GetString() == "UndocumentedApi"
                )
                .GetProperty(
                    "handle"
                ).GetString()!;
            ProcessResult ignore = await ws.Run("ignore", ignoredHandle, "--reason", "Explicit audit fixture ignore.");

            await Assert.That(ignore.ExitCode).IsEqualTo(0);
            Directory.CreateDirectory(Path.Combine(repo, ".hygiene", ".state"));

            string latestPath = Path.Combine(repo, ".hygiene", ".state", "latest-run.json");
            string reviewsPath = Path.Combine(repo, ".hygiene", ".state", "gate-reviews.json");

            await File.WriteAllTextAsync(latestPath, "latest sentinel");
            await File.WriteAllTextAsync(reviewsPath, "accepted-observation sentinel");

            string[] protectedPaths = [
                sourcePath,
                Path.Combine(repo, "src", "Fixture.csproj"),
                Path.Combine(repo, ".hygiene", "profile.json"),
                Path.Combine(repo, ".hygiene", "config.json"),
                Path.Combine(repo, ".hygiene", "decisions.json"),
                Path.Combine(repo, ".hygiene", ".state", "baseline-approval.json"),
                latestPath,
                reviewsPath,
                Path.Combine(repo, ".hygiene", "profile", "Hygiene.props"),
                Path.Combine(repo, ".editorconfig"),
                Path.Combine(repo, "Directory.Build.props"),
                Path.Combine(repo, ".git", "index")
            ];
            string[] before = await Task.WhenAll(
                protectedPaths.Select(
                    async path => Convert.ToHexString(
                        System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(path))
                    )
                )
            );

            ProcessResult prompt = await ws.Run("--yolo-all", "--output", "json");

            await Assert.That(prompt.ExitCode).IsEqualTo(3);

            using JsonDocument promptJson = JsonDocument.Parse(prompt.StandardOutput);

            await Assert.That(promptJson.RootElement.GetProperty("status").GetString()).IsEqualTo(
                "authorization-required"
            );
            await Assert.That(promptJson.RootElement.GetProperty("scanStarted").GetBoolean()).IsFalse();
            await Assert.That(Directory.Exists(report)).IsFalse();

            ProcessResult denied = await ws.Run(
                "--yolo-all",
                "--deny-explicit-task",
                "--report-dir",
                report,
                "--output",
                "json"
            );

            await Assert.That(denied.ExitCode).IsEqualTo(3);
            await Assert.That(Directory.Exists(report)).IsFalse();

            string occupied = Path.Combine(repo, "occupied-audit-dir");

            Directory.CreateDirectory(occupied);

            string unrelated = Path.Combine(occupied, "keep.txt");

            await File.WriteAllTextAsync(unrelated, "unrelated output sentinel");

            ProcessResult collision = await ws.Run("--yolo-all", "--attest-explicit-task", "--report-dir", occupied);

            await Assert.That(collision.ExitCode).IsEqualTo(3);
            await Assert.That(await File.ReadAllTextAsync(unrelated)).IsEqualTo("unrelated output sentinel");

            ProcessResult start = await ws.Run(
                "--yolo-all",
                "--attest-explicit-task",
                "--report-dir",
                report,
                "--output",
                "json"
            );

            await Assert.That(start.ExitCode).IsEqualTo(0);

            using JsonDocument startJson = JsonDocument.Parse(start.StandardOutput);

            await Assert.That(startJson.RootElement.GetProperty("status").GetString()).IsEqualTo("collecting");

            ProcessResult firstWork = await ws.Run("audit", "next", "--run", report);

            await Assert.That(firstWork.ExitCode).IsEqualTo(0);

            using JsonDocument firstJson = JsonDocument.Parse(firstWork.StandardOutput);
            JsonElement firstItems = firstJson.RootElement.GetProperty("items");

            await Assert.That(firstItems.GetArrayLength()).IsGreaterThan(1);

            string auditId = startJson.RootElement.GetProperty("auditDirectory").GetString() is not null
                ? JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(report, "manifest.json"))).RootElement.GetProperty(
                    "auditId"
                ).GetString()!
                : throw new InvalidOperationException("Audit ID was absent.");
            JsonElement firstItem = firstItems[0];
            string firstObligation = firstItem.GetProperty("obligationId").GetString()!;
            string judgmentsPath = Path.Combine(repo, "judgments.json");
            object[] invalidSubmissions = [
                new { auditId, judgments = new[] {
                    new { obligationId = firstObligation, outcome = "problem", rationale = (string?)null }
                } },
                new { auditId, judgments = new[] {
                    new { obligationId = "unknown/rule-item", outcome = "acceptable", rationale = (string?)null }
                } },
                new { auditId = "A-OTHER-RUN", judgments = new[] {
                    new { obligationId = firstObligation, outcome = "acceptable", rationale = (string?)null }
                } },
                new { auditId, judgments = new[] {
                    new { obligationId = firstObligation, outcome = "acceptable", rationale = (string?)null },
                    new { obligationId = firstObligation, outcome = "uncertain", rationale = (string?)"duplicate" }
                } }
            ];

            foreach (object invalidSubmission in invalidSubmissions)
            {
                await File.WriteAllTextAsync(judgmentsPath, JsonSerializer.Serialize(invalidSubmission));

                ProcessResult rejected = await ws.Run("audit", "record", "--run", report, "--file", judgmentsPath);

                await Assert.That(rejected.ExitCode).IsEqualTo(3);
            }

            await File.WriteAllTextAsync(judgmentsPath, "{");

            ProcessResult malformed = await ws.Run("audit", "record", "--run", report, "--file", judgmentsPath);

            await Assert.That(malformed.ExitCode).IsEqualTo(3);

            ProcessResult stillPending = await ws.Run("audit", "next", "--run", report);

            using (JsonDocument pendingJson = JsonDocument.Parse(stillPending.StandardOutput))
            {
                await Assert.That(
                    pendingJson.RootElement.GetProperty("items")[0].GetProperty("obligationId").GetString()
                ).IsEqualTo(
                    firstObligation
                );
            }

            var firstJudgments = new
            {
                auditId,
                judgments = new[] {
                    new { obligationId = firstObligation, outcome = "acceptable", rationale = (string?)null }
                }
            };

            await File.WriteAllTextAsync(judgmentsPath, JsonSerializer.Serialize(firstJudgments));

            ProcessResult recordOne = await ws.Run("audit", "record", "--run", report, "--file", judgmentsPath);

            await Assert.That(recordOne.ExitCode).IsEqualTo(0);

            ProcessResult resumed = await ws.Run("audit", "next", "--run", report);
            using JsonDocument resumedJson = JsonDocument.Parse(resumed.StandardOutput);

            await Assert.That(resumedJson.RootElement.GetProperty("remaining").GetInt32()).IsGreaterThan(0);
            await Assert.That(resumedJson.RootElement.GetProperty("items").GetArrayLength()).IsLessThanOrEqualTo(20);
            await Assert.That(
                resumedJson.RootElement.GetProperty("items").EnumerateArray().Any(
                    item => item.GetProperty("obligationId").GetString() == firstObligation
                )
            ).IsFalse();

            ProcessResult partialFinish = await ws.Run("audit", "finish", "--run", report, "--output", "json");

            await Assert.That(partialFinish.ExitCode).IsEqualTo(5);

            using JsonDocument partialFinishJson = JsonDocument.Parse(partialFinish.StandardOutput);

            await Assert.That(partialFinishJson.RootElement.GetProperty("status").GetString()).IsEqualTo("incomplete");

            using (JsonDocument partialReport = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(report, "report.json"))
            ))
            {
                await Assert.That(
                    partialReport.RootElement.GetProperty("coverage").GetProperty("unassessed").GetInt32()
                ).IsGreaterThan(
                    0
                );
            }

            var remaining = resumedJson.RootElement.GetProperty("items").EnumerateArray().Select(
                (item, index) => new
                {
                    obligationId = item.GetProperty("obligationId").GetString(),
                    outcome = index % 2 == 0 ? "problem" : "uncertain",
                    rationale = index % 2 == 0
                        ? "Fixture evidence indicates a concrete issue."
                        : "The available context does not establish this contract."
                }
            ).ToArray();

            await File.WriteAllTextAsync(
                judgmentsPath,
                JsonSerializer.Serialize(
                    new
                    {
                        auditId,
                        judgments = remaining
                    }
                )
            );

            ProcessResult recordRest = await ws.Run("audit", "record", "--run", report, "--file", judgmentsPath);

            await Assert.That(recordRest.ExitCode).IsEqualTo(0);

            ProcessResult finish = await ws.Run("audit", "finish", "--run", report, "--output", "json");

            await Assert.That(finish.ExitCode).IsEqualTo(0);

            using JsonDocument finishJson = JsonDocument.Parse(finish.StandardOutput);

            await Assert.That(finishJson.RootElement.GetProperty("status").GetString()).IsEqualTo("report-complete");

            using JsonDocument reportJson = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(report, "report.json"))
            );

            await Assert.That(reportJson.RootElement.GetProperty("schemaVersion").GetInt32()).IsEqualTo(2);

            JsonElement coverage = reportJson.RootElement.GetProperty("coverage");

            await Assert.That(coverage.GetProperty("eligible").GetInt32()).IsEqualTo(
                coverage.GetProperty("assessed").GetInt32()
            );
            await Assert.That(coverage.GetProperty("problem").GetInt32() + coverage.GetProperty("uncertain").GetInt32()).IsGreaterThan(
                0
            );
            await Assert.That(reportJson.RootElement.GetProperty("source").GetProperty("dirtyAtStart").GetString()).IsEqualTo(
                "dirty"
            );
            await Assert.That(
                reportJson.RootElement.GetProperty("findings").EnumerateArray().Any(
                    finding => finding.GetProperty("wasIgnored").GetBoolean() &&
                        finding.GetProperty("finding").GetProperty("ruleId").GetString() == "docs.summary.required"
                )
            ).IsTrue();
            await Assert.That(reportJson.RootElement.TryGetProperty("rewriteProposals", out _)).IsFalse();

            JsonElement reportRules = reportJson.RootElement.GetProperty("rules");
            int ruleFindingTotal = reportRules.EnumerateArray().Where(
                rule => rule.GetProperty("evaluationKind").GetString() == "deterministic-evaluation"
            ).Sum(
                rule => rule.GetProperty("deterministicFindings").GetInt32()
            );

            await Assert.That(ruleFindingTotal).IsEqualTo(coverage.GetProperty("deterministicFindings").GetInt32());

            JsonElement disabled = reportRules.EnumerateArray().Single(
                rule => rule.GetProperty("id").GetString() == "docs.summary.language.german.review"
            );

            await Assert.That(disabled.GetProperty("enabled").GetBoolean()).IsFalse();
            await Assert.That(disabled.GetProperty("evaluationKind").GetString()).IsEqualTo("disabled");
            await Assert.That(disabled.GetProperty("approximateApplicableCount").ValueKind).IsEqualTo(
                JsonValueKind.Null
            );

            JsonElement disabledDeterministic = reportRules.EnumerateArray().Single(
                rule => rule.GetProperty("id").GetString() == "docs.text.sentence"
            );

            await Assert.That(disabledDeterministic.GetProperty("enabled").GetBoolean()).IsFalse();
            await Assert.That(disabledDeterministic.GetProperty("evaluationKind").GetString()).IsEqualTo("disabled");
            await Assert.That(disabledDeterministic.GetProperty("deterministicFindings").ValueKind).IsEqualTo(
                JsonValueKind.Null
            );
            await Assert.That(disabledDeterministic.GetProperty("approximateApplicableCount").ValueKind).IsEqualTo(
                JsonValueKind.Null
            );

            JsonElement zeroSemantic = reportRules.EnumerateArray().Single(
                rule => rule.GetProperty("id").GetString() == "behavior.resource.ownership"
            );

            await Assert.That(zeroSemantic.GetProperty("eligible").GetInt32()).IsEqualTo(0);
            await Assert.That(zeroSemantic.GetProperty("measuredEvaluations").GetInt32()).IsEqualTo(0);

            JsonElement mandatory = reportRules.EnumerateArray().Single(
                rule => rule.GetProperty("id").GetString() == "profile.dotnet.analysis.required"
            );

            await Assert.That(mandatory.GetProperty("participation").GetString()).IsEqualTo("mandatory");

            JsonElement deterministicFindingRule = reportRules.EnumerateArray().Single(
                rule => rule.GetProperty("id").GetString() == "docs.summary.required"
            );

            await Assert.That(deterministicFindingRule.GetProperty("deterministicFindings").GetInt32()).IsGreaterThan(0);
            await Assert.That(deterministicFindingRule.GetProperty("eligible").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(deterministicFindingRule.GetProperty("measuredEvaluations").ValueKind).IsEqualTo(
                JsonValueKind.Null
            );
            await Assert.That(deterministicFindingRule.GetProperty("approximateApplicableCount").GetInt32()).IsGreaterThan(
                0
            );

            JsonElement deterministicNoFindings = reportRules.EnumerateArray().Single(
                rule => rule.GetProperty("id").GetString() == "docs.xml.consistent"
            );

            await Assert.That(deterministicNoFindings.GetProperty("deterministicFindings").GetInt32()).IsEqualTo(0);
            await Assert.That(deterministicNoFindings.GetProperty("evaluationKind").GetString()).IsEqualTo(
                "deterministic-evaluation"
            );

            foreach (JsonElement ruleFact in reportRules.EnumerateArray().Where(
                rule => rule.GetProperty("evaluationKind").GetString() == "semantic-assessment"
            ))
            {
                int outcomeCount = ruleFact.GetProperty("acceptable").GetInt32() + ruleFact.GetProperty("problem").GetInt32() + ruleFact.GetProperty(
                    "uncertain"
                ).GetInt32() + ruleFact.GetProperty("unassessed").GetInt32();

                await Assert.That(ruleFact.GetProperty("eligible").GetInt32()).IsEqualTo(outcomeCount);
            }

            await Assert.That(await File.ReadAllTextAsync(Path.Combine(report, "report.md"))).Contains(
                "approximate population sizes"
            );
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(report, "report.md"))).Contains("Limitations");

            string firstStoredBatch = Directory.GetFiles(Path.Combine(report, "judgments"), "*.json").Order(
                StringComparer.Ordinal
            ).First();

            using (JsonDocument storedBatch = JsonDocument.Parse(await File.ReadAllTextAsync(firstStoredBatch)))
            {
                int removedCount = storedBatch.RootElement.GetProperty("judgments").GetArrayLength();

                File.Delete(firstStoredBatch);

                ProcessResult missingJudgment = await ws.Run("audit", "finish", "--run", report, "--output", "json");

                await Assert.That(missingJudgment.ExitCode).IsEqualTo(5);

                using JsonDocument missingReport = JsonDocument.Parse(
                    await File.ReadAllTextAsync(Path.Combine(report, "report.json"))
                );

                await Assert.That(missingReport.RootElement.GetProperty("status").GetString()).IsEqualTo("incomplete");
                await Assert.That(missingReport.RootElement.GetProperty("coverage").GetProperty("assessed").GetInt32()).IsEqualTo(
                    coverage.GetProperty("assessed").GetInt32() - removedCount
                );
            }

            string inventoryPath = Path.Combine(report, "inventory.json");

            await File.AppendAllTextAsync(inventoryPath, " ");

            ProcessResult corruptFinish = await ws.Run("audit", "finish", "--run", report, "--output", "json");

            await Assert.That(corruptFinish.ExitCode).IsEqualTo(3);

            string[] after = await Task.WhenAll(
                protectedPaths.Select(
                    async path => Convert.ToHexString(
                        System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(path))
                    )
                )
            );

            await Assert.That(string.Join(",", after)).IsEqualTo(string.Join(",", before));

            ProcessResult defaultStart = await ws.Run("--yolo-all", "--attest-explicit-task", "--output", "json");

            await Assert.That(defaultStart.ExitCode).IsEqualTo(0);

            using JsonDocument defaultStartJson = JsonDocument.Parse(defaultStart.StandardOutput);
            string defaultDirectory = defaultStartJson.RootElement.GetProperty("auditDirectory").GetString()!;

            await Assert.That(
                Path.GetFullPath(defaultDirectory).StartsWith(
                    Path.GetFullPath(Path.Combine(repo, ".hygiene", "audits")),
                    StringComparison.OrdinalIgnoreCase
                )
            ).IsTrue();
            await Assert.That(File.Exists(Path.Combine(defaultDirectory, "inventory.json"))).IsTrue();
        }
        finally
        {
            CliTestFiles.DeleteTree(repo);
            CliTestFiles.DeleteTree(report);
        }
    }

    [Test]
    public async Task ExhaustiveAuditStopsWithoutAcceptedBaselineAndLeavesDestinationAbsent()
    {
        string repo = Path.Combine(Path.GetTempPath(), "hygiene-yolo-prereq-" + Guid.NewGuid().ToString("N"));
        using var ws = CliWorkspace.Adopt(repo);
        string report = Path.Combine(Path.GetTempPath(), "hygiene-yolo-prereq-report-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(repo);

        try
        {
            ProcessResult result = await ws.Run(
                "--yolo-all",
                "--attest-explicit-task",
                "--report-dir",
                report,
                "--output",
                "json"
            );

            await Assert.That(result.ExitCode).IsEqualTo(3);

            using JsonDocument json = JsonDocument.Parse(result.StandardOutput);

            await Assert.That(json.RootElement.GetProperty("status").GetString()).IsEqualTo("prerequisite-required");
            await Assert.That(json.RootElement.GetProperty("scanStarted").GetBoolean()).IsFalse();
            await Assert.That(Directory.Exists(report)).IsFalse();
            await Assert.That(Directory.Exists(Path.Combine(repo, ".hygiene"))).IsFalse();
        }
        finally
        {
            CliTestFiles.DeleteTree(repo);
            CliTestFiles.DeleteTree(report);
        }
    }

    [Test]
    public async Task ExhaustiveAuditResumeUsesRecordedRepositoryIdentityAcrossRepositories()
    {
        string repoA = Path.Combine(Path.GetTempPath(), "hygiene-yolo-source-" + Guid.NewGuid().ToString("N"));
        string repoB = Path.Combine(Path.GetTempPath(), "hygiene-yolo-resume-" + Guid.NewGuid().ToString("N"));
        using var wsA = CliWorkspace.Adopt(repoA);
        using var wsB = CliWorkspace.Adopt(repoB);
        string report = Path.Combine(
            Path.GetTempPath(),
            "hygiene-yolo-cross-repo-report-" + Guid.NewGuid().ToString("N")
        );

        Directory.CreateDirectory(Path.Combine(repoA, "src"));
        Directory.CreateDirectory(repoB);

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(repoA, "src", "Fixture.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repoA, "src", "Fixture.cs"),
                "/// <summary>Provides a stable caller-facing fixture.</summary>\npublic sealed class Fixture { public int Value => 1; }\n"
            );
            Directory.CreateDirectory(Path.Combine(repoA, ".hygiene"));
            await File.WriteAllTextAsync(
                Path.Combine(repoA, ".hygiene", "profile.json"),
                "{\"schemaVersion\":1,\"profile\":\"dotnet-11\",\"version\":3}"
            );
            await File.WriteAllTextAsync(
                Path.Combine(repoA, ".hygiene", "config.json"),
                "{\"schemaVersion\":1,\"disabledRules\":[\"docs.summary.language.german.review\"]}"
            );
            await wsA.PrepareAcceptedBaselineAsync();
            wsA.Commit("cross repository audit fixture");

            ProcessResult start = await wsA.Run(
                "--yolo-all",
                "--attest-explicit-task",
                "--report-dir",
                report,
                "--output",
                "json"
            );

            await Assert.That(start.ExitCode).IsEqualTo(0);

            using (JsonDocument manifest = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(report, "manifest.json"))
            ))
            {
                await Assert.That(manifest.RootElement.GetProperty("sourceRoot").GetString()).IsEqualTo(
                    Path.GetFullPath(repoA).TrimEnd(Path.DirectorySeparatorChar)
                );
            }
            using (JsonDocument inventory = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(report, "inventory.json"))
            ))
            {
                await Assert.That(inventory.RootElement.GetProperty("sourceRoot").GetString()).IsEqualTo(
                    Path.GetFullPath(repoA).TrimEnd(Path.DirectorySeparatorChar)
                );
                await Assert.That(
                    inventory.RootElement.GetProperty("sources").EnumerateArray().All(
                        source => source.GetProperty("path").GetString() == "src/Fixture.cs"
                    )
                ).IsTrue();
            }

            ProcessResult next = await wsB.Run("audit", "next", "--run", report);

            await Assert.That(next.ExitCode).IsEqualTo(0);

            using JsonDocument nextJson = JsonDocument.Parse(next.StandardOutput);
            JsonElement item = nextJson.RootElement.GetProperty("items")[0];

            await Assert.That(item.GetProperty("sourcePath").GetString()).IsEqualTo("src/Fixture.cs");

            string judgmentPath = Path.Combine(repoB, "judgments.json");

            await File.WriteAllTextAsync(
                judgmentPath,
                JsonSerializer.Serialize(
                    new
                    {
                        auditId = nextJson.RootElement.GetProperty("auditId").GetString(),
                        judgments = new[] {
                            new { obligationId = item.GetProperty("obligationId").GetString(), outcome = "acceptable", rationale = (string?)null }
                        }
                    }
                )
            );

            ProcessResult record = await wsB.Run("audit", "record", "--run", report, "--file", judgmentPath);

            await Assert.That(record.ExitCode).IsEqualTo(0);

            ProcessResult finish = await wsB.Run("audit", "finish", "--run", report, "--output", "json");

            await Assert.That(finish.ExitCode).IsEqualTo(5);

            using (JsonDocument reportJson = JsonDocument.Parse(
                await File.ReadAllTextAsync(Path.Combine(report, "report.json"))
            ))
            {
                await Assert.That(reportJson.RootElement.GetProperty("source").GetProperty("root").GetString()).IsEqualTo(
                    Path.GetFullPath(repoA).TrimEnd(Path.DirectorySeparatorChar)
                );
                await Assert.That(reportJson.RootElement.GetProperty("source").GetProperty("root").GetString()).IsNotEqualTo(
                    Path.GetFullPath(repoB).TrimEnd(Path.DirectorySeparatorChar)
                );

                JsonElement deterministic = reportJson.RootElement.GetProperty("rules").EnumerateArray().Single(
                    rule => rule.GetProperty("id").GetString() == "docs.xml.consistent"
                );

                await Assert.That(deterministic.GetProperty("evaluationKind").GetString()).IsEqualTo(
                    "deterministic-evaluation"
                );
                await Assert.That(deterministic.GetProperty("deterministicFindings").GetInt32()).IsEqualTo(0);
                await Assert.That(deterministic.GetProperty("approximateApplicableCount").GetInt32()).IsEqualTo(1);
            }

            string markdown = await File.ReadAllTextAsync(Path.Combine(report, "report.md"));

            await Assert.That(markdown).Contains(
                $"Source repository: `{Path.GetFullPath(repoA).TrimEnd(Path.DirectorySeparatorChar)}`"
            );
            await Assert.That(markdown).DoesNotContain(Path.GetFullPath(repoB).TrimEnd(Path.DirectorySeparatorChar));

            string manifestPath = Path.Combine(report, "manifest.json");
            string validManifest = await File.ReadAllTextAsync(manifestPath);
            Dictionary<string, object?> malformedRoot = JsonSerializer.Deserialize<Dictionary<string, object?>>(
                validManifest
            )!;

            malformedRoot["sourceRoot"] = "relative/repository";
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(malformedRoot));

            ProcessResult malformedIdentity = await wsB.Run("audit", "finish", "--run", report, "--output", "json");

            await Assert.That(malformedIdentity.ExitCode).IsEqualTo(3);

            Dictionary<string, object?> incompatibleRoot = JsonSerializer.Deserialize<Dictionary<string, object?>>(
                validManifest
            )!;

            incompatibleRoot["sourceRoot"] = Path.GetFullPath(repoB).TrimEnd(Path.DirectorySeparatorChar);
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(incompatibleRoot));

            ProcessResult incompatibleIdentity = await wsB.Run("audit", "finish", "--run", report, "--output", "json");

            await Assert.That(incompatibleIdentity.ExitCode).IsEqualTo(3);
            await File.WriteAllTextAsync(manifestPath, validManifest);

            Dictionary<string, object?> missingRoot = JsonSerializer.Deserialize<Dictionary<string, object?>>(
                validManifest
            )!;

            missingRoot.Remove("sourceRoot");
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(missingRoot));

            ProcessResult missingIdentity = await wsB.Run("audit", "finish", "--run", report, "--output", "json");

            await Assert.That(missingIdentity.ExitCode).IsEqualTo(3);
        }
        finally
        {
            CliTestFiles.DeleteTree(repoA);
            CliTestFiles.DeleteTree(repoB);
            CliTestFiles.DeleteTree(report);
        }
    }

}
