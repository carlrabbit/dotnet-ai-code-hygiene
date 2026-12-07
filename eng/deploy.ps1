#requires -Version 7.0
<#
.SYNOPSIS
Builds one complete, immutable three-tool local deployment from this checkout's clean committed source and makes it the
default channel, or the development channel with -Dev.

.DESCRIPTION
Publishes dotnet-autoformat, dotnet-hygiene and agenttrace as framework-dependent native apphosts into a new deployment under the
installation root. The root comes from -InstallationRoot (an invocation override that is never saved) or from the saved setup
(eng/setup.ps1). Only after every product is built and verified is exactly one channel pointer atomically replaced: active.json
for the default channel or dev.json for the development channel (-Dev). No environment variable selects the root or the channel.

-UpgradeLauncher replaces a protocol-2 launcher set in place (default channel only, no -Dev). It verifies the complete new
launcher set before touching the installed one and restores the previous files if the switch cannot be verified. Run it with no
Workbench tool running. No version increment, packing, release qualification, fetch or global tool installation occurs.
#>
[CmdletBinding()]
param(
    [string] $InstallationRoot,
    [string] $SettingsPath,
    [switch] $Dev,
    [switch] $UpgradeLauncher,
    [switch] $Help,
    [ValidateSet('', 'staged', 'switched')][string] $InjectUpgradeFault = ''
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\deploy.ps1 [-Dev] [-InstallationRoot <absolute local path>] [-SettingsPath <absolute file path>]'
    Write-Output '       .\eng\deploy.ps1 -UpgradeLauncher [-InstallationRoot <path>]'
    Write-Output ''
    Write-Output 'Builds one complete deployment from this script''s own clean committed checkout and atomically updates the selected'
    Write-Output 'channel after every product is verified. A failed build leaves every channel unchanged. The installation root comes'
    Write-Output 'from -InstallationRoot (not saved) or the saved setup from eng/setup.ps1. -UpgradeLauncher upgrades a protocol-2'
    Write-Output 'installation in place to protocol 3; it is not combined with -Dev.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$resolved = Resolve-WorkbenchRoot -InstallationRoot $InstallationRoot -SettingsPath $SettingsPath
$channel = if ($Dev) { 'development' } else { 'default' }
$result = Invoke-WorkbenchDeploy -SourceRoot $sourceRoot -Root $resolved.Root -Channel $channel -UpgradeLauncher:$UpgradeLauncher -InjectUpgradeFault $InjectUpgradeFault
Write-Output "Installation root: $($resolved.Root) (from $($resolved.Source))"
Write-Output "Channel: $($result.Channel)"
Write-Output "Deployment ID: $($result.DeploymentId)"
Write-Output "Source revision: $($result.SourceRevision)"
Write-Output "Version: $($result.Version)"
Write-Output "Launcher: $($result.LauncherState)"
Write-Output "Previous $($result.Channel) deployment: $(if ($result.PreviousDeployment) { $result.PreviousDeployment } else { 'none' })"
if ($result.Backup) { Write-Output "Upgrade backup: $($result.Backup)" }
