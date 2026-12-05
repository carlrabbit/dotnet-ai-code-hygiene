#requires -Version 7.0
<#
.SYNOPSIS
Pins a complete deployment for the calling PowerShell process and its children.

.DESCRIPTION
-Revision selects a complete deployment; with no selection the currently active deployment is pinned. -Clear removes the
session override so the active default applies. Only WORKBENCH_REVISION of this process is set. The change is never
persisted and does not carry into independent shells or agent processes.
#>
[CmdletBinding(DefaultParameterSetName = 'Pin')]
param(
    [Parameter(ParameterSetName = 'Pin')][string] $Revision,
    [Parameter(ParameterSetName = 'Clear')][switch] $Clear,
    [switch] $Help
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\use.ps1 [-Revision <deployment-id> | -Clear]'
    Write-Output 'Sets WORKBENCH_REVISION for this PowerShell process only. Without -Revision, pins the active deployment.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
if ($Clear) {
    Remove-Item Env:\WORKBENCH_REVISION -ErrorAction SilentlyContinue
    Write-Output 'Session override cleared: the active default applies to this process.'
    return
}

$root = Get-WorkbenchConfiguredRoot
Assert-WorkbenchOwnedRoot -Root $root
$id = $Revision
if ([string]::IsNullOrEmpty($id)) {
    $id = Get-WorkbenchActiveDeploymentId -Root $root
    if ([string]::IsNullOrEmpty($id)) { throw 'No active deployment exists to pin. Activate a complete deployment with eng/activate.ps1 -Revision <id>, or pass -Revision.' }
}
$manifest = Test-WorkbenchDeployment -Root $root -DeploymentId $id
$env:WORKBENCH_REVISION = $id
Write-Output "Session pinned to deployment $id (source revision $($manifest.sourceRevision))."
Write-Output 'Run the workbench commands from this same PowerShell process or pass the variable to each independent shell.'
