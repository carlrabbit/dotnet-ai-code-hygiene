#requires -Version 7.0
<#
.SYNOPSIS
Builds one complete, immutable three-tool local deployment from this checkout's clean committed source and makes it the
default channel, or the development channel with -Dev.

.DESCRIPTION
Publishes dotnet-autoformat, dotnet-hygiene and agenttrace as framework-dependent native apphosts into a new deployment
under WORKBENCH_HOME. Only after every product is built and verified is exactly one channel pointer atomically replaced:
active.json for the default channel (no flag) or dev.json for the shared development channel (-Dev). The process's
WORKBENCH_DEV selector is never consulted. No version increment, packing, release qualification, fetch or global tool
installation occurs.
#>
[CmdletBinding()]
param(
    [switch] $Dev,
    [switch] $Help
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\deploy.ps1 [-Dev]'
    Write-Output ''
    Write-Output 'Builds one complete deployment from this script''s own clean committed checkout (independent of the current directory)'
    Write-Output 'and atomically updates the default channel after every product is verified. -Dev updates only the shared development'
    Write-Output 'channel and ignores WORKBENCH_DEV. A failed build leaves every channel unchanged. Requires WORKBENCH_HOME.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$channel = if ($Dev) { 'development' } else { 'default' }
$result = Invoke-WorkbenchDeploy -SourceRoot $sourceRoot -Channel $channel
Write-Output "Channel: $($result.Channel)"
Write-Output "Deployment ID: $($result.DeploymentId)"
Write-Output "Source revision: $($result.SourceRevision)"
Write-Output "Version: $($result.Version)"
Write-Output "Launcher: $($result.LauncherState)"
Write-Output "Previous $($result.Channel) deployment: $(if ($result.PreviousDeployment) { $result.PreviousDeployment } else { 'none' })"
