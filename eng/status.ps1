#requires -Version 7.0
<#
.SYNOPSIS
Read-only report of the local workbench installation: both channels, the effective channel and command-resolution conflicts.

.DESCRIPTION
Reports the default and development deployments, the channel that this process's WORKBENCH_DEV selects, and the entrypoints
that PATH would resolve. A missing development channel is normal unless it is the selected channel; a missing default is an
error when it is selected. It changes nothing and removes nothing. It exits nonzero when a selected channel is absent or
invalid, a present channel is invalid, the selector is invalid, or another command shadows a workbench entrypoint.
#>
[CmdletBinding()]
param([switch] $Help)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\status.ps1'
    Write-Output 'Read-only: shows the default and development deployments, the effective channel for WORKBENCH_DEV, and PATH or manifest conflicts.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$problems = [System.Collections.Generic.List[string]]::new()
$root = Get-WorkbenchConfiguredRoot
Write-Output "Installation root: $root"
try { Assert-WorkbenchOwnedRoot -Root $root; Write-Output 'Ownership marker: valid' }
catch { Write-Output "Ownership marker: $($_.Exception.Message)"; $problems.Add('ownership') }

# Each channel: its selected deployment, or 'absent' (normal for development when unselected), or an invalid pointer or deployment.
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

$selector = [Environment]::GetEnvironmentVariable('WORKBENCH_DEV')
$selectorText = if ([string]::IsNullOrEmpty($selector)) { 'unset' } else { "'$selector'" }
try {
    $effective = Get-WorkbenchChannelSelection -Value $selector
    Write-Output "Selector WORKBENCH_DEV: $selectorText selects the $effective channel."
    if ($selectedIds.ContainsKey($effective)) {
        Write-Output "Effective channel: $effective ($($selectedIds[$effective]))"
    }
    else {
        Write-Output "Effective channel: $effective has no valid deployment. Run eng/deploy.ps1$(if ($effective -eq 'development') { ' -Dev' }) from a clean committed checkout, or correct WORKBENCH_DEV."
        $problems.Add('effective')
    }
}
catch {
    Write-Output "Selector WORKBENCH_DEV: $selectorText is invalid. $($_.Exception.Message)"
    Write-Output 'Effective channel: none.'
    $problems.Add('selector')
}

$bin = Join-Path $root 'bin'
Write-Output 'Command resolution:'
foreach ($entry in @((Get-WorkbenchEntrypoints).Values)) {
    $expected = Join-Path $bin $entry
    $candidates = @(Get-Command ([IO.Path]::GetFileNameWithoutExtension($entry)) -All -CommandType Application -ErrorAction SilentlyContinue)
    if ($candidates.Count -eq 0) { Write-Output "  ${entry}: not on PATH; attention required (add the configured bin directory to PATH, or invoke $expected directly)"; $problems.Add('missing'); continue }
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
