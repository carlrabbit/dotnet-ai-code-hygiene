[CmdletBinding()]
param([switch] $Help)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\validate.ps1 [-Help]'
    Write-Output ''
    Write-Output 'Runs every active development check in sequence, without reusing earlier results: the active tool validations'
    Write-Output '(autoformat, agenttrace, agentskills), the README lifecycle policy and the repository diff whitespace check.'
    Write-Output 'Dormant Hygiene is not part of this aggregate (M0049 A3); use its explicit entrypoint, for example:'
    Write-Output '  .\eng\hygiene\validate.ps1 -Help'
    Write-Output 'Stops at the first failure with a nonzero exit status. Focus a single tool with its own script.'
    Write-Output 'Release packaging and installed-package qualification are not part of this aggregate; use .\eng\release.ps1.'
    return
}

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $root
$stages = @(
    @{ Name = 'autoformat'; Script = 'eng/autoformat/validate.ps1' }
    @{ Name = 'agenttrace'; Script = 'eng/agenttrace/validate.ps1' }
    @{ Name = 'agentskills'; Script = 'eng/agentskills/validate.ps1' }
    @{ Name = 'readme-policy'; Script = 'eng/validate-readme.ps1' }
    @{ Name = 'diff-whitespace'; Script = 'eng/check-diff-whitespace.ps1' }
)
$aggregate = [Diagnostics.Stopwatch]::StartNew()
foreach ($stage in $stages) {
    Write-Output "== $($stage.Name)"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & (Join-Path $root $stage.Script)
    $timer.Stop()
    Write-Output ("PASS {0}: {1:N1}s" -f $stage.Name, $timer.Elapsed.TotalSeconds)
}
$aggregate.Stop()
Write-Output ("Development validation passed: {0:N1}s." -f $aggregate.Elapsed.TotalSeconds)
