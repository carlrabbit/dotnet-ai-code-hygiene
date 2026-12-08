#requires -Version 7.0
<#
.SYNOPSIS
Saves the operator's local installation root, the one persistent setting of the workbench.

.DESCRIPTION
Writes DotNetAiWorkbench/setup.json under LocalApplicationData (or -SettingsPath for disposable administration and tests). The root
must be an absolute, local, fixed-volume directory that is not a volume root, does not overlap this source checkout, and is absent
or a plain directory. Setup never deploys and never changes PATH, environment variables or hooks. Without -InstallationRoot it reports
the saved root.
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
    Write-Output 'Saves the installation root used by deploy and status. Without -InstallationRoot it prints the saved root.'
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
Assert-WorkbenchRootUsable -Root $root -SourceRoot $sourceRoot
$classification = if (Test-Path -LiteralPath $root) { 'existing directory' } else { 'created' }
if ($classification -eq 'created') { New-Item -ItemType Directory -Path $root | Out-Null }
Save-WorkbenchSetup -SettingsPath $settings -Root $root
Write-Output "Installation root saved: $root ($classification)"
Write-Output "Setup file: $settings"
Write-Output 'Next: .\eng\deploy.ps1 installs the default channel; .\eng\deploy.ps1 -Dev installs the development channel.'
