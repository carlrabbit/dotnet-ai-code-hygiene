$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$readmeText = Get-Content -LiteralPath (Join-Path $root 'README.md') -Raw
foreach ($heading in @('## Local workbench setup','## First Bootstrap','## Run on Gates','## Manual Inspection and Debugging','## Exhaustive read-only audit')) {
    if (-not $readmeText.Contains($heading)) { throw "README is missing required lifecycle section '$heading'." }
}
if ($readmeText.Contains('## Updating to a New Release')) { throw 'README still documents the removed executable self-update lifecycle.' }
foreach ($example in @('dotnet autoformat --build-info','dotnet hygiene --build-info','agenttrace --build-info','eng/use.ps1','eng/deploy.ps1','eng/activate.ps1','eng/status.ps1','dotnet hygiene check --base origin/main','dotnet hygiene review handoff','dotnet hygiene baseline accept --approver','--report-sha256','--yolo-all --attest-explicit-task','dotnet hygiene audit next --run','dotnet hygiene audit record --run','dotnet hygiene audit finish --run')) {
    if (-not $readmeText.Contains($example)) { throw "README is missing required lifecycle example '$example'." }
}
Write-Output 'README lifecycle policy passed.'
