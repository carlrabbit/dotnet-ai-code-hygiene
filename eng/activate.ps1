#requires -Version 7.0
<#
.SYNOPSIS
Explicitly activates one complete deployment as the shared default.

.DESCRIPTION
Validates the complete deployment (manifest and all three apphosts with matching identity), then atomically replaces the
active pointer under WORKBENCH_HOME, serialized by an installation-local lock. Rollback is activation of a previous complete
deployment. Running processes and session pins are not changed.
#>
[CmdletBinding()]
param([string] $Revision, [switch] $Help)
$ErrorActionPreference = 'Stop'

if ($Help -or [string]::IsNullOrEmpty($Revision)) {
    Write-Output 'Usage: .\eng\activate.ps1 -Revision <deployment-id>'
    Write-Output 'Activates a complete deployment. Selecting a previous complete deployment is rollback. Requires WORKBENCH_HOME.'
    if (-not $Help -and [string]::IsNullOrEmpty($Revision)) { throw 'A deployment ID is required: -Revision <deployment-id>.' }
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$root = Get-WorkbenchConfiguredRoot
Assert-WorkbenchOwnedRoot -Root $root
$previous = Set-WorkbenchActiveDeployment -Root $root -DeploymentId $Revision
Write-Output "Active deployment: $Revision"
Write-Output "Previous active deployment: $(if ($previous) { $previous } else { 'none' })"
