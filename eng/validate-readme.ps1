$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$readmeText = Get-Content -LiteralPath (Join-Path $root 'README.md') -Raw
$engineeringText = Get-Content -LiteralPath (Join-Path $root 'docs/ENGINEERING.md') -Raw
$architectureText = Get-Content -LiteralPath (Join-Path $root 'docs/ARCHITECTURE.md') -Raw
$extensionText = Get-Content -LiteralPath (Join-Path $root 'docs/planning-extension/EXTENSION.md') -Raw

foreach ($heading in @('## Local workbench setup','## Planning for workbench usage','## First Bootstrap','## Run on Gates','## Manual Inspection and Debugging','## Exhaustive read-only audit')) {
    if (-not $readmeText.Contains($heading)) { throw "README is missing required section '$heading'." }
}
if ($readmeText.Contains('## Updating to a New Release')) { throw 'README still documents the removed executable self-update lifecycle.' }

# Two fixed channels are the only documented selection model. Retired revision selection must not reappear as usage.
foreach ($retired in @('eng/use.ps1', 'eng/activate.ps1', '-Activate', '-Revision', '-Clear', '$env:WORKBENCH_REVISION =')) {
    if ($readmeText.Contains($retired)) { throw "README documents retired revision selection '$retired'." }
}
# Migration guidance must tell operators to clear the obsolete selector; do not constrain how often it is mentioned.
if (-not $readmeText.Contains('clear obsolete WORKBENCH_REVISION settings')) {
    throw 'README must include guidance to clear obsolete WORKBENCH_REVISION settings during migration.'
}

# Direct installation (M0049 A3): the saved root, the fixed default and development directories and build identity of the two active products.
# Dormant Hygiene and the retired launcher are not documented workflows and are not required examples.
foreach ($example in @(
    'dotnet autoformat --build-info','agenttrace --build-info',
    'eng\setup.ps1',"-InstallationRoot '<absolute path to installation root>'",
    'eng\deploy.ps1',"eng\deploy.ps1' -Dev",'eng\status.ps1')) {
    if (-not $readmeText.Contains($example)) { throw "README is missing required lifecycle example '$example'." }
}

# Retired selectors must not be presented as setup or usage: no documented PowerShell assignment or workflow depends on them.
foreach ($retiredAssignment in @('$env:WORKBENCH_DEV =', '$env:WORKBENCH_HOME =', '$env:WORKBENCH_SOURCE =', '$env:AGENTTRACE_SESSION', '$env:AGENTTRACE_ACTOR', '$env:AGENTTRACE_CAPTURE_COMMANDS')) {
    if ($readmeText.Contains($retiredAssignment)) { throw "README still documents the retired environment selector '$retiredAssignment'." }
}

# Provider planning extension: discoverable from README, with the same ID and version as its registration example.
if (-not $readmeText.Contains('docs/planning-extension/EXTENSION.md')) { throw 'README does not link the provider planning extension.' }
if (-not $readmeText.Contains('{"id":"dotnet-ai-workbench","version":"0.3.0"}')) { throw 'README registration example does not match the extension ID and version.' }
if (-not ($extensionText.Contains('ID: `dotnet-ai-workbench`') -and $extensionText.Contains('Version: `0.3.0`'))) { throw 'The planning extension ID or version does not match the README registration example.' }

# Anchors that the README and the skills link to must exist as headings.
if (-not $engineeringText.Contains('## Local workbench deployment (M0039)')) { throw 'docs/ENGINEERING.md has no Local workbench deployment (M0039) heading that the README links.' }
if (-not $architectureText.Contains('## Local workbench deployment architecture')) { throw 'docs/ARCHITECTURE.md has no local workbench deployment heading that the README links.' }

Write-Output 'README lifecycle, channel and planning-extension policy passed.'
