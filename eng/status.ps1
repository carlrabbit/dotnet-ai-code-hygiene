#requires -Version 7.0
<#
.SYNOPSIS
Read-only report of the local workbench installation: selection, deployments and command-resolution conflicts.

.DESCRIPTION
Reports the active pointer, the calling process's session override, the effective deployment, the complete deployments
and the entrypoints that PATH would resolve. It changes nothing and removes nothing. It exits nonzero when the configured
installation or the effective selection is invalid, or when another command shadows a workbench entrypoint.
#>
[CmdletBinding()]
param([switch] $Help)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\status.ps1'
    Write-Output 'Read-only: shows active, override, effective and available deployments and PATH or manifest conflicts.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$problems = [System.Collections.Generic.List[string]]::new()
$root = Get-WorkbenchConfiguredRoot
Write-Output "Installation root: $root"
try { Assert-WorkbenchOwnedRoot -Root $root; Write-Output 'Ownership marker: valid' }
catch { Write-Output "Ownership marker: $($_.Exception.Message)"; $problems.Add('ownership') }

$active = $null
try { $active = Get-WorkbenchActiveDeploymentId -Root $root } catch { $problems.Add($_.Exception.Message) }
$override = $env:WORKBENCH_REVISION
Write-Output "Active deployment: $(if ($active) { $active } else { 'none' })"
Write-Output "Session override: $(if ($override) { $override } else { 'none' })"

$effective = if ($override) { $override } else { $active }
if ($effective) {
    try {
        $manifest = Test-WorkbenchDeployment -Root $root -DeploymentId $effective
        Write-Output "Effective deployment: $effective (version $($manifest.version), source revision $($manifest.sourceRevision))"
    } catch {
        Write-Output "Effective deployment: $effective is not a complete, valid deployment: $($_.Exception.Message)"
        $problems.Add('effective')
    }
} else {
    Write-Output 'Effective deployment: none. Activate a complete deployment with eng/activate.ps1 -Revision <id>.'
    $problems.Add('no-effective')
}

Write-Output 'Complete deployments:'
foreach ($summary in @(Get-WorkbenchDeploymentSummaries -Root $root)) {
    $marker = if ($summary.DeploymentId -ceq $active) { ' (active)' } else { '' }
    Write-Output "  $($summary.DeploymentId) version $($summary.Version) source $($summary.SourceRevision)$marker"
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
