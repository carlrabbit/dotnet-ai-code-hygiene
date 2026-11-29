<#
.SYNOPSIS
Explicitly publishes a previously qualified workbench candidate to one named NuGet feed.

.DESCRIPTION
Consumes exactly the bytes recorded in the candidate manifest; never rebuilds or selects artifacts by wildcard.
Refuses before any push when the manifest, channel, registry set, package identities, hashes, artifact inventory,
or source commit do not verify. A prerelease candidate needs no switch; a stable candidate requires -Stable.
Credentials are read from the WORKBENCH_NUGET_API_KEY environment variable when the target is remote; they are never
printed, recorded or stored in the manifest. Publication creates no Git tag and no GitHub release.

.PARAMETER Manifest
Path to the candidate manifest.json under artifacts/release/candidates/<version>/.

.PARAMETER Source
An explicit target: a local directory feed, or an https:// NuGet feed. No default or fan-out target exists.

.PARAMETER Stable
Required for a stable candidate and rejected for a prerelease candidate.

.PARAMETER OperatorReconciledPackage
Records an explicit operator reconciliation for a package whose earlier outcome was ambiguous or conflicting.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Manifest,
    [Parameter(Mandatory)][string] $Source,
    [switch] $Stable,
    [string[]] $OperatorReconciledPackage = @()
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Import-Module (Join-Path $PSScriptRoot 'release/Publication.psm1') -Force

$apiKey = if ($env:WORKBENCH_NUGET_API_KEY) { $env:WORKBENCH_NUGET_API_KEY } else { $null }
$result = Invoke-WorkbenchPublication -Root $root -ManifestPath (Resolve-Path -LiteralPath $Manifest).Path -Source $Source -Stable:$Stable -ApiKey $apiKey -OperatorReconciledPackage $OperatorReconciledPackage
$result | ConvertTo-Json -Depth 8
if ($result.status -ne 'complete') { exit 1 }
