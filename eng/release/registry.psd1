# Declarative release registry for the workbench.
#
# Each entry names only where a distributable tool lives and which focused entrypoints qualify it.
# Package ID, package version, and tool command are NOT duplicated here: they are evaluated from the
# project's MSBuild metadata and verified against the .nupkg contents by eng/release/ReleaseCommon.psm1.
# Adding a tool means adding one entry here, its qualification script, and PackAsTool in its project.
# Release preparation refuses to continue when a packable CLI is unregistered or registered twice.
@{
    SchemaVersion = 1

    Tools = @(
        @{
            Key = 'autoformat'
            Project = 'src/DotNetAiWorkbench.Autoformat.Cli/DotNetAiWorkbench.Autoformat.Cli.csproj'
            TestProjects = @('tests/DotNetAiWorkbench.Autoformat.Tests/DotNetAiWorkbench.Autoformat.Tests.csproj')
            Qualification = 'eng/release/qualify-autoformat.ps1'
        }
        @{
            Key = 'hygiene'
            Project = 'src/DotNetAiCodeHygiene.Cli/DotNetAiCodeHygiene.Cli.csproj'
            TestProjects = @(
                'tests/DotNetAiCodeHygiene.Core.Tests/DotNetAiCodeHygiene.Core.Tests.csproj'
                'tests/DotNetAiCodeHygiene.Cli.Tests/DotNetAiCodeHygiene.Cli.Tests.csproj'
            )
            Qualification = 'eng/release/qualify-hygiene.ps1'
        }
        @{
            Key = 'agenttrace'
            Project = 'src/DotNetAiWorkbench.AgentTrace.Cli/DotNetAiWorkbench.AgentTrace.Cli.csproj'
            TestProjects = @('tests/DotNetAiWorkbench.AgentTrace.Tests/DotNetAiWorkbench.AgentTrace.Tests.csproj')
            Qualification = 'eng/release/qualify-agenttrace.ps1'
        }
    )

    # Shared source (AgentSkills) is compiled into every tool; its own focused suite is part of every candidate.
    SharedTestProjects = @('tests/DotNetAiWorkbench.AgentSkills.Tests/DotNetAiWorkbench.AgentSkills.Tests.csproj')
}
