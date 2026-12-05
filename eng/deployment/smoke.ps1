#requires -Version 7.0
<#
.SYNOPSIS
Focused disposable Windows check of the two-channel local workbench deployment (M0039 VAL-01).

.DESCRIPTION
Run once from the clean committed checkout, in PowerShell 7 with the installed .NET 11 SDK, inside a fresh temporary root whose
consumer directory path contains spaces. WORKBENCH_HOME, WORKBENCH_DEV and PATH are process-local; no user environment or real
installation is changed. It verifies, in order: a protocol-1 root is refused before any build and is left unchanged; a fresh
root installs the protocol-2 launcher once and selects the default channel, and WORKBENCH_DEV=1 in the deploy process does not
change that target; the unselected development channel is absent and WORKBENCH_DEV=1 then fails with exit 70 and no product
output; the status report is healthy with the default effective; deploy -Dev updates only dev.json and reuses the launcher;
the three PATH-dispatched products identify the channel their selector names, and invalid selectors exit 70; status reports
both channels in both modes; and the embedded skills carry the default-channel and AgentTrace direct-use wording. Forwarding,
metrics and cancellation behavior are reused from earlier evidence and are not repeated here.
#>
[CmdletBinding()]
param([switch] $Help, [switch] $KeepTemporaryRoot)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\deployment\smoke.ps1 [-KeepTemporaryRoot]'
    Write-Output 'Runs the focused M0039 two-channel deployment check in a disposable root: protocol-1 refusal, default and development deployment, selector behavior, PATH identity, status and skill wording. Requires Git, PowerShell 7 and the .NET 11 SDK; builds two deployments.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'Deployment.psm1') -Force
$source = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$deployScript = Join-Path $source 'eng/deploy.ps1'
$statusScript = Join-Path $source 'eng/status.ps1'
$pwsh = (Get-Process -Id $PID).Path
$base = Join-Path ([IO.Path]::GetTempPath()) ('workbench-m0039-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$installation = Join-Path $base 'installation root'
$bin = Join-Path $installation 'bin'
$consumer = Join-Path $base 'consumer repo with spaces'
$protocolOne = Join-Path $base 'protocol one root'
$results = [System.Collections.Generic.List[object]]::new()
$launcherNames = @('DotNetAiWorkbench.Launcher.dll', 'DotNetAiWorkbench.Launcher.runtimeconfig.json', 'DotNetAiWorkbench.Launcher.deps.json', 'dotnet-autoformat.exe', 'dotnet-hygiene.exe', 'agenttrace.exe')
# PATH command names of the three products, dispatched through the configured bin directory.
$commands = @('dotnet-autoformat', 'dotnet-hygiene', 'agenttrace')

$savedHome = $env:WORKBENCH_HOME
$savedDev = $env:WORKBENCH_DEV
$savedRevision = $env:WORKBENCH_REVISION
$savedPath = $env:PATH

function Write-SmokeLine([string] $Text) { Write-Host $Text }

function Invoke-SmokeChild {
    <# Runs one child process with its own working directory and environment overrides (null removes a variable). #>
    param(
        [Parameter(Mandatory)][string] $FilePath,
        [Parameter(Mandatory)][string[]] $Arguments,
        [string] $WorkingDirectory = $consumer,
        [hashtable] $Environment = @{}
    )
    $start = [Diagnostics.ProcessStartInfo]::new($FilePath)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.WorkingDirectory = $WorkingDirectory
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    foreach ($key in $Environment.Keys) {
        if ($null -eq $Environment[$key]) { $null = $start.Environment.Remove($key) } else { $start.Environment[$key] = [string]$Environment[$key] }
    }
    $process = [Diagnostics.Process]::Start($start)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    [pscustomobject]@{ ExitCode = $process.ExitCode; Stdout = $stdout.Result; Stderr = $stderr.Result }
}

function Invoke-SmokeStep {
    param([Parameter(Mandatory)][string] $Name, [Parameter(Mandatory)][scriptblock] $Body)
    try {
        $detail = & $Body
        $results.Add([pscustomobject]@{ Check = $Name; Result = 'PASS'; Detail = [string]$detail })
        Write-SmokeLine "PASS  $Name$(if ($detail) { " -- $detail" })"
    }
    catch {
        $results.Add([pscustomobject]@{ Check = $Name; Result = 'FAIL'; Detail = $_.Exception.Message })
        Write-SmokeLine "FAIL  $Name -- $($_.Exception.Message)"
    }
}

function Assert-Smoke([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

function Write-SmokeFile([string] $Path, [string] $Text) { [IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($false)) }

function Get-PointerId([string] $FileName) {
    $pointer = Join-Path $installation $FileName
    if (-not (Test-Path -LiteralPath $pointer -PathType Leaf)) { return $null }
    [string](Get-Content -LiteralPath $pointer -Raw | ConvertFrom-Json).deploymentId
}

function Get-LauncherFingerprint {
    ($launcherNames | ForEach-Object { "$_=" + (Get-FileHash -LiteralPath (Join-Path $bin $_) -Algorithm SHA256).Hash }) -join ';'
}

function Get-DeployedId([string] $Output) { ([regex]::Match($Output, 'Deployment ID: (\S+)')).Groups[1].Value }

function Invoke-ProductBuildInfo {
    <# Runs one PATH-dispatched product's --build-info with the given selector environment. #>
    param([Parameter(Mandatory)][string] $Command, [hashtable] $Environment = @{})
    $run = Invoke-SmokeChild -FilePath $Command -Arguments @('--build-info') -Environment $Environment
    $json = $null
    if ($run.ExitCode -eq 0) { $json = $run.Stdout | ConvertFrom-Json }
    [pscustomobject]@{ ExitCode = $run.ExitCode; Stdout = $run.Stdout; Stderr = $run.Stderr; Json = $json }
}

function Assert-ChannelIdentity {
    <# Every product, dispatched through PATH under the selector, must identify the expected deployment and the source commit. #>
    param([Parameter(Mandatory)][string] $Expected, [Parameter(Mandatory)][hashtable] $Environment, [Parameter(Mandatory)][string] $Label)
    foreach ($command in $commands) {
        $info = Invoke-ProductBuildInfo -Command $command -Environment $Environment
        Assert-Smoke ($info.ExitCode -eq 0) "$command --build-info exited $($info.ExitCode) for the $Label selection: $($info.Stderr.Trim())"
        Assert-Smoke ($info.Json.deploymentId -ceq $Expected) "$command reported '$($info.Json.deploymentId)' rather than the $Label deployment $Expected"
        Assert-Smoke ($info.Json.sourceRevision -ceq $script:sha -and $info.Json.sourceState -ceq 'clean') "$command does not identify the committed source for the $Label selection"
    }
}

try {
    New-Item -ItemType Directory -Path $consumer -Force | Out-Null
    $env:WORKBENCH_HOME = $installation
    # Process-local only: the configured bin directory leads this smoke process and its children, as after a PATH update in a shell.
    $env:PATH = "$bin;$savedPath"
    Remove-Item Env:\WORKBENCH_REVISION, Env:\WORKBENCH_DEV -ErrorAction SilentlyContinue

    Write-SmokeLine "Platform: $([Environment]::OSVersion.VersionString); PowerShell $($PSVersionTable.PSVersion); SDK $((& dotnet --version) | Select-Object -First 1)"
    Write-SmokeLine "Temporary root: $base"

    $script:sha = (Get-WorkbenchSourceIdentity -SourceRoot $source).Head
    $script:defaultId = $null
    $script:devId = $null

    Invoke-SmokeStep 'preflight: committed clean source checkout' {
        Assert-Smoke ($script:sha -match '^[0-9a-f]{40}$') 'HEAD is not a full SHA.'
        "HEAD $($script:sha.Substring(0, 12))"
    }

    Invoke-SmokeStep 'refusal: a protocol-1 root is rejected before any build; its marker and sentinel are unchanged and nothing is created' {
        New-Item -ItemType Directory -Path $protocolOne | Out-Null
        $marker = Join-Path $protocolOne 'workbench-installation.json'
        $sentinel = Join-Path $protocolOne 'sentinel.txt'
        Write-SmokeFile $marker '{"schemaVersion":1,"owner":"DotNetAiWorkbench","kind":"local-installation"}'
        Write-SmokeFile $sentinel 'sentinel'
        $markerBefore = (Get-FileHash -LiteralPath $marker -Algorithm SHA256).Hash
        $sentinelBefore = (Get-FileHash -LiteralPath $sentinel -Algorithm SHA256).Hash
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript) -Environment @{ WORKBENCH_HOME = $protocolOne }
        Assert-Smoke ($run.ExitCode -ne 0) 'deploy accepted a protocol-1 root'
        Assert-Smoke ($run.Stderr -match 'protocol 1' -and $run.Stderr -match 'new absent or empty') 'the refusal did not give the fresh-root migration instruction'
        Assert-Smoke ((Get-FileHash -LiteralPath $marker -Algorithm SHA256).Hash -ceq $markerBefore) 'the protocol-1 marker changed'
        Assert-Smoke ((Get-FileHash -LiteralPath $sentinel -Algorithm SHA256).Hash -ceq $sentinelBefore) 'the sentinel changed'
        $entries = @(Get-ChildItem -LiteralPath $protocolOne -Force | ForEach-Object { $_.Name } | Sort-Object)
        Assert-Smoke (($entries -join ',') -ceq 'sentinel.txt,workbench-installation.json') 'the protocol-1 root gained entries (bin or deployments)'
        "exit $($run.ExitCode); migration diagnostic; marker and sentinel unchanged; no bin or deployments"
    }

    Invoke-SmokeStep 'deploy default: fresh root installs the protocol-2 launcher once, updates only active.json and ignores WORKBENCH_DEV in the deploy process' {
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript) -Environment @{ WORKBENCH_DEV = '1' }
        Assert-Smoke ($run.ExitCode -eq 0) "deploy exited $($run.ExitCode): $($run.Stderr.Trim())"
        Assert-Smoke ($run.Stdout -match 'Channel: default') 'deploy did not report the default channel'
        Assert-Smoke ($run.Stdout -match 'Launcher: installed') 'the fresh root did not install the launcher'
        $script:defaultId = Get-DeployedId $run.Stdout
        Assert-Smoke ($script:defaultId -match '^[0-9a-f]{40}-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}$') 'no deployment ID was printed'
        Assert-Smoke ((Get-PointerId 'active.json') -ceq $script:defaultId) 'active.json does not select the new default deployment'
        Assert-Smoke (-not (Test-Path -LiteralPath (Join-Path $installation 'dev.json'))) 'deploy without -Dev created dev.json'
        $marker = Get-Content -LiteralPath (Join-Path $installation 'workbench-installation.json') -Raw | ConvertFrom-Json
        Assert-Smoke ($marker.schemaVersion -eq 2 -and $marker.owner -ceq 'DotNetAiWorkbench') 'the new root does not carry the protocol-2 ownership marker'
        $script:launcherAfterDefault = Get-LauncherFingerprint
        $script:defaultId
    }

    Invoke-SmokeStep 'default channel: unset and 0 select the default; the three products report one identity and one version' {
        $versions = @()
        foreach ($command in $commands) {
            $info = Invoke-ProductBuildInfo -Command $command -Environment @{ WORKBENCH_DEV = $null }
            Assert-Smoke ($info.ExitCode -eq 0) "$command --build-info exited $($info.ExitCode): $($info.Stderr.Trim())"
            Assert-Smoke ($info.Json.deploymentId -ceq $script:defaultId -and $info.Json.sourceRevision -ceq $script:sha -and $info.Json.sourceState -ceq 'clean') "$command does not identify the default deployment"
            $versions += $info.Json.version
        }
        Assert-Smoke (@($versions | Select-Object -Unique).Count -eq 1) 'the three products report different versions'
        $zero = Invoke-ProductBuildInfo -Command 'agenttrace' -Environment @{ WORKBENCH_DEV = '0' }
        Assert-Smoke ($zero.ExitCode -eq 0 -and $zero.Json.deploymentId -ceq $script:defaultId) 'WORKBENCH_DEV=0 did not select the default'
        "all three report $($script:defaultId) and version $($versions[0]); WORKBENCH_DEV=0 selects the default"
    }

    Invoke-SmokeStep 'absent development: WORKBENCH_DEV=1 exits 70 with a deploy -Dev instruction and no product output, with no fallback to the default' {
        $run = Invoke-SmokeChild -FilePath 'dotnet-autoformat' -Arguments @('--build-info') -Environment @{ WORKBENCH_DEV = '1' }
        Assert-Smoke ($run.ExitCode -eq 70) "the absent development channel exited $($run.ExitCode), not 70"
        Assert-Smoke ([string]::IsNullOrWhiteSpace($run.Stdout)) 'a product wrote to stdout for an absent channel'
        Assert-Smoke ($run.Stderr -match 'eng/deploy\.ps1 -Dev') 'stderr does not point to deploy -Dev'
        'exit 70; stderr names deploy -Dev; no product output'
    }

    Invoke-SmokeStep 'status (unset selector): healthy with the default effective and the unselected development channel absent' {
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $statusScript) -Environment @{ WORKBENCH_DEV = $null }
        Assert-Smoke ($run.ExitCode -eq 0) "status exited $($run.ExitCode): $($run.Stdout.Trim())"
        Assert-Smoke ($run.Stdout.Contains('Status: healthy.')) 'status is not healthy with the default selected'
        Assert-Smoke ($run.Stdout.Contains('Development channel (dev.json): absent')) 'status did not report the development channel as absent'
        Assert-Smoke ($run.Stdout.Contains("Effective channel: default ($($script:defaultId))")) 'status did not report the default as effective'
        'healthy; development absent is normal; default effective'
    }

    Invoke-SmokeStep 'deploy development: dev.json selects a new deployment, active.json is unchanged and the installed launcher is reused unchanged' {
        $defaultBefore = Get-PointerId 'active.json'
        $launcherBefore = Get-LauncherFingerprint
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript, '-Dev') -Environment @{ WORKBENCH_DEV = $null }
        Assert-Smoke ($run.ExitCode -eq 0) "deploy -Dev exited $($run.ExitCode): $($run.Stderr.Trim())"
        Assert-Smoke ($run.Stdout -match 'Channel: development') 'deploy -Dev did not report the development channel'
        Assert-Smoke ($run.Stdout -match 'Launcher: already-installed') 'deploy -Dev did not reuse the installed launcher'
        $script:devId = Get-DeployedId $run.Stdout
        Assert-Smoke ($script:devId -ne $script:defaultId) 'the development deployment reused the default identifier'
        Assert-Smoke ((Get-PointerId 'dev.json') -ceq $script:devId) 'dev.json does not select the development deployment'
        Assert-Smoke ((Get-PointerId 'active.json') -ceq $defaultBefore) 'deploy -Dev changed the default channel'
        Assert-Smoke ((Get-LauncherFingerprint) -ceq $launcherBefore) 'the installed launcher files changed during deploy -Dev'
        "development $($script:devId.Substring(0, 12))... differs from the default; dev.json selects it; active.json and launcher files unchanged"
    }

    Invoke-SmokeStep 'development channel: WORKBENCH_DEV=1 selects the development identity in every product; unset and 0 keep the default; an invalid selector exits 70' {
        Assert-ChannelIdentity -Expected $script:devId -Environment @{ WORKBENCH_DEV = '1' } -Label 'development'
        Assert-ChannelIdentity -Expected $script:defaultId -Environment @{ WORKBENCH_DEV = $null } -Label 'default'
        $zero = Invoke-ProductBuildInfo -Command 'agenttrace' -Environment @{ WORKBENCH_DEV = '0' }
        Assert-Smoke ($zero.ExitCode -eq 0 -and $zero.Json.deploymentId -ceq $script:defaultId) 'WORKBENCH_DEV=0 did not keep the default after deploy -Dev'
        $invalid = Invoke-SmokeChild -FilePath 'dotnet-autoformat' -Arguments @('--build-info') -Environment @{ WORKBENCH_DEV = 'yes' }
        Assert-Smoke ($invalid.ExitCode -eq 70) "an invalid selector exited $($invalid.ExitCode), not 70"
        Assert-Smoke ([string]::IsNullOrWhiteSpace($invalid.Stdout)) 'a product wrote to stdout for an invalid selector'
        Assert-Smoke ($invalid.Stderr -match 'WORKBENCH_DEV') 'stderr does not name the invalid selector'
        "all three identify $($script:devId.Substring(0, 12))... under 1 and the default under unset; 0 selects default; 'yes' exits 70 with no output"
    }

    Invoke-SmokeStep 'status: both fixed channels and the effective selection in normal and development modes' {
        $normal = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $statusScript) -Environment @{ WORKBENCH_DEV = $null }
        Assert-Smoke ($normal.ExitCode -eq 0 -and $normal.Stdout.Contains('Status: healthy.')) "normal status exited $($normal.ExitCode) without healthy"
        Assert-Smoke ($normal.Stdout.Contains("Default channel (active.json): $($script:defaultId)")) 'normal status omits the default identity'
        Assert-Smoke ($normal.Stdout.Contains("Development channel (dev.json): $($script:devId)")) 'normal status omits the development identity'
        Assert-Smoke ($normal.Stdout.Contains("Effective channel: default ($($script:defaultId))")) 'normal status does not show the default as effective'
        $development = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $statusScript) -Environment @{ WORKBENCH_DEV = '1' }
        Assert-Smoke ($development.ExitCode -eq 0 -and $development.Stdout.Contains('Status: healthy.')) "development status exited $($development.ExitCode) without healthy"
        Assert-Smoke ($development.Stdout.Contains("Effective channel: development ($($script:devId))")) 'development status does not show the development channel as effective'
        'both identities reported; default effective unset, development effective with WORKBENCH_DEV=1'
    }

    Invoke-SmokeStep 'skills: the three embedded skills state default-channel use; the AgentTrace skill requires direct use and excludes integration code and recorder calls' {
        foreach ($command in $commands) {
            $show = Invoke-SmokeChild -FilePath $command -Arguments @('skill', 'show')
            Assert-Smoke ($show.ExitCode -eq 0) "$command skill show exited $($show.ExitCode)"
            Assert-Smoke ($show.Stdout.Contains('Ordinary work uses the installed default; no version selection is required.')) "$command skill omits the default-channel wording"
        }
        $agent = Invoke-SmokeChild -FilePath 'agenttrace' -Arguments @('skill', 'show')
        Assert-Smoke ($agent.Stdout.Contains('Use this existing CLI directly while carrying out your agent session.')) 'the AgentTrace skill omits the direct-use requirement'
        Assert-Smoke ($agent.Stdout.Contains('Do not create tracing scripts, wrappers, hooks, instrumentation or dependencies.')) 'the AgentTrace skill does not exclude integration code'
        Assert-Smoke ($agent.Stdout.Contains("Do not trace the recorder's own calls.")) 'the AgentTrace skill does not exclude recorder calls'
        'three skills state the default channel; AgentTrace skill requires direct use, excludes integration code and recorder calls'
    }
}
finally {
    $env:WORKBENCH_HOME = $savedHome
    $env:WORKBENCH_DEV = $savedDev
    $env:WORKBENCH_REVISION = $savedRevision
    $env:PATH = $savedPath
    if (-not $KeepTemporaryRoot -and (Test-Path -LiteralPath $base)) {
        Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$failed = @($results | Where-Object { $_.Result -eq 'FAIL' })
Write-SmokeLine ''
Write-SmokeLine "Focused two-channel deployment check: $($results.Count - $failed.Count) passed, $($failed.Count) failed."
if ($failed.Count -gt 0) { throw "Focused two-channel deployment check failed: $($failed.Check -join '; ')" }
