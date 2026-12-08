[CmdletBinding()]
param([string] $Project, [string] $Class, [string] $Method, [string] $Category, [switch] $Help)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '../WorkbenchTests.psm1') -Force
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
# Hygiene is dormant (M0049 A3): it is outside the active release registry and the aggregate validation. This explicit development
# entrypoint names its own CLI and test projects; it has no registry entry, no build-flag mode and no alternate package path.
$definition = [pscustomobject]@{
    Key = 'hygiene'
    Project = 'src/DotNetAiCodeHygiene.Cli/DotNetAiCodeHygiene.Cli.csproj'
    TestProjects = @(
        'tests/DotNetAiCodeHygiene.Core.Tests/DotNetAiCodeHygiene.Core.Tests.csproj'
        'tests/DotNetAiCodeHygiene.Cli.Tests/DotNetAiCodeHygiene.Cli.Tests.csproj'
    )
}
if ($Help) { Write-WorkbenchValidationHelp -Root $root -Key 'hygiene' -Script 'eng/hygiene/validate.ps1' -Definition $definition; return }
Invoke-WorkbenchToolValidation -Root $root -Key 'hygiene' -Project $Project -Class $Class -Method $Method -Category $Category -Definition $definition
