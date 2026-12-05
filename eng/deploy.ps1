#requires -Version 7.0
<#
.SYNOPSIS
Builds one complete, immutable three-tool local deployment from this checkout's clean committed source.

.DESCRIPTION
Publishes dotnet-autoformat, dotnet-hygiene and agenttrace as framework-dependent native apphosts into a new deployment
under WORKBENCH_HOME. Does not change the active selection unless -Activate is given. No version increment, packing,
release qualification, fetch or global tool installation occurs.
#>
[CmdletBinding()]
param(
    [switch] $Activate,
    [switch] $Help,
    # Reserved for eng/deployment/smoke.ps1: fails after a complete staged build, before publication.
    [switch] $SmokeFailBeforePublication
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\deploy.ps1 [-Activate]'
    Write-Output ''
    Write-Output 'Builds one complete deployment from this script''s own checkout (independent of the current directory), prints its'
    Write-Output 'deployment ID and leaves the active selection unchanged. -Activate performs the same explicit activation as'
    Write-Output '.\eng\activate.ps1 -Revision <id> after the deployment is complete. Requires WORKBENCH_HOME.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$result = Invoke-WorkbenchDeploy -SourceRoot $sourceRoot -Activate:$Activate -SmokeFailBeforePublication:$SmokeFailBeforePublication
Write-Output "Deployment ID: $($result.DeploymentId)"
Write-Output "Source revision: $($result.SourceRevision)"
Write-Output "Version: $($result.Version)"
Write-Output "Launcher: $($result.LauncherState)"
if ($result.Activated) {
    Write-Output "Activated. Previous default: $(if ($result.PreviousActive) { $result.PreviousActive } else { 'none' })"
} else {
    Write-Output 'Not activated: the default is unchanged. Activate explicitly with eng/activate.ps1 -Revision <deployment ID>.'
}
