#requires -Version 7.0
<#
.SYNOPSIS
Read-only report of the local workbench installation: root, protocol, both channels and command-resolution conflicts.

.DESCRIPTION
Reports the installation root and where it came from, the ownership protocol, the default and development deployments, the
entrypoints that PATH would resolve, and any obsolete Workbench environment variables that are set (they are never read). It
changes nothing and removes nothing. It exits nonzero when the root is unconfigured, a present channel is invalid, an entrypoint
is missing or shadowed, the installation needs the protocol-2 upgrade, or the ownership marker or a channel is invalid. Obsolete
Workbench environment variables that remain set are reported as informational only: protocol 3 ignores them, so they never change
the exit code, and their values are never printed.
#>
[CmdletBinding()]
param(
    [string] $InstallationRoot,
    [string] $SettingsPath,
    [switch] $Help
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\status.ps1 [-InstallationRoot <path>] [-SettingsPath <path>]'
    Write-Output 'Read-only: shows the installation root, both channels and PATH resolution. Obsolete Workbench variables are listed by name as informational only.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$problems = [System.Collections.Generic.List[string]]::new()
try { $resolved = Resolve-WorkbenchRoot -InstallationRoot $InstallationRoot -SettingsPath $SettingsPath }
catch {
    Write-Output "Installation root: $($_.Exception.Message)"
    Write-Output 'Status: attention required (root).'
    exit 1
}
$root = $resolved.Root
Write-Output "Installation root: $root (from $($resolved.Source))"
try { Assert-WorkbenchOwnedRoot -Root $root; Write-Output 'Ownership marker: valid (protocol 3)' }
catch { Write-Output "Ownership marker: $($_.Exception.Message)"; $problems.Add('ownership') }

# Each channel: its selected deployment, or 'absent' (normal for development when never deployed), or an invalid pointer or deployment.
$selectedIds = @{}
$channelLabels = @{ default = 'Default channel'; development = 'Development channel' }
foreach ($channel in 'default', 'development') {
    $label = $channelLabels[$channel]
    $pointer = Get-WorkbenchPointerFileName -Channel $channel
    try { $id = Get-WorkbenchChannelDeploymentId -Root $root -Channel $channel }
    catch {
        Write-Output "${label} ($pointer): $($_.Exception.Message)"
        $problems.Add("$channel-pointer")
        continue
    }
    if ($null -eq $id) { Write-Output "${label} ($pointer): absent"; continue }
    try {
        $manifest = Test-WorkbenchDeployment -Root $root -DeploymentId $id
        $selectedIds[$channel] = $id
        Write-Output "${label} ($pointer): $id (version $($manifest.version), source revision $($manifest.sourceRevision))"
    }
    catch {
        Write-Output "${label} ($pointer): $id is not a complete, valid deployment: $($_.Exception.Message)"
        $problems.Add("$channel-deployment")
    }
}

Write-Output 'Launch channel: ordinary commands use the default channel; a leading --workbench-dev selects the development channel per invocation.'
if (-not $selectedIds.ContainsKey('default')) { Write-Output 'Default channel: no valid deployment; ordinary commands cannot run until .\eng\deploy.ps1 succeeds.'; $problems.Add('default-missing') }

# Informational only: protocol 3 never reads these names, so their presence is not a health problem and needs no cleanup.
$obsolete = @(Get-WorkbenchObsoleteVariables | Where-Object { $null -ne [Environment]::GetEnvironmentVariable($_) })
if ($obsolete.Count -gt 0) { Write-Output "Obsolete environment variable names set (ignored by protocol 3; no action required): $($obsolete -join ', ')" }
else { Write-Output 'Obsolete environment variables: none set.' }

$bin = Join-Path $root 'bin'
Write-Output 'Command resolution:'
foreach ($entry in @((Get-WorkbenchEntrypoints).Values)) {
    $expected = Join-Path $bin $entry
    $candidates = @(Get-Command ([IO.Path]::GetFileNameWithoutExtension($entry)) -All -CommandType Application -ErrorAction SilentlyContinue)
    if ($candidates.Count -eq 0) { Write-Output "  ${entry}: not on PATH; add $bin to PATH, or invoke $expected directly."; $problems.Add('missing'); continue }
    $first = $candidates[0].Source
    if ([string]::Equals($first, $expected, [StringComparison]::OrdinalIgnoreCase)) { Write-Output "  ${entry}: resolves to the configured launcher" }
    else { Write-Output "  ${entry}: CONFLICT, PATH resolves $first first; remove or reorder the shadowing command, or invoke $expected directly."; $problems.Add('shadowed') }
    foreach ($other in @($candidates | Where-Object { -not [string]::Equals($_.Source, $expected, [StringComparison]::OrdinalIgnoreCase) })) {
        Write-Output "  ${entry}: also found at $($other.Source)"
    }
}

$packages = @('DotNetAiCodeHygiene.Tool', 'DotNetAiWorkbench.Autoformat.Tool', 'DotNetAiWorkbench.AgentTrace.Tool')
$directory = (Get-Location).Path
Write-Output 'Local tool manifests (ancestors of the current directory):'
while ($directory) {
    $manifestPath = Join-Path $directory '.config/dotnet-tools.json'
    if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
        try {
            $json = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
            foreach ($property in $json.tools.PSObject.Properties) {
                if (@($packages | Where-Object { $_ -ieq $property.Name }).Count -gt 0) {
                    Write-Output "  RISK: $manifestPath lists workbench package $($property.Name); dotnet may resolve it before the configured launcher. Remove only that entry after review."
                    $problems.Add('manifest')
                }
            }
        } catch { Write-Output "  $manifestPath could not be read as a tool manifest." }
    }
    $parent = Split-Path -Parent $directory
    if ([string]::IsNullOrEmpty($parent) -or $parent -eq $directory) { break }
    $directory = $parent
}

if ($problems.Count -gt 0) { Write-Output "Status: attention required ($($problems -join ', '))."; exit 1 }
Write-Output 'Status: healthy.'
