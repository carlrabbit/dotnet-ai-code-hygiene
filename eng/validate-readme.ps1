$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$readmeText = Get-Content -LiteralPath (Join-Path $root 'README.md') -Raw
foreach ($heading in @('## First Bootstrap','## Run on Gates','## Manual Inspection and Debugging','## Exhaustive read-only audit','## Updating to a New Release')) {
    if (-not $readmeText.Contains($heading)) { throw "README is missing required lifecycle section '$heading'." }
}
foreach ($example in @('dotnet hygiene --version','dotnet hygiene check --base origin/main','dotnet hygiene review handoff','dotnet hygiene baseline accept --approver','--report-sha256','--yolo-all --attest-explicit-task','dotnet hygiene audit next --run','dotnet hygiene audit record --run','dotnet hygiene audit finish --run')) {
    if (-not $readmeText.Contains($example)) { throw "README is missing required lifecycle example '$example'." }
}
Write-Output 'README lifecycle policy passed.'
