[CmdletBinding()]
param([string] $Project, [string] $Class, [string] $Method, [switch] $Help)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot '../WorkbenchTests.psm1') -Force
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if ($Help) { Write-WorkbenchValidationHelp -Root $root -Key 'agenttrace' -Script 'eng/agenttrace/validate.ps1'; return }
Invoke-WorkbenchToolValidation -Root $root -Key 'agenttrace' -Project $Project -Class $Class -Method $Method
