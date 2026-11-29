# Installed-consumer qualification for DotNetAiWorkbench.AgentTrace.Tool (M0035).
# Installs the exact candidate into an isolated tool path and exercises the installed `agenttrace` shim:
# version, help, embedded skill bytes, and a harmless recorded command in a disposable SQLite store configured
# by an absolute path. Recorded command text must never be executed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Root,
    [Parameter(Mandatory)][string] $PackagePath,
    [Parameter(Mandatory)][string] $PackageId,
    [Parameter(Mandatory)][string] $Version,
    [Parameter(Mandatory)][string] $Command,
    [Parameter(Mandatory)][string] $SourceCommit,
    [Parameter(Mandatory)][string] $ResultPath
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReleaseCommon.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Qualification.psm1') -Force
$workspace = New-QualificationWorkspace -Name 'agenttrace'
$scenarios = [System.Collections.Generic.List[string]]::new()
try {
    $metadata = Assert-PackageIdentity -PackagePath $PackagePath -PackageId $PackageId -Version $Version -Command $Command
    $packageSha256 = Get-FileSha256Hex -Path $PackagePath
    Set-QualificationFeed -Workspace $workspace -PackagePath $PackagePath -PackageId $PackageId
    $shim = Install-CandidateTool -Workspace $workspace -PackageId $PackageId -Version $Version -Command $Command
    $shimSha256 = (Get-FileHash -LiteralPath $shim -Algorithm SHA256).Hash.ToLowerInvariant()
    $scenarios.Add('exact-candidate-install')

    Assert-InstalledVersion -Shim $shim -ExpectedVersion $Version
    $scenarios.Add('full-prerelease-version')

    $help = Invoke-InstalledShim -Shim $shim -Arguments @('--help')
    if ($help.ExitCode -ne 0 -or $help.Output -notmatch 'command' -or $help.Output -match 'run --') { throw 'Installed AgentTrace help did not describe the recording surface.' }
    $scenarios.Add('help')

    $skill = Assert-EmbeddedSkillMatchesCommit -Shim $shim -Root $Root -Commit $SourceCommit -SkillPath 'src/DotNetAiWorkbench.AgentTrace.Cli/Skill/SKILL.md'
    $scenarios.Add('embedded-skill-bytes-match-source-commit')

    $consumer = Join-Path $workspace.Root 'consumer'
    $store = Join-Path $workspace.Root 'store'
    New-Item -ItemType Directory -Force -Path $consumer, $store | Out-Null
    git -C $consumer init -q -b main
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the disposable AgentTrace consumer repository.' }
    $databasePath = Join-Path $store 'agenttrace-qualification.db'
    $config = [ordered]@{ schemaVersion = 1; storage = [ordered]@{ provider = 'sqlite'; path = $databasePath } }
    [IO.File]::WriteAllText((Join-Path $consumer '.agenttrace.json'), ($config | ConvertTo-Json -Depth 4), [Text.UTF8Encoding]::new($false))

    $sentinel = Join-Path $consumer 'must-not-be-created.txt'
    $harmful = "cmd /c echo qualified > `"$sentinel`""
    $session = 'M0035-QUALIFICATION'
    $start = Invoke-InstalledShim -Shim $shim -Arguments @('start', '--session', $session, '--repo', $consumer)
    if ($start.ExitCode -ne 0) { throw "Installed AgentTrace session start failed: $($start.Output)" }
    $record = Invoke-InstalledShim -Shim $shim -Arguments @('command', 'start', '--session', $session, '--repo', $consumer, '--command', $harmful)
    if ($record.ExitCode -ne 0) { throw "Installed AgentTrace command start failed: $($record.Output)" }
    $end = Invoke-InstalledShim -Shim $shim -Arguments @('command', 'end', '--session', $session, '--repo', $consumer, '--command', $harmful, '--exit-code', '0', '--status', 'complete')
    if ($end.ExitCode -ne 0) { throw "Installed AgentTrace command end failed: $($end.Output)" }
    if (Test-Path -LiteralPath $sentinel) { throw 'Installed AgentTrace executed a recorded command.' }
    $scenarios.Add('recorded-command-is-not-executed')

    $export = Invoke-InstalledShim -Shim $shim -Arguments @('export', '--session', $session, '--repo', $consumer)
    if ($export.ExitCode -ne 0) { throw "Installed AgentTrace export failed: $($export.Output)" }
    $exported = $export.Output | ConvertFrom-Json -Depth 32
    if ($null -eq $exported) { throw 'Installed AgentTrace export produced no JSON document.' }
    if (-not (Test-Path -LiteralPath $databasePath -PathType Leaf)) { throw 'The configured SQLite store was not created at the absolute path.' }
    $scenarios.Add('configured-sqlite-store-records-and-exports')

    $sensitiveText = 'qualification-sensitive-' + [guid]::NewGuid().ToString('N')
    $sensitive = Invoke-InstalledShim -Shim $shim -Arguments @('command', 'start', '--session', $session, '--repo', $consumer, '--sensitive', '--command', $sensitiveText)
    if ($sensitive.ExitCode -ne 0) { throw "Installed AgentTrace sensitive command start failed: $($sensitive.Output)" }
    $sensitiveEnd = Invoke-InstalledShim -Shim $shim -Arguments @('command', 'end', '--session', $session, '--repo', $consumer, '--sensitive', '--command', $sensitiveText, '--exit-code', '0', '--status', 'complete')
    if ($sensitiveEnd.ExitCode -ne 0) { throw "Installed AgentTrace sensitive command end failed: $($sensitiveEnd.Output)" }
    $databaseBytes = [IO.File]::ReadAllBytes($databasePath)
    if ([Text.Encoding]::UTF8.GetString($databaseBytes).Contains($sensitiveText)) { throw 'A sensitive command body was stored in plain text.' }
    $scenarios.Add('sensitive-command-stores-only-fingerprint')

    $result = [pscustomobject]@{
        key = 'agenttrace'
        packageId = $PackageId
        version = $Version
        command = $Command
        packageFileName = $metadata.FileName
        packageSha256 = $packageSha256
        sourceCommit = $SourceCommit
        qualificationSchemaVersion = 2
        installedShimSha256 = $shimSha256
        embeddedSkillSha256 = $skill.sha256
        status = 'passed'
        scenarios = @($scenarios)
    }
    Assert-PackageUnchanged -PackagePath $PackagePath -Sha256 $packageSha256
    Write-AtomicJson -Path $ResultPath -Value $result
}
finally { Remove-QualificationWorkspace -Workspace $workspace }
