#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [Parameter(Mandatory)][string] $WorkDirectory,
    [Parameter(Mandatory)][string] $Variant,
    [ValidateSet('startup', 'skip', 'session-start', 'sqlite-first-use', 'jsonl', 'sqlite', 'codex-usage')][string] $Scenario = 'jsonl',
    [ValidateRange(1, 200)][int] $Count = 20,
    [ValidateSet(1, 2)][int] $SchemaVersion = 2,
    [string] $Output
)
$ErrorActionPreference = 'Stop'

$exe = [IO.Path]::GetFullPath($Executable)
$work = [IO.Path]::GetFullPath($WorkDirectory)
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Executable does not exist: $exe" }
New-Item -ItemType Directory -Path $work -Force | Out-Null

function Invoke-Sample {
    param([int] $Index, [bool] $Measured)
    $name = ('{0}-{1:D4}-{2}' -f $Variant, $Index, [guid]::NewGuid().ToString('N').Substring(0, 8))
    $repo = Join-Path $work $name
    $settings = Join-Path $repo 'operator-settings.json'
    $store = Join-Path $repo 'trace.db'
    New-Item -ItemType Directory -Path (Join-Path $repo '.git') -Force | Out-Null
    if ($Scenario -notin @('skip', 'startup')) { [IO.File]::WriteAllText((Join-Path $repo '.gitignore'), ".agenttrace/`n") }
    if ($Scenario -in @('sqlite', 'sqlite-first-use')) {
        if ($SchemaVersion -eq 1) {
            [IO.File]::WriteAllText((Join-Path $repo '.agenttrace.json'), (@{ schemaVersion = 1; storage = @{ provider = 'sqlite'; path = $store } } | ConvertTo-Json -Depth 4))
        } else {
            [IO.File]::WriteAllText($settings, (@{ schemaVersion = 2; storageLocations = @{ benchmark = $store } } | ConvertTo-Json -Depth 4))
            [IO.File]::WriteAllText((Join-Path $repo '.agenttrace.json'), (@{ schemaVersion = 2; storage = @{ provider = 'sqlite'; identifier = 'benchmark' }; capture = @{ commandCapture = 'fingerprint' } } | ConvertTo-Json -Depth 4))
        }
    }
    $session = "bench-$Variant-$Index"
    $local = Join-Path $repo 'local-app-data'
    New-Item -ItemType Directory -Path $local -Force | Out-Null
    function Invoke-Child([string[]] $Arguments, [string] $InputJson, [bool] $TimeIt) {
        $start = [Diagnostics.ProcessStartInfo]::new($exe)
        $start.UseShellExecute = $false
        $start.RedirectStandardInput = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.WorkingDirectory = $repo
        $start.Environment['LOCALAPPDATA'] = $local
        foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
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
        if ($process.ExitCode -ne 0 -or $stderr -ne '') { throw "Invalid process result ($($process.ExitCode)): $stderr" }
        if ($TimeIt) { return [pscustomobject]@{ milliseconds = [math]::Round($watch.Elapsed.TotalMilliseconds, 3); stdout = $stdout; payloadBytes = [Text.Encoding]::UTF8.GetByteCount($InputJson) } }
        return $stdout
    }
    $hookArgs = @('ingest', 'codex')
    if ($SchemaVersion -eq 2) { $hookArgs += @('--settings', $settings) }
    $timed = if ($Scenario -eq 'startup') {
        Invoke-Child @('--build-info') '' $true
    } elseif ($Scenario -in @('jsonl', 'sqlite', 'codex-usage')) {
        $transcript = Join-Path $repo 'codex-transcript.jsonl'
        [IO.File]::WriteAllText($transcript, '')
        $startPayload = @{ session_id = $session; cwd = $repo; hook_event_name = 'SessionStart'; transcript_path = $transcript } | ConvertTo-Json -Compress
        [void](Invoke-Child $hookArgs $startPayload $false)
        if ($Scenario -eq 'codex-usage') {
            $usage = @{ type = 'token_usage_record'; timestamp = '2026-12-14T08:00:00Z'; payload = @{ thread_id = $session; session_id = $session; turn_id = 'turn-1'; root_turn_id = 'turn-1'; response_id = "response-$Index"; model = 'gpt-model'; usage = @{ input_tokens = 100; cached_input_tokens = 20; cache_write_input_tokens = 5; output_tokens = 10; reasoning_output_tokens = 2; total_tokens = 110 } } } | ConvertTo-Json -Depth 5 -Compress
            [IO.File]::AppendAllText($transcript, $usage + "`n")
            $endPayload = @{ session_id = $session; cwd = $repo; hook_event_name = 'SessionEnd'; transcript_path = $transcript } | ConvertTo-Json -Compress
            Invoke-Child $hookArgs $endPayload $true
        } else {
            $toolPayload = @{ session_id = $session; cwd = $repo; hook_event_name = 'PreToolUse'; tool_name = 'Bash'; tool_use_id = "call-$Index"; tool_input = @{ command = 'git status --short' } } | ConvertTo-Json -Compress
            Invoke-Child $hookArgs $toolPayload $true
        }
    } else {
        $startPayload = @{ session_id = $session; cwd = $repo; hook_event_name = 'SessionStart' } | ConvertTo-Json -Compress
        Invoke-Child $hookArgs $startPayload $true
    }
    if ($timed.stdout -ne '') {
        if ($Scenario -eq 'startup') { [void]($timed.stdout | ConvertFrom-Json) }
        else { throw "Hook stdout must be empty for $Scenario sample $Index." }
    }
    $wrote = if ($Scenario -eq 'startup') { $true } elseif ($Scenario -in @('sqlite', 'sqlite-first-use')) { Test-Path -LiteralPath $store -PathType Leaf } elseif ($Scenario -in @('jsonl', 'session-start', 'codex-usage')) { (Get-ChildItem -LiteralPath (Join-Path $repo '.agenttrace/sessions') -Filter '*.jsonl' -ErrorAction SilentlyContinue | Measure-Object).Count -gt 0 } else { -not (Test-Path -LiteralPath (Join-Path $repo '.agenttrace')) }
    if (-not $wrote) { throw "Expected storage outcome was not produced by $Scenario sample $Index." }
    if ($Scenario -in @('session-start', 'sqlite-first-use', 'jsonl', 'sqlite', 'codex-usage')) {
        $exportArgs = @('export', '--session', "codex:$session", '--repo', $repo)
        if ($SchemaVersion -eq 2) { $exportArgs += @('--settings', $settings) }
        $export = Invoke-Child $exportArgs '' $false | ConvertFrom-Json
        $expectedCount = if ($Scenario -in @('session-start', 'sqlite-first-use')) { 1 } elseif ($Scenario -eq 'codex-usage') { 3 } else { 2 }
        if ($export.events.Count -ne $expectedCount) { throw "Expected $expectedCount stored event(s), found $($export.events.Count)." }
        if ($Scenario -eq 'codex-usage' -and @($export.events | Where-Object type -eq 'token-usage').Count -ne 1) { throw 'Expected one eligible Codex usage record in the session export.' }
    }
    if ($Measured) { [pscustomobject]@{ milliseconds = $timed.milliseconds; scenario = $Scenario; payloadBytes = $timed.payloadBytes; wroteExpectedResult = $true } }
    Remove-Item -LiteralPath $repo -Recurse -Force
}

$samples = [Collections.Generic.List[object]]::new()
$first = Invoke-Sample -Index -1 -Measured $true
for ($i = 0; $i -lt $Count; $i++) { $samples.Add((Invoke-Sample -Index $i -Measured $true)) }
$times = @($samples | ForEach-Object milliseconds | Sort-Object)
$p95Index = [math]::Ceiling(0.95 * $times.Count) - 1
$sdkVersion = (& dotnet --version 2>$null).Trim()
$processor = $env:PROCESSOR_IDENTIFIER
try { $processor = (Get-CimInstance -ClassName Win32_Processor | Select-Object -First 1 -ExpandProperty Name) } catch { }
$result = [ordered]@{
    variant = $Variant; buildMode = $Variant; scenario = $Scenario; executable = $exe; count = $Count
    firstInvocationMilliseconds = $first.milliseconds
    medianMilliseconds = $times[[int][math]::Floor($times.Count / 2)]
    p95Milliseconds = $times[[int]$p95Index]; minMilliseconds = $times[0]; maxMilliseconds = $times[-1]
    p95Method = 'nearest-rank'; runtimeIdentifier = 'win-x64'; os = [Environment]::OSVersion.VersionString
    processor = $processor; logicalProcessors = [Environment]::ProcessorCount; sdkVersion = $sdkVersion
    schemaVersion = $SchemaVersion; payloadBytes = $samples[0].payloadBytes; samples = @($samples)
}
$jsonResult = $result | ConvertTo-Json -Depth 6
if ($Output) { [IO.File]::WriteAllText([IO.Path]::GetFullPath($Output), $jsonResult + [Environment]::NewLine) }
$jsonResult
