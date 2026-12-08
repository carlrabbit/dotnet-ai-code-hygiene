#requires -Version 7.0
<#
.SYNOPSIS
Read-only report of the local workbench installation: root, both fixed directories and command resolution.

.DESCRIPTION
Reports the installation root and where it came from, the default and development directories with the build identity each real
executable reports, the command names PATH resolves, and any obsolete Workbench environment variable names that are set (never their
values). It changes nothing. It exits nonzero when the root is unconfigured, the default directory is missing or incomplete, a present
development directory is incomplete, a command resolves to something other than the default directory, or a local tool manifest lists
a workbench package. An absent development directory is normal.
#>
[CmdletBinding()]
param(
    [string] $InstallationRoot,
    [string] $SettingsPath,
    [switch] $Help
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\status.ps1 [-InstallationRoot <path>] [-SettingsPath <path>]'
    Write-Output 'Read-only: shows the installation root, the default and development directories and PATH resolution.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'deployment/Deployment.psm1') -Force
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$problems = [Collections.Generic.List[string]]::new()
try { $resolved = Resolve-WorkbenchRoot -InstallationRoot $InstallationRoot -SettingsPath $SettingsPath }
catch {
    Write-Output "Installation root: $($_.Exception.Message)"
    Write-Output 'Status: attention required (root).'
    exit 1
}
$root = $resolved.Root
Write-Output "Installation root: $root (from $($resolved.Source))"
$products = @(Get-WorkbenchProducts -SourceRoot $sourceRoot)

foreach ($channel in 'default', 'development') {
    $directoryName = Get-WorkbenchChannelDirectoryName -Channel $channel
    $report = Get-WorkbenchChannelReport -Root $root -DirectoryName $directoryName -Products $products
    switch ($report.State) {
        'absent' {
            if ($channel -eq 'default') { Write-Output "Default directory ($($report.Directory)): absent; deploy with .\eng\deploy.ps1."; $problems.Add('default-missing') }
            else { Write-Output "Development directory ($($report.Directory)): absent (normal when no development build was installed)." }
        }
        'present' {
            Write-Output "$channel directory ($($report.Directory)): present"
            foreach ($build in $report.Builds) {
                $info = $build.Info
                Write-Output "  $($build.Entrypoint): tool $($info.tool), version $($info.version), source revision $($info.sourceRevision), deployment $($info.deploymentId), source state $($info.sourceState)"
            }
        }
        'incomplete' {
            Write-Output "$channel directory ($($report.Directory)): incomplete"
            foreach ($problem in $report.Problems) { Write-Output "  $problem" }
            if ($channel -eq 'default') { $problems.Add('default-incomplete') } else { $problems.Add('development-incomplete') }
        }
    }
}

$obsolete = @(Get-WorkbenchObsoleteVariables | Where-Object { $null -ne [Environment]::GetEnvironmentVariable($_) })
if ($obsolete.Count -gt 0) { Write-Output "Obsolete environment variable names set (never read; no action required): $($obsolete -join ', ')" }
else { Write-Output 'Obsolete environment variables: none set.' }

$defaultDirectory = Join-Path $root (Get-WorkbenchChannelDirectoryName -Channel 'default')
Write-Output 'Command resolution (PATH should contain only the default directory):'
foreach ($entry in @((Get-WorkbenchEntrypoints).Values)) {
    $expected = Join-Path $defaultDirectory $entry
    $name = [IO.Path]::GetFileNameWithoutExtension($entry)
    $candidates = @(Get-Command $name -All -CommandType Application -ErrorAction SilentlyContinue)
    if ($candidates.Count -eq 0) { Write-Output "  ${name}: not on PATH; add $defaultDirectory to PATH, or invoke $expected directly."; $problems.Add('not-on-path'); continue }
    $first = $candidates[0].Source
    if ([string]::Equals($first, $expected, [StringComparison]::OrdinalIgnoreCase)) { Write-Output "  ${name}: resolves to the default directory" }
    else { Write-Output "  ${name}: CONFLICT, PATH resolves $first first; remove or reorder the shadowing command, or invoke $expected directly."; $problems.Add('shadowed') }
}

$packages = @('DotNetAiWorkbench.Autoformat.Tool', 'DotNetAiWorkbench.AgentTrace.Tool')
$directory = (Get-Location).Path
Write-Output 'Local tool manifests (ancestors of the current directory):'
while ($directory) {
    $manifestPath = Join-Path $directory '.config/dotnet-tools.json'
    if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
        try {
            $json = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
            foreach ($property in $json.tools.PSObject.Properties) {
                if (@($packages | Where-Object { $_ -ieq $property.Name }).Count -gt 0) {
                    Write-Output "  RISK: $manifestPath lists workbench package $($property.Name); dotnet may resolve it before the default directory. Remove only that entry after review."
                    $problems.Add('manifest')
                }
            }
        } catch { Write-Output "  $manifestPath could not be read as a tool manifest." }
    }
    $parent = Split-Path -Parent $directory
    if ([string]::IsNullOrEmpty($parent) -or $parent -eq $directory) { break }
    $directory = $parent
}

if ($problems.Count -gt 0) { Write-Output "Status: attention required ($($problems -join ', '))."; exit 1 }
Write-Output 'Status: healthy.'
