[CmdletBinding()]
param([string] $Project, [string] $Class, [string] $Method, [string] $Category, [switch] $Help)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '../WorkbenchTests.psm1') -Force
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if ($Help) { Write-WorkbenchValidationHelp -Root $root -Key 'hygiene' -Script 'eng/hygiene/validate.ps1'; return }
Invoke-WorkbenchToolValidation -Root $root -Key 'hygiene' -Project $Project -Class $Class -Method $Method -Category $Category
