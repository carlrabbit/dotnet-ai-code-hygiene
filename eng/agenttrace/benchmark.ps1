#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [Parameter(Mandatory)][string] $WorkDirectory,
    [Parameter(Mandatory)][string] $Variant,
    [ValidateSet('startup', 'process-control', 'skip', 'session-start', 'sqlite-first-use', 'sqlite-session-start', 'jsonl', 'sqlite', 'posttool', 'sqlite-populated', 'claude', 'changed-cwd', 'unknown-session', 'codex-usage')][string] $Scenario = 'jsonl',
    [ValidateRange(1, 200)][int] $Count = 20,
    [ValidateRange(1, 2)][int] $SchemaVersion = 2,
    [ValidateRange(10000, 100000)][int] $PopulatedRows = 10000,
    [string] $Output
)
$ErrorActionPreference = 'Stop'

$exe = [IO.Path]::GetFullPath($Executable)
$work = [IO.Path]::GetFullPath($WorkDirectory)
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Executable does not exist: $exe" }
New-Item -ItemType Directory -Path $work -Force | Out-Null

if ($Scenario -eq 'sqlite-populated') {
    $python = Get-Command python -ErrorAction SilentlyContinue
    if (-not $python) { throw 'sqlite-populated requires the existing Python 3 standard library sqlite3 module.' }
    $seedScript = Join-Path $work '.agenttrace-benchmark-populate.py'
    $seedSource = @'
import json, sqlite3, sys
path, count = sys.argv[1], int(sys.argv[2])
connection = sqlite3.connect(path)
with connection:
    connection.executemany(
        "INSERT INTO trace_events(session_key,payload) VALUES(?,?)",
        (("population-seed", json.dumps({"schemaVersion":1,"session":"population-seed","type":"mark","timestampUtc":"2026-12-17T00:00:00+00:00","sensitive":False,"note":"synthetic-population"}, separators=(",",":"))) for _ in range(count))
    )
print(connection.execute("SELECT count(*) FROM trace_events WHERE session_key='population-seed'").fetchone()[0])
connection.close()
'@
    [IO.File]::WriteAllText($seedScript, $seedSource)
}

function Invoke-Sample {
    param([int] $Index, [bool] $Measured)
    $name = ('{0}-{1:D4}-{2}' -f $Variant, $Index, [guid]::NewGuid().ToString('N').Substring(0, 8))
    $repo = Join-Path $work $name
    $other = Join-Path $work ($name + '-other')
    $settings = Join-Path $repo 'operator-settings.json'
    $store = Join-Path $repo 'trace.db'
    $session = "bench-$Variant-$Index"
    $unknownSession = "unknown-$Variant-$Index"
    $local = Join-Path $repo 'local-app-data'
    $sqliteScenario = $Scenario -in @('sqlite-first-use', 'sqlite-session-start', 'sqlite', 'sqlite-populated')
    $runtime = if ($Scenario -eq 'claude') { 'claude' } else { 'codex' }
    $hookArgs = @('ingest', $runtime)
    if ($SchemaVersion -eq 2) { $hookArgs += @('--settings', $settings) }
    New-Item -ItemType Directory -Path (Join-Path $repo '.git') -Force | Out-Null
    if ($Scenario -notin @('skip', 'startup', 'unknown-session')) { [IO.File]::WriteAllText((Join-Path $repo '.gitignore'), ".agenttrace/`n") }
    if ($Scenario -in @('changed-cwd', 'unknown-session')) {
        New-Item -ItemType Directory -Path (Join-Path $other '.git') -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $repo '.gitignore'), ".agenttrace/`n")
        [IO.File]::WriteAllText((Join-Path $other '.gitignore'), ".agenttrace/`n")
    }
    if ($sqliteScenario) {
        if ($SchemaVersion -eq 1) {
            [IO.File]::WriteAllText((Join-Path $repo '.agenttrace.json'), (@{ schemaVersion = 1; storage = @{ provider = 'sqlite'; path = $store } } | ConvertTo-Json -Depth 4))
        } else {
            [IO.File]::WriteAllText($settings, (@{ schemaVersion = 2; storageLocations = @{ benchmark = $store } } | ConvertTo-Json -Depth 4))
            [IO.File]::WriteAllText((Join-Path $repo '.agenttrace.json'), (@{ schemaVersion = 2; storage = @{ provider = 'sqlite'; identifier = 'benchmark' }; capture = @{ commandCapture = 'fingerprint' } } | ConvertTo-Json -Depth 4))
        }
    }
    New-Item -ItemType Directory -Path $local -Force | Out-Null

    function Invoke-Child([string[]] $Arguments, [string] $InputJson, [bool] $TimeIt) {
        $start = [Diagnostics.ProcessStartInfo]::new($exe)
        $start.UseShellExecute = $false
        $start.RedirectStandardInput = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.WorkingDirectory = $repo
        $start.Environment['LOCALAPPDATA'] = $local
        foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $process = [Diagnostics.Process]::Start($start)
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if ($InputJson) { $process.StandardInput.WriteLine($InputJson) }
        $process.StandardInput.Close()
        if (-not $process.WaitForExit(30000)) { $process.Kill($true); throw "Timed out: $Scenario sample $Index" }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        $watch.Stop()
        if ($TimeIt) {
            return [pscustomobject]@{ milliseconds = [math]::Round($watch.Elapsed.TotalMilliseconds, 3); exitCode = $process.ExitCode; stdout = $stdout; stderr = $stderr; payloadBytes = [Text.Encoding]::UTF8.GetByteCount($InputJson) }
        }
        if ($process.ExitCode -ne 0 -or $stderr -ne '') { throw "Invalid untimed process result ($($process.ExitCode)): $stderr" }
        return $stdout
    }

    function New-HookPayload([string] $Event, [string] $SessionId, [string] $Cwd, [string] $ToolId = 'bench-call') {
        $payload = @{ session_id = $SessionId; cwd = $Cwd; hook_event_name = $Event }
        if ($Event -in @('PreToolUse', 'PostToolUse')) {
            $payload.tool_name = 'Bash'
            $payload.tool_use_id = $ToolId
            $payload.tool_input = @{ command = 'git status --short' }
            if ($Event -eq 'PostToolUse') { $payload.tool_response = @{ output = 'synthetic-result' } }
            if ($runtime -eq 'claude') { $payload.transcript_path = Join-Path $repo 'claude-transcript.jsonl' }
        }
        if ($runtime -eq 'codex' -and $Event -in @('SessionStart', 'SessionEnd')) {
            $payload.transcript_path = Join-Path $repo 'codex-transcript.jsonl'
        }
        $payload | ConvertTo-Json -Depth 5 -Compress
    }

    function Invoke-Hook([string] $Json, [bool] $TimeIt) {
        $result = Invoke-Child $hookArgs $Json $TimeIt
        if ($TimeIt) {
            if ($result.exitCode -ne 0) { throw "Hook failed ($($result.exitCode)): $($result.stderr)" }
            if ($result.stdout -ne '') { throw "Hook stdout must be empty for $Scenario sample $Index." }
            if ($result.stderr -ne '') { throw "Hook stderr must be empty for $Scenario sample ${Index}: $($result.stderr)" }
            return $result
        }
        if ($result -ne '') { throw "Untimed hook stdout must be empty for $Scenario sample $Index." }
    }

    function Get-Export([string] $Repository, [string] $SessionKey) {
        $arguments = @('export', '--session', $SessionKey, '--repo', $Repository)
        if ($SchemaVersion -eq 2) { $arguments += @('--settings', $settings) }
        Invoke-Child $arguments '' $false | ConvertFrom-Json
    }

    $timed = $null
    $recorded = $false
    $resultKinds = @()
    $comparisonClass = 'comparable'
    $verification = [ordered]@{ expectedWrites = 0; destination = $null; rowCount = 0; expectedEventTypes = @() }
    try {
        switch ($Scenario) {
            'startup' {
                $timed = Invoke-Child @('--build-info') '' $true
                if ($timed.exitCode -ne 0 -or $timed.stderr -ne '') { throw 'Build-info process failed.' }
                [void]($timed.stdout | ConvertFrom-Json)
            }
            'process-control' {
                $control = [Diagnostics.ProcessStartInfo]::new((Join-Path $env:SystemRoot 'System32/cmd.exe'))
                $control.UseShellExecute = $false
                $control.RedirectStandardInput = $true
                $control.RedirectStandardOutput = $true
                $control.RedirectStandardError = $true
                $control.ArgumentList.Add('/c'); $control.ArgumentList.Add('exit'); $control.ArgumentList.Add('0')
                $watch = [Diagnostics.Stopwatch]::StartNew()
                $process = [Diagnostics.Process]::Start($control)
                $stdoutTask = $process.StandardOutput.ReadToEndAsync(); $stderrTask = $process.StandardError.ReadToEndAsync()
                $process.StandardInput.Close()
                if (-not $process.WaitForExit(30000)) { $process.Kill($true); throw 'Empty process-control timed out.' }
                $stdout = $stdoutTask.GetAwaiter().GetResult(); $stderr = $stderrTask.GetAwaiter().GetResult(); $watch.Stop()
                if ($process.ExitCode -ne 0 -or $stdout -ne '' -or $stderr -ne '') { throw 'Empty process-control did not exit quietly.' }
                $timed = [pscustomobject]@{ milliseconds = [math]::Round($watch.Elapsed.TotalMilliseconds, 3); exitCode = 0; stdout = ''; stderr = ''; payloadBytes = 0 }
                $verification.destination = 'empty cmd.exe process launch control; not comparable to AgentTrace dispatch'
            }
            'skip' {
                $timed = Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $true
                if (Test-Path -LiteralPath (Join-Path $repo '.agenttrace')) { throw 'Quiet skip unexpectedly created the default store.' }
                $recorded = $false
                $verification.expectedWrites = 0
                $verification.destination = 'none: no adopted repository'
            }
            'session-start' {
                $timed = Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 1; $verification.destination = 'repository JSONL'
                $verification.expectedEventTypes = @('start')
            }
            'sqlite-first-use' {
                $timed = Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 1; $verification.destination = 'new SQLite database'
                $verification.expectedEventTypes = @('start')
            }
            'sqlite-session-start' {
                Invoke-Hook (New-HookPayload 'SessionStart' "seed-$session" $repo) $false
                $timed = Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 1; $verification.destination = 'existing SQLite database'
                $verification.expectedEventTypes = @('start')
            }
            'jsonl' {
                Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $false
                $timed = Invoke-Hook (New-HookPayload 'PreToolUse' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 1; $verification.destination = 'existing JSONL session'
                $verification.expectedEventTypes = @('start', 'command-start')
            }
            'sqlite' {
                Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $false
                $timed = Invoke-Hook (New-HookPayload 'PreToolUse' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 1; $verification.destination = 'existing SQLite session'
                $verification.expectedEventTypes = @('start', 'command-start')
            }
            'posttool' {
                Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $false
                Invoke-Hook (New-HookPayload 'PreToolUse' $session $repo) $false
                $timed = Invoke-Hook (New-HookPayload 'PostToolUse' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 1; $verification.destination = 'existing JSONL session'
                $verification.expectedEventTypes = @('start', 'command-start', 'command-end')
            }
            'sqlite-populated' {
                Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $false
                $seed = & $python.Source $seedScript $store $PopulatedRows
                if ($LASTEXITCODE -ne 0 -or [int]$seed -ne $PopulatedRows) { throw 'Could not create the requested SQLite population.' }
                $timed = Invoke-Hook (New-HookPayload 'PreToolUse' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 1; $verification.destination = 'existing SQLite database with synthetic population'
                $verification.expectedEventTypes = @('start', 'command-start')
                $verification.databaseRowsBeforeTimedAppend = $PopulatedRows + 1
            }
            'claude' {
                $runtime = 'claude'
                $hookArgs = @('ingest', 'claude'); if ($SchemaVersion -eq 2) { $hookArgs += @('--settings', $settings) }
                Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $false
                Invoke-Hook (New-HookPayload 'PreToolUse' $session $repo) $false
                $timed = Invoke-Hook (New-HookPayload 'PostToolUse' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 1; $verification.destination = 'existing JSONL Claude session'
                $verification.expectedEventTypes = @('start', 'command-start', 'command-end')
            }
            'changed-cwd' {
                Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $false
                $timed = Invoke-Hook (New-HookPayload 'PostToolUse' $session $other) $true
                $recorded = $true; $comparisonClass = 'non-equivalent-route-semantics'
                if ($SchemaVersion -eq 2) {
                    $verification.expectedWrites = 1; $verification.destination = 'bound origin JSONL; observed CWD in second adopted root'
                    $verification.expectedEventTypes = @('start', 'command-end')
                } else {
                    $verification.expectedWrites = 1; $verification.destination = 'observed second-root JSONL (M0053 per-callback routing)'
                    $verification.expectedEventTypes = @('command-end')
                }
            }
            'unknown-session' {
                $timed = Invoke-Hook (New-HookPayload 'PreToolUse' $unknownSession $other) $true
                $recorded = $SchemaVersion -eq 1
                $comparisonClass = 'non-equivalent-attribution-semantics'
                $verification.expectedWrites = if ($recorded) { 1 } else { 0 }
                $verification.destination = if ($recorded) { 'observed adopted root (M0053 attribution)' } else { 'none: unknown native session skips' }
                $verification.expectedEventTypes = if ($recorded) { @('command-start') } else { @() }
            }
            'codex-usage' {
                $transcript = Join-Path $repo 'codex-transcript.jsonl'
                [IO.File]::WriteAllText($transcript, '')
                Invoke-Hook (New-HookPayload 'SessionStart' $session $repo) $false
                $usage = @{ type = 'token_usage_record'; timestamp = '2026-12-14T08:00:00Z'; payload = @{ thread_id = $session; session_id = $session; turn_id = 'turn-1'; root_turn_id = 'turn-1'; response_id = "response-$Index"; model = 'gpt-model'; usage = @{ input_tokens = 100; cached_input_tokens = 20; cache_write_input_tokens = 5; output_tokens = 10; reasoning_output_tokens = 2; total_tokens = 110 } } } | ConvertTo-Json -Depth 5 -Compress
                [IO.File]::AppendAllText($transcript, $usage + "`n")
                $timed = Invoke-Hook (New-HookPayload 'SessionEnd' $session $repo) $true
                $recorded = $true; $verification.expectedWrites = 2; $verification.destination = 'existing JSONL session and token cursor'
                $verification.expectedEventTypes = @('start', 'stop', 'token-usage')
            }
        }

        if ($Scenario -in @('session-start', 'sqlite-first-use', 'sqlite-session-start', 'jsonl', 'sqlite', 'posttool', 'sqlite-populated', 'claude', 'changed-cwd', 'unknown-session', 'codex-usage')) {
            if ($Scenario -eq 'changed-cwd' -and $SchemaVersion -eq 1) {
                $originExport = Get-Export $repo "${runtime}:$session"
                $otherExport = Get-Export $other "${runtime}:$session"
                $events = @($otherExport.events)
                if ($originExport.events.Count -ne 1 -or $events.Count -ne 1 -or $events[0].type -ne 'command-end') { throw 'M0053 per-callback mismatch fixture did not write the expected event to the observed root.' }
            } elseif ($Scenario -eq 'changed-cwd') {
                $originExport = Get-Export $repo "${runtime}:$session"
                if ($originExport.events.Count -ne 2 -or $originExport.events[1].type -ne 'command-end' -or $originExport.events[1].cwdOutsideSessionRoot -ne $true) { throw 'Bound changed-CWD fixture did not retain the route and mismatch evidence.' }
                if (Test-Path -LiteralPath (Join-Path $other '.agenttrace')) { throw 'Changed-CWD candidate created a store at the observed root.' }
                $events = @($originExport.events)
            } elseif ($Scenario -eq 'unknown-session' -and $SchemaVersion -eq 2) {
                if (Test-Path -LiteralPath (Join-Path $other '.agenttrace')) { throw 'Unknown session created an orphan store.' }
                $routeHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("codex`n$unknownSession"))).ToLowerInvariant()
                $routeFile = Join-Path ($settings + '.routes') ($routeHash + '.json')
                if (Test-Path -LiteralPath $routeFile) { throw 'Unknown session unexpectedly created a route.' }
                $events = @()
            } elseif ($Scenario -eq 'unknown-session') {
                $export = Get-Export $other "codex:$unknownSession"
                $events = @($export.events)
            } else {
                $sessionKey = if ($Scenario -eq 'unknown-session') { "codex:$unknownSession" } else { "${runtime}:$session" }
                $export = Get-Export $repo $sessionKey
                $events = @($export.events)
            }
            $verification.rowCount = $events.Count
            $resultKinds = @($events | ForEach-Object type)
            if (($resultKinds -join ',') -cne (@($verification.expectedEventTypes) -join ',')) {
                throw "Expected event types '$($verification.expectedEventTypes -join ',')', found '$($resultKinds -join ',')'."
            }
            if ($Scenario -eq 'codex-usage' -and @($events | Where-Object type -eq 'token-usage').Count -ne 1) { throw 'Expected one eligible Codex usage record in the session export.' }
            if ($Scenario -eq 'sqlite-populated') {
                $count = & $python.Source -c "import sqlite3,sys; print(sqlite3.connect(sys.argv[1]).execute('SELECT count(*) FROM trace_events').fetchone()[0])" $store
                if ($LASTEXITCODE -ne 0 -or [int]$count -ne $PopulatedRows + 2) { throw 'Populated SQLite fixture row count or append result is incorrect.' }
                $verification.totalDatabaseRows = [int]$count
            }
            $verification.expectedEventTypes = $resultKinds
        }

        if ($Scenario -eq 'skip' -and $recorded) { throw 'Skip scenario unexpectedly recorded.' }
        if ($Scenario -eq 'unknown-session' -and $recorded -ne ($verification.rowCount -gt 0)) { throw 'Unknown-session result did not match the variant semantics.' }
        if ($Scenario -eq 'sqlite-populated') { $verification.databaseBytes = (Get-Item -LiteralPath $store).Length }
        if ($Measured) {
            return [pscustomobject]@{
                milliseconds = $timed.milliseconds; scenario = $Scenario; payloadBytes = $timed.payloadBytes
                exitCode = $timed.exitCode; recordedExpectedResult = $recorded; comparisonClass = $comparisonClass
                verification = $verification
            }
        }
    }
    finally {
        if (Test-Path -LiteralPath $repo) { Remove-Item -LiteralPath $repo -Recurse -Force }
        if (Test-Path -LiteralPath $other) { Remove-Item -LiteralPath $other -Recurse -Force }
    }
}

$samples = [Collections.Generic.List[object]]::new()
$first = Invoke-Sample -Index -1 -Measured $true
for ($i = 0; $i -lt $Count; $i++) { $samples.Add((Invoke-Sample -Index $i -Measured $true)) }
if ($Scenario -eq 'sqlite-populated' -and (Test-Path -LiteralPath $seedScript)) { Remove-Item -LiteralPath $seedScript -Force }
$times = @($samples | ForEach-Object milliseconds | Sort-Object)
$median = if ($times.Count % 2 -eq 0) { ($times[[int]($times.Count / 2) - 1] + $times[[int]($times.Count / 2)]) / 2.0 } else { $times[[int][math]::Floor($times.Count / 2)] }
$p95Index = [math]::Ceiling(0.95 * $times.Count) - 1
$sdkVersion = (& dotnet --version 2>$null).Trim()
$processor = $env:PROCESSOR_IDENTIFIER
try { $processor = (Get-CimInstance -ClassName Win32_Processor | Select-Object -First 1 -ExpandProperty Name) } catch { }
$result = [ordered]@{
    variant = $Variant; buildMode = $Variant; scenario = $Scenario; executable = $exe; count = $Count; failures = 0; timeouts = 0
    firstInvocationMilliseconds = $first.milliseconds
    medianMilliseconds = [math]::Round($median, 3)
    p95Milliseconds = $times[[int]$p95Index]; minMilliseconds = $times[0]; maxMilliseconds = $times[-1]
    medianMethod = if ($times.Count % 2 -eq 0) { 'mean-of-middle-two' } else { 'middle-sample' }
    p95Method = 'nearest-rank'; runtimeIdentifier = 'win-x64'; os = [Environment]::OSVersion.VersionString
    processor = $processor; logicalProcessors = [Environment]::ProcessorCount; sdkVersion = $sdkVersion
    schemaVersion = $SchemaVersion; populatedRows = if ($Scenario -eq 'sqlite-populated') { $PopulatedRows } else { 0 }
    payloadBytes = $samples[0].payloadBytes; samples = @($samples)
}
$jsonResult = $result | ConvertTo-Json -Depth 8
if ($Output) { [IO.File]::WriteAllText([IO.Path]::GetFullPath($Output), $jsonResult + [Environment]::NewLine) }
$jsonResult
