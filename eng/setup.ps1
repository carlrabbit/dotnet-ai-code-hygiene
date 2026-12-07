#requires -Version 7.0
<#
.SYNOPSIS
Saves the operator's local installation root, the one persistent setting of the workbench.

.DESCRIPTION
Writes DotNetAiWorkbench/setup.json under LocalApplicationData (or -SettingsPath for disposable administration and tests). The
root must be an absolute, local, fixed-volume directory that is absent, empty, or already owned by this workbench at the current
protocol. Setup never deploys and never changes PATH, environment variables or hooks. Without -InstallationRoot it reports the
saved root, and the status is read-only.
#>
[CmdletBinding()]
param(
    [string] $InstallationRoot,
    [string] $SettingsPath,
    [switch] $Help
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\setup.ps1 -InstallationRoot <absolute local path> [-SettingsPath <absolute file path>]'
    Write-Output ''
    Write-Output 'Saves the installation root used by deploy, status and smoke. Without -InstallationRoot it prints the saved root.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$settings = Get-WorkbenchSettingsPath -SettingsPath $SettingsPath

if ([string]::IsNullOrEmpty($InstallationRoot)) {
    $saved = Read-WorkbenchSetup -SettingsPath $settings
    if ($null -eq $saved) { Write-Output "No installation root is saved. Setup file: $settings"; exit 1 }
    Write-Output "Installation root: $saved"
    Write-Output "Setup file: $settings"
    return
}

$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$root = Get-WorkbenchValidatedRoot -Path $InstallationRoot
# Setup only records configuration. An existing protocol-2 root is accepted here (it is the migration starting point), while
# deploy still refuses it until the explicit -UpgradeLauncher. Setup never creates, repairs or modifies installation files.
$classification = Assert-WorkbenchRootEligible -Root $root -SourceRoot $sourceRoot -AllowProtocol2
if ($classification -eq 'absent') { New-Item -ItemType Directory -Path $root | Out-Null }
Save-WorkbenchSetup -SettingsPath $settings -Root $root
Write-Output "Installation root saved: $root ($classification)"
Write-Output "Setup file: $settings"
Write-Output 'Next: .\eng\deploy.ps1 builds the deployment; the root is initialized on that first deploy.'
