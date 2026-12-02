using System.Text.Json;

namespace DotNetAiCodeHygiene.Cli.Tests;

/// <summary>
/// In-process CLI workflows on real temporary files with controlled external boundaries. Repository facts (HEAD, branch,
/// worktree and index state, references, related history, changed paths) are scripted by each test from its own
/// expectations; the SDK evaluation, formatter outcomes and dotnet invocations are controlled, and analyzers run on real
/// in-memory Roslyn projects. Real Git, SDK restore/build and Autoformat rewriting are verified by the Interop suites.
/// </summary>
[Category("Unit")]
public sealed partial class CliWorkflowUnitTests
{
    [Test]
    public async Task LocalToolScopeSearchesAncestorsAndNeverUsesCompetingPathInstall()
    {
        string root = Path.Combine(Path.GetTempPath(), "hygiene-tool-scope-" + Guid.NewGuid().ToString("N"));
        string nested = Path.Combine(root, "repo", "src");
        string cliHome = Path.Combine(root, "cli-home");
        string resolverEntry = Path.Combine(cliHome, ".dotnet", "toolResolverCache", "1", "dotnetaicodehygiene.tool");
        string assembly = Path.Combine(root, "packages", "DotNetAiCodeHygiene.Cli.dll");
        string dotnet = Path.Combine(root, "dotnet.exe");
        string competingShim = Path.Combine(root, "other-tools", "dotnet-hygiene.exe");

        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(Path.GetDirectoryName(resolverEntry)!);
        Directory.CreateDirectory(Path.GetDirectoryName(assembly)!);
        Directory.CreateDirectory(Path.GetDirectoryName(competingShim)!);

        string manifest = Path.Combine(root, "repo", ".config", "dotnet-tools.json");

        Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);

        await File.WriteAllTextAsync(
            manifest,
            "{\"version\":1,\"isRoot\":true,\"tools\":{\"dotnetaicodehygiene.tool\":{\"version\":\"0.12.0\",\"commands\":[\"dotnet-hygiene\"]}}}"
        );

        string nestedManifest = Path.Combine(nested, ".config", "dotnet-tools.json");

        Directory.CreateDirectory(Path.GetDirectoryName(nestedManifest)!);

        await File.WriteAllTextAsync(
            nestedManifest,
            "{\"version\":1,\"isRoot\":true,\"tools\":{\"DOTNETAICODEHYGIENE.TOOL\":{\"version\":\"0.12.0\",\"commands\":[\"dotnet-hygiene\"]}}}"
        );

        await File.WriteAllTextAsync(
            resolverEntry,
            "[{\"Version\":\"0.12.0\",\"PathToExecutable\":\"" + assembly.Replace("\\", "\\\\") + "\"}]"
        );

        try
        {
            ToolInstallationScope local = ToolInstallationScope.Resolve(
                nested,
                "DotNetAiCodeHygiene.Tool",
                "0.12.0",
                dotnet,
                assembly,
                cliHome
            );

            await Assert.That(local.ManifestPath).IsEqualTo(nestedManifest);
            await Assert.That(local.ToolPath).IsNull();

            ToolInstallationScope ancestor = ToolInstallationScope.Resolve(
                Path.Combine(root, "repo"),
                "DotNetAiCodeHygiene.Tool",
                "0.12.0",
                dotnet,
                assembly,
                cliHome
            );

            await Assert.That(ancestor.ManifestPath).IsEqualTo(manifest);

            ToolInstallationScope other = ToolInstallationScope.Resolve(
                nested,
                "DotNetAiCodeHygiene.Tool",
                "0.12.0",
                competingShim,
                assembly,
                cliHome
            );

            await Assert.That(other.ManifestPath).IsNull();
            await Assert.That(other.ToolPath).IsEqualTo(Path.GetDirectoryName(competingShim));
            await Assert.That(other.ShimPath).IsEqualTo(competingShim);

            ToolInstallationScope unproven = ToolInstallationScope.Resolve(
                nested,
                "DotNetAiCodeHygiene.Tool",
                "0.12.0",
                dotnet,
                assembly,
                Path.Combine(root, "other-cli-home")
            );

            await Assert.That(unproven.IsResolved).IsFalse();
        }
        finally
        {
            CliTestFiles.DeleteTree(root);
        }
    }

    [Test]
    public async Task AutonomousGateUsesCommittedBaseOrFailsClosedBeforeDirtyWorktreeFallback()
    {
        using var workspace = CliWorkspace.Create("hygiene-autonomous-git-gates");

        workspace.Write(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 1; }\n"
        );

        await workspace.PrepareAcceptedBaselineAsync();
        workspace.Commit("accepted baseline");
        // origin/main is the accepted baseline commit; the main branch later moves past it in the worktree.
        workspace.Git.Reference("origin/main", workspace.Git.Head).Related("origin/main");

        workspace.Edit(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 2; }\n"
        );

        ProcessResult ordinaryWorktree = await workspace.Run("--output", "json");

        await Assert.That(ordinaryWorktree.ExitCode).IsEqualTo(3);
        await Assert.That(ordinaryWorktree.StandardError).Contains("clean Git worktree and index");
        workspace.Commit("main worktree fixture edit");

        string mainCommit = workspace.Git.Head;

        workspace.Git.Reference("origin/main", mainCommit).Related("origin/main");

        // A committed feature change on its own branch, measured against origin/main.
        workspace.Git.OnBranch("feature/committed");

        workspace.Write(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 3; }\n"
        );

        workspace.Commit("committed feature change");

        workspace.Write(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 4; }\n"
        );

        workspace.Commit("clean committed feature source");
        workspace.Git.ChangedSince("origin/main", "src/Fixture.cs");

        ProcessResult committedFeature = await workspace.Run("--output", "json");

        using (JsonDocument report = JsonDocument.Parse(committedFeature.StandardOutput))
        {
            await Assert.That(report.RootElement.GetProperty("gate").GetString()).IsEqualTo("base:origin/main");
        }

        // Without any remote reference or local main, the committed feature change has no trusted base: fail closed.
        workspace.Git.Reference("origin/main", "").Reference("refs/remotes/origin/main", "").Related("origin/main");
        workspace.Git.Reference("main", "");

        ProcessResult combinedUnknownBase = await workspace.Run("--output", "json");

        using (JsonDocument report = JsonDocument.Parse(combinedUnknownBase.StandardOutput))
        {
            await Assert.That(report.RootElement.GetProperty("status").GetString()).IsEqualTo("incomplete");
            await Assert.That(report.RootElement.GetProperty("gate").ValueKind).IsEqualTo(JsonValueKind.Null);

            await Assert.That(report.RootElement.GetProperty("action").GetString()).Contains(
                "worktree-only inspection is unsafe"
            );
        }

        // origin/main and origin/master both resolve: the remote default is ambiguous, so the gate still fails closed.
        workspace.Git.Reference("origin/main", workspace.Git.Head).Related("origin/main").Reference(
            "origin/master",
            workspace.Git.Head
        ).Related(
            "origin/master"
        );

        ProcessResult ambiguousBase = await workspace.Run("--output", "json");

        using (JsonDocument report = JsonDocument.Parse(ambiguousBase.StandardOutput))
        {
            await Assert.That(report.RootElement.GetProperty("status").GetString()).IsEqualTo("incomplete");
            await Assert.That(report.RootElement.GetProperty("gate").ValueKind).IsEqualTo(JsonValueKind.Null);
        }
    }

    [Test]
    public async Task AutonomousGateTreatsDivergedMasterAsFeatureWhenOriginMainIsConfiguredDefault()
    {
        using var workspace = CliWorkspace.Create("hygiene-master-vs-origin-main");

        workspace.Write(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 1; }\n"
        );

        await workspace.PrepareAcceptedBaselineAsync();
        workspace.Commit("accepted baseline");

        string defaultCommit = workspace.Git.Head;

        workspace.Git.Reference("origin/main", defaultCommit).Related("origin/main").RemoteHeadIs("origin/main");
        workspace.Git.OnBranch("master");

        workspace.Write(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 2; }\n"
        );

        workspace.Write("src/CommittedFeature.cs", "public class CommittedFeature { }\n");
        workspace.Commit("committed master feature change");
        workspace.Git.ChangedSince("origin/main", "src/Fixture.cs", "src/CommittedFeature.cs");

        ProcessResult cleanWorktree = await workspace.Run("--output", "json");

        using (JsonDocument report = JsonDocument.Parse(cleanWorktree.StandardOutput))
        {
            await Assert.That(report.RootElement.GetProperty("gate").GetString()).IsEqualTo("base:origin/main");
        }

        using (JsonDocument snapshot = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(workspace.Root, ".hygiene", ".state", "latest-run.json"))
        ))
        {
            await Assert.That(
                snapshot.RootElement.GetProperty("targetPaths").EnumerateArray().Any(
                    item => item.GetString() == "src/CommittedFeature.cs"
                )
            ).IsTrue();
        }

        workspace.Edit(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 3; }\n"
        );

        ProcessResult dirtyWorktree = await workspace.Run("--output", "json");

        await Assert.That(dirtyWorktree.ExitCode).IsEqualTo(3);
        await Assert.That(dirtyWorktree.StandardError).Contains("clean Git worktree and index");

        using (JsonDocument snapshot = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(workspace.Root, ".hygiene", ".state", "latest-run.json"))
        ))
        {
            await Assert.That(
                snapshot.RootElement.GetProperty("targetPaths").EnumerateArray().Any(
                    item => item.GetString() == "src/CommittedFeature.cs"
                )
            ).IsTrue();
        }
    }

    [Test]
    public async Task BaselineApprovalBindsReportAndSnapshotWithoutFreezingOrdinarySources()
    {
        using var workspace = CliWorkspace.Create("hygiene-baseline-approval");

        workspace.Write(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 1; }\n"
        );

        workspace.Commit("profile input checkpoint");

        ProcessResult prepared = await workspace.Run("bootstrap", "--output", "json");

        workspace.Commit("first profile bootstrap");

        using JsonDocument firstReport = JsonDocument.Parse(prepared.StandardOutput);
        string staleHash = firstReport.RootElement.GetProperty("reportSha256").GetString()!;

        workspace.Write(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 2; }\n"
        );

        workspace.Commit("source change for stale report");

        ProcessResult staleAccept = await workspace.Run(
            "baseline",
            "accept",
            "--approver",
            "fixture approver",
            "--report-sha256",
            staleHash
        );

        await Assert.That(staleAccept.ExitCode).IsEqualTo(3);
        await Assert.That(staleAccept.StandardError).Contains("stale");

        ProcessResult refreshed = await workspace.Run("bootstrap", "--output", "json");

        workspace.Commit("refreshed source report");

        using JsonDocument refreshedReport = JsonDocument.Parse(refreshed.StandardOutput);
        string currentHash = refreshedReport.RootElement.GetProperty("reportSha256").GetString()!;

        await File.AppendAllTextAsync(
            Path.Combine(workspace.Root, ".editorconfig"),
            "\n# pending configuration change\n"
        );

        workspace.Commit("configuration change for stale approval");

        ProcessResult staleConfiguration = await workspace.Run(
            "baseline",
            "accept",
            "--approver",
            "fixture approver",
            "--report-sha256",
            currentHash
        );

        await Assert.That(staleConfiguration.ExitCode).IsEqualTo(3);
        refreshed = await workspace.Run("bootstrap", "--output", "json");
        workspace.Commit("refreshed configuration report");

        using JsonDocument reportChanged = JsonDocument.Parse(refreshed.StandardOutput);

        currentHash = reportChanged.RootElement.GetProperty("reportSha256").GetString()!;

        string reportPath = Path.Combine(
            workspace.Root,
            reportChanged.RootElement.GetProperty("reportPath").GetString()!.Replace('/', Path.DirectorySeparatorChar)
        );

        await File.AppendAllTextAsync(reportPath, " ");
        workspace.Commit("tampered report fixture");

        ProcessResult changedReport = await workspace.Run(
            "baseline",
            "accept",
            "--approver",
            "fixture approver",
            "--report-sha256",
            currentHash
        );

        await Assert.That(changedReport.ExitCode).IsEqualTo(3);
        refreshed = await workspace.Run("bootstrap", "--output", "json");
        workspace.Commit("regenerated report fixture");

        using JsonDocument reportMissing = JsonDocument.Parse(refreshed.StandardOutput);

        currentHash = reportMissing.RootElement.GetProperty("reportSha256").GetString()!;

        reportPath = Path.Combine(
            workspace.Root,
            reportMissing.RootElement.GetProperty("reportPath").GetString()!.Replace('/', Path.DirectorySeparatorChar)
        );

        File.Delete(reportPath);
        workspace.Commit("missing report fixture");

        ProcessResult missingReport = await workspace.Run(
            "baseline",
            "accept",
            "--approver",
            "fixture approver",
            "--report-sha256",
            currentHash
        );

        await Assert.That(missingReport.ExitCode).IsEqualTo(3);
        refreshed = await workspace.Run("bootstrap", "--output", "json");
        workspace.Commit("final report fixture");

        using JsonDocument currentReport = JsonDocument.Parse(refreshed.StandardOutput);

        currentHash = currentReport.RootElement.GetProperty("reportSha256").GetString()!;

        ProcessResult accepted = await workspace.Run(
            "baseline",
            "accept",
            "--approver",
            "fixture approver",
            "--report-sha256",
            currentHash,
            "--output",
            "json"
        );

        await Assert.That(accepted.ExitCode).IsEqualTo(0);
        workspace.Commit("accepted profile checkpoint");

        workspace.Write(
            "src/Fixture.cs",
            "/// <summary>A useful fixture.</summary>\npublic class Fixture { public int Value => 3; }\n"
        );

        workspace.Commit("ordinary source update");

        ProcessResult ordinaryEdit = await workspace.Run("--output", "json");

        using (JsonDocument ordinaryReport = JsonDocument.Parse(ordinaryEdit.StandardOutput))
        {
            await Assert.That(ordinaryReport.RootElement.GetProperty("lifecycle").GetString()).IsEqualTo("gate");
        }

        await File.AppendAllTextAsync(
            Path.Combine(workspace.Root, ".editorconfig"),
            "\n# material pending policy edit\n"
        );

        workspace.Commit("material profile update");

        ProcessResult policyEdit = await workspace.Run("--output", "json");

        using (JsonDocument policyReport = JsonDocument.Parse(policyEdit.StandardOutput))
        {
            await Assert.That(policyReport.RootElement.GetProperty("status").GetString()).IsEqualTo("approval-required");
            await Assert.That(policyReport.RootElement.GetProperty("lifecycle").GetString()).IsEqualTo("profile-update");
        }
    }

    [Test]
    public async Task BaselineVersionContractChangesWhenToolOrRuleVersionChanges()
    {
        (string RuleId, int Version)[] rules = [("format.csharp.roslyn", 1), ("docs.summary.quality.review", 7)];
        string current = HygieneCommandLine.VersionContractSha256("0.12.0", rules);
        string changedTool = HygieneCommandLine.VersionContractSha256("0.10.1", rules);

        string changedRule = HygieneCommandLine.VersionContractSha256(
            "0.12.0",
            [("format.csharp.roslyn", 2), ("docs.summary.quality.review", 7)]
        );

        await Assert.That(changedTool).IsNotEqualTo(current);
        await Assert.That(changedRule).IsNotEqualTo(current);
    }

    [Test]
    public async Task ProfileMarkerWithoutAcceptedBaselineCannotAuthorizeNormalGate()
    {
        using var workspace = CliWorkspace.Create("hygiene-marker-only");

        workspace.Write("src/Fixture.cs", "public class Fixture { }\n");
        workspace.Commit("profile input checkpoint");

        ProcessResult manualBootstrap = await workspace.Run("bootstrap", "--output", "json");

        await Assert.That(manualBootstrap.ExitCode).IsEqualTo(0);
        workspace.Commit("profile output checkpoint");
        File.Delete(Path.Combine(workspace.Root, ".hygiene", ".state", "baseline-approval.json"));
        workspace.Commit("remove profile approval fixture");

        ProcessResult markerOnly = await workspace.Run("--output", "json");
        using JsonDocument report = JsonDocument.Parse(markerOnly.StandardOutput);

        await Assert.That(report.RootElement.GetProperty("status").GetString()).IsEqualTo("incomplete");
        await Assert.That(report.RootElement.GetProperty("lifecycle").GetString()).IsEqualTo("baseline");

        await Assert.That(report.RootElement.GetProperty("action").GetString()).Contains(
            "without a valid accepted baseline record"
        );
    }
}
