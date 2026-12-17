#requires -Version 7.0
<#
.SYNOPSIS
Installs one of the two active workbench products, dotnet-autoformat and agenttrace, from this checkout's clean committed source.

.DESCRIPTION
Publishes managed Autoformat and single-file Native AOT AgentTrace (win-x64) into an owned staging directory under the installation root, verifies
each real executable's build identity and AgentTrace's native PE shape, and only then replaces the selected fixed directory: <root>\default for the default channel,
or <root>\dev with -Dev. The root comes from -InstallationRoot (an invocation override that is never saved) or from the saved setup
(eng/setup.ps1). A failed build or verification leaves the selected directory unchanged. Only the default directory is intended for
PATH; the development directory is invoked by its full path. No environment variable selects the root or the channel.
#>
[CmdletBinding()]
param(
    [string] $InstallationRoot,
    [string] $SettingsPath,
    [switch] $Dev,
    [switch] $Help
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\deploy.ps1 [-Dev] [-InstallationRoot <absolute local path>] [-SettingsPath <absolute file path>]'
    Write-Output ''
    Write-Output 'Publishes managed dotnet-autoformat and Native AOT agenttrace from this script''s clean committed checkout and replaces <root>\default,'
    Write-Output 'or <root>\dev with -Dev, only after both products are built and verified. The installation root comes from -InstallationRoot'
    Write-Output '(not saved) or the saved setup from eng/setup.ps1. Close the tools that run from the selected directory before deploying.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$resolved = Resolve-WorkbenchRoot -InstallationRoot $InstallationRoot -SettingsPath $SettingsPath
$channel = if ($Dev) { 'development' } else { 'default' }
$result = Invoke-WorkbenchDeploy -SourceRoot $sourceRoot -Root $resolved.Root -Channel $channel
Write-Output "Installation root: $($resolved.Root) (from $($resolved.Source))"
Write-Output "Channel: $($result.Channel)"
Write-Output "Directory: $($result.Directory)"
Write-Output "Deployment ID: $($result.DeploymentId)"
Write-Output "Source revision: $($result.SourceRevision)"
Write-Output "Version: $($result.Version)"
Write-Output "Replaced previous directory: $(if ($result.Replaced) { 'yes' } else { 'no (none was present)' })"
