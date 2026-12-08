# Active, cheap check: the branch diff against origin/main (working tree) must contain no whitespace errors (git diff --check).
# Extracted from the Hygiene self-host script (M0049 A3) so routine validation does not depend on the dormant Hygiene CLI.
# core.whitespace=cr-at-eol: a carriage return at line end is the checkout's CRLF line ending (core.autocrlf), not an error.
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$diffBase = (& git merge-base HEAD origin/main | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or -not $diffBase) { throw 'Could not identify origin/main merge base for the repository diff check.' }
git -c core.whitespace=cr-at-eol diff --check $diffBase --
if ($LASTEXITCODE -ne 0) { throw 'Repository diff whitespace check failed.' }
Write-Output 'Repository diff whitespace check passed.'
