# Installed-package qualification helpers (M0035). Every installed-consumer check runs against an isolated
# disposable feed, tool path and NuGet cache containing only the candidate under test, and invokes the exact
# installed shim. No machine-global tool is installed or mutated.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'ReleaseCommon.psm1')

function New-QualificationWorkspace {
    <# Creates a disposable workspace under the system temp directory whose name carries the qualification prefix. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Name)
    $root = Join-Path ([IO.Path]::GetTempPath()) ("workbench-m0035-$Name-" + [guid]::NewGuid().ToString('N'))
    $workspace = [pscustomobject]@{
        Root = $root
        Feed = Join-Path $root 'feed'
        Tools = Join-Path $root 'tools'
        Cache = Join-Path $root 'nuget-cache'
        Home = Join-Path $root 'dotnet-home'
        NuGetConfig = Join-Path $root 'NuGet.config'
    }
    New-Item -ItemType Directory -Force -Path $workspace.Feed, $workspace.Tools, $workspace.Cache, $workspace.Home | Out-Null
    $workspace
}

function Remove-QualificationWorkspace {
    <# Deletes only a workspace this module created: it must be under the temp directory and carry the qualification prefix. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)] $Workspace)
    $resolvedTemp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)
    $resolved = [IO.Path]::GetFullPath($Workspace.Root)
    $leaf = Split-Path -Leaf $resolved
    if (-not $resolved.StartsWith($resolvedTemp + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or $leaf -notlike 'workbench-m0035-*') {
        throw "Refusing to delete '$resolved': it is not a qualification workspace."
    }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}

function Set-QualificationFeed {
    <#
    Copies exactly one candidate package into the isolated feed and writes a NuGet configuration in which the
    candidate's package ID resolves only from that feed. Dependencies resolve from the configured trusted official source.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] $Workspace,
        [Parameter(Mandatory)][string] $PackagePath,
        [Parameter(Mandatory)][string] $PackageId
    )
    Copy-Item -LiteralPath $PackagePath -Destination $Workspace.Feed
    if ((Get-FileSha256Hex -Path (Join-Path $Workspace.Feed (Split-Path -Leaf $PackagePath))) -cne (Get-FileSha256Hex -Path $PackagePath)) {
        throw 'The isolated feed does not hold the exact candidate bytes.'
    }
    $content = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="CandidateFeed" value="$($Workspace.Feed)" />
    <add key="NuGetOfficial" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="CandidateFeed"><package pattern="$PackageId" /></packageSource>
    <packageSource key="NuGetOfficial"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@
    [IO.File]::WriteAllText($Workspace.NuGetConfig, $content, [Text.UTF8Encoding]::new($false))
}

function Install-CandidateTool {
    <#
    Installs the exact candidate version into the isolated tool path and verifies the installed identity with
    dotnet tool list. Returns the path of the installed shim (the actual command an operator would run).
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] $Workspace,
        [Parameter(Mandatory)][string] $PackageId,
        [Parameter(Mandatory)][string] $Version,
        [Parameter(Mandatory)][string] $Command
    )
    $previousCache = $env:NUGET_PACKAGES
    $previousHome = $env:DOTNET_CLI_HOME
    $previousAddGlobalToolsToPath = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
    try {
        # A fresh CLI home triggers SDK first-run initialization. Suppress persistent user PATH writes.
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
        $env:NUGET_PACKAGES = $Workspace.Cache
        $env:DOTNET_CLI_HOME = $Workspace.Home
        $install = Invoke-ReleaseProcess -FilePath 'dotnet' -Arguments @('tool', 'install', $PackageId, '--tool-path', $Workspace.Tools, '--configfile', $Workspace.NuGetConfig, '--version', $Version, '--verbosity', 'quiet')
        if ($install.ExitCode -ne 0) { throw "Exact candidate install of $PackageId $Version failed with exit code $($install.ExitCode)." }
        $list = Invoke-ReleaseCommand -Description 'Installed tool listing' -FilePath 'dotnet' -Arguments @('tool', 'list', '--tool-path', $Workspace.Tools, '--format', 'json')
        $installed = @((ConvertFrom-Json $list).data | Where-Object { $_.packageId -eq $PackageId -and $_.version -eq $Version })
        if ($installed.Count -ne 1) { throw "The isolated tool path does not contain exactly $PackageId $Version." }
        $shim = Join-Path $Workspace.Tools "$Command.exe"
        if (-not (Test-Path -LiteralPath $shim -PathType Leaf)) { throw "The installed shim '$Command' is missing from the isolated tool path." }
        $shim
    }
    finally {
        $env:NUGET_PACKAGES = $previousCache
        $env:DOTNET_CLI_HOME = $previousHome
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $previousAddGlobalToolsToPath
    }
}

function Invoke-InstalledShim {
    <# Runs the installed shim by its full path and returns exit code, stdout text, and stderr text. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Shim, [string[]] $Arguments = @(), [string] $WorkingDirectory)
    $result = Invoke-ReleaseProcess -FilePath $Shim -Arguments $Arguments -WorkingDirectory $WorkingDirectory
    $result
}

function Assert-InstalledVersion {
    <# The installed command must report exactly the candidate's effective version, including any prerelease suffix. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Shim, [Parameter(Mandatory)][string] $ExpectedVersion)
    $result = Invoke-InstalledShim -Shim $Shim -Arguments @('--version')
    if ($result.ExitCode -ne 0 -or $result.Output.Trim() -cne $ExpectedVersion) {
        throw "Installed command reported '$($result.Output.Trim())' instead of '$ExpectedVersion' (exit $($result.ExitCode))."
    }
}

function Assert-EmbeddedSkillMatchesCommit {
    <#
    The installed `skill show` bytes must equal the canonical SKILL.md recorded in the candidate's source commit.
    The expectation is read from Git, not from the package or the working tree.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Shim,
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Commit,
        [Parameter(Mandatory)][string] $SkillPath
    )
    # --filters applies the same end-of-line conversion as checkout, so the expectation equals the bytes a clean candidate build embeds.
    $expected = Invoke-ReleaseProcessBytes -FilePath 'git' -Arguments @('cat-file', '--filters', "$Commit`:$SkillPath") -WorkingDirectory $Root
    if ($expected.ExitCode -ne 0 -or $expected.Stdout.Length -eq 0) { throw "Could not read '$SkillPath' from commit $Commit." }
    $actual = Invoke-ReleaseProcessBytes -FilePath $Shim -Arguments @('skill', 'show')
    if ($actual.ExitCode -ne 0) { throw "Installed 'skill show' failed with exit code $($actual.ExitCode)." }
    $expectedHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($expected.Stdout)).ToLowerInvariant()
    $actualHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($actual.Stdout)).ToLowerInvariant()
    if ($expectedHash -ne $actualHash -or $expected.Stdout.Length -ne $actual.Stdout.Length) {
        throw "Installed embedded skill bytes differ from $SkillPath at $Commit."
    }
    [pscustomobject]@{ bytes = $actual.Stdout.Length; sha256 = $actualHash }
}

function Assert-PackageUnchanged {
    <# The package installed for qualification must still hold the bytes the result was bound to. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $PackagePath, [Parameter(Mandatory)][string] $Sha256)
    if ((Get-FileSha256Hex -Path $PackagePath) -cne $Sha256) { throw "Candidate package '$(Split-Path -Leaf $PackagePath)' changed during installed qualification; the result is not bound to it." }
}

function Assert-PackageIdentity {
    <# Reads the candidate package's identity from its own .nupkg and compares it with the expectation. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $PackagePath,
        [Parameter(Mandatory)][string] $PackageId,
        [Parameter(Mandatory)][string] $Version,
        [Parameter(Mandatory)][string] $Command
    )
    $metadata = Get-NupkgMetadata -Path $PackagePath
    if ($metadata.PackageId -cne $PackageId -or $metadata.Version -cne $Version -or @($metadata.Commands) -cne @($Command)) {
        throw "Package '$($metadata.FileName)' declares $($metadata.PackageId) $($metadata.Version) [$(@($metadata.Commands) -join ',')], not $PackageId $Version [$Command]."
    }
    $metadata
}

Export-ModuleMember -Function Assert-PackageUnchanged, New-QualificationWorkspace, Remove-QualificationWorkspace, Set-QualificationFeed, Install-CandidateTool, Invoke-InstalledShim, Assert-InstalledVersion, Assert-EmbeddedSkillMatchesCommit, Assert-PackageIdentity
