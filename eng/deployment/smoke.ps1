#requires -Version 7.0
<#
.SYNOPSIS
Focused disposable Windows deployment check for the local workbench installation (M0038 VAL-01.1, amendment A2).

.DESCRIPTION
Deploys the committed source as the first deployment (A) into a temporary installation root, then deploys a second candidate (B)
from a separate clean Git worktree at the same commit. It verifies that the installed launcher is reused unchanged, pins A and
activates B, and resolves unpinned work to B and, after rollback, to A. From a consumer directory whose path contains spaces it
compares PATH-dispatched AgentTrace output and an invalid-command exit code with the published AgentTrace apphost under
deployments/A, runs the relative spaced-path skill sync, and confirms status reports a missing expected PATH command as
attention required. Every change is process-local or inside the temporary roots; the worktree is removed afterwards. It does not
repeat the earlier negative, concurrency or Ctrl+C checks, which are historical evidence.
#>
[CmdletBinding()]
param([switch] $Help, [switch] $KeepTemporaryRoot)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\deployment\smoke.ps1 [-KeepTemporaryRoot]'
    Write-Output 'Runs the focused A2 deployment check: two deployments (A and a worktree candidate B), launcher reuse, pinning, forwarding and status. Requires Git, PowerShell 7 and the .NET 11 SDK; builds two deployments.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'Deployment.psm1') -Force
$source = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$deployScript = Join-Path $source 'eng/deploy.ps1'
$activateScript = Join-Path $source 'eng/activate.ps1'
$useScript = Join-Path $source 'eng/use.ps1'
$statusScript = Join-Path $source 'eng/status.ps1'
$pwsh = (Get-Process -Id $PID).Path
$base = Join-Path ([IO.Path]::GetTempPath()) ('workbench-m0038-a2-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$installation = Join-Path $base 'installation root'
$bin = Join-Path $installation 'bin'
$consumer = Join-Path $base 'consumer repo with spaces'
$worktree = Join-Path $base 'hotfix worktree with spaces'
$results = [System.Collections.Generic.List[object]]::new()
$launcherNames = @('DotNetAiWorkbench.Launcher.dll', 'DotNetAiWorkbench.Launcher.runtimeconfig.json', 'DotNetAiWorkbench.Launcher.deps.json', 'dotnet-autoformat.exe', 'dotnet-hygiene.exe', 'agenttrace.exe')

$savedHome = $env:WORKBENCH_HOME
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

function Get-ActiveId { (Get-Content -LiteralPath (Join-Path $installation 'active.json') -Raw | ConvertFrom-Json).deploymentId }

function Get-LauncherFingerprint {
    ($launcherNames | ForEach-Object { "$_=" + (Get-FileHash -LiteralPath (Join-Path $bin $_) -Algorithm SHA256).Hash }) -join ';'
}

function Get-ManifestApphost([string] $DeploymentId, [string] $Product) {
    $manifest = Get-Content -LiteralPath (Join-Path $installation "deployments\$DeploymentId\manifest.json") -Raw | ConvertFrom-Json
    Join-Path $installation (Join-Path "deployments\$DeploymentId" $manifest.products.$Product)
}

function Get-DeployedId([string] $Output) { ([regex]::Match($Output, 'Deployment ID: (\S+)')).Groups[1].Value }

try {
    New-Item -ItemType Directory -Path $consumer -Force | Out-Null
    $env:WORKBENCH_HOME = $installation
    # Process-local only: the configured bin directory leads this smoke process and its children, as after eng/use.ps1 in a shell.
    $env:PATH = "$bin;$savedPath"
    Remove-Item Env:\WORKBENCH_REVISION -ErrorAction SilentlyContinue

    Write-SmokeLine "Platform: $([Environment]::OSVersion.VersionString); PowerShell $($PSVersionTable.PSVersion); SDK $((& dotnet --version) | Select-Object -First 1)"
    Write-SmokeLine "Temporary root: $base"

    $sha = (Get-WorkbenchSourceIdentity -SourceRoot $source).Head
    $deployA = $null; $deployB = $null; $launcherAfterA = $null

    Invoke-SmokeStep 'preflight: committed clean source checkout' {
        Assert-Smoke ($sha -match '^[0-9a-f]{40}$') 'HEAD is not a full SHA.'
        "HEAD $($sha.Substring(0, 12))"
    }

    Invoke-SmokeStep 'deploy A: fresh root publishes the launcher once and activates A from an unrelated cwd' {
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript, '-Activate')
        Assert-Smoke ($run.ExitCode -eq 0) "deploy exited $($run.ExitCode): $($run.Stderr.Trim())"
        Assert-Smoke ($run.Stdout -match 'Launcher: installed') 'the fresh root did not install the launcher'
        $script:deployA = Get-DeployedId $run.Stdout
        Assert-Smoke ($script:deployA -match '^[0-9a-f]{40}-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}$') 'no deployment ID was printed'
        Assert-Smoke ((Get-ActiveId) -ceq $script:deployA) 'active pointer does not name deployment A'
        $script:launcherAfterA = Get-LauncherFingerprint
        $script:deployA
    }

    Invoke-SmokeStep 'worktree: a separate clean Git worktree at the same commit' {
        $add = Invoke-SmokeChild -FilePath 'git' -Arguments @('-C', $source, 'worktree', 'add', '--detach', $worktree, $sha) -WorkingDirectory $source
        Assert-Smoke ($add.ExitCode -eq 0) "worktree add exited $($add.ExitCode): $($add.Stderr.Trim())"
        $status = Invoke-SmokeChild -FilePath 'git' -Arguments @('-C', $worktree, 'status', '--porcelain=v1', '--untracked-files=all') -WorkingDirectory $worktree
        Assert-Smoke ([string]::IsNullOrWhiteSpace($status.Stdout)) 'the hotfix worktree is not clean'
        "worktree at $($sha.Substring(0, 12)), clean"
    }

    Invoke-SmokeStep 'deploy B: candidate from the hotfix worktree, not activated; launcher reused unchanged; A stays the default' {
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', (Join-Path $worktree 'eng/deploy.ps1'))
        Assert-Smoke ($run.ExitCode -eq 0) "worktree deploy exited $($run.ExitCode): $($run.Stderr.Trim())"
        Assert-Smoke ($run.Stdout -match 'Launcher: already-installed') 'the compatible launcher was not reused'
        $script:deployB = Get-DeployedId $run.Stdout
        Assert-Smoke ($script:deployB -ne $script:deployA) 'the candidate reused deployment A''s identifier'
        Assert-Smoke ((Get-ActiveId) -ceq $script:deployA) 'a candidate deployment changed the default'
        Assert-Smoke ((Get-LauncherFingerprint) -ceq $script:launcherAfterA) 'the installed launcher files changed during the second deployment'
        foreach ($product in 'autoformat', 'hygiene', 'agenttrace') {
            $info = Invoke-SmokeChild -FilePath (Get-ManifestApphost $script:deployB $product) -Arguments @('--build-info')
            Assert-Smoke ($info.ExitCode -eq 0) "$product build-info exited $($info.ExitCode)"
            $json = $info.Stdout | ConvertFrom-Json
            Assert-Smoke ($json.deploymentId -ceq $script:deployB -and $json.sourceRevision -ceq $sha) "$product build-info does not identify deployment B and the commit"
        }
        "B $($script:deployB.Substring(0, 12))... differs from A; all three products identify B and $($sha.Substring(0, 12)); launcher files unchanged; A remains the default"
    }

    Invoke-SmokeStep 'pinning: pinned child parses as A during activation of B; unpinned resolves B; rollback restores A' {
        $pinned = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-Command', "& '$useScript' | Out-Null; & '$activateScript' -Revision '$($script:deployB)' | Out-Null; dotnet autoformat --build-info")
        Assert-Smoke ($pinned.ExitCode -eq 0) "pinned child exited $($pinned.ExitCode): $($pinned.Stderr.Trim())"
        Assert-Smoke (($pinned.Stdout | ConvertFrom-Json).deploymentId -ceq $script:deployA) 'the pinned child did not resolve deployment A'
        Assert-Smoke ((Get-ActiveId) -ceq $script:deployB) 'activation of B did not change the shared default'
        $unpinned = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('autoformat', '--build-info') -Environment @{ WORKBENCH_REVISION = $null }
        Assert-Smoke (($unpinned.Stdout | ConvertFrom-Json).deploymentId -ceq $script:deployB) 'an unpinned independent process did not resolve B'
        $rollback = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $activateScript, '-Revision', $script:deployA)
        Assert-Smoke ($rollback.ExitCode -eq 0) "rollback exited $($rollback.ExitCode): $($rollback.Stderr.Trim())"
        $afterRollback = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('autoformat', '--build-info') -Environment @{ WORKBENCH_REVISION = $null }
        Assert-Smoke (($afterRollback.Stdout | ConvertFrom-Json).deploymentId -ceq $script:deployA) 'rollback did not restore A'
        'pin held A; unpinned resolved B; rollback restored A'
    }

    Invoke-SmokeStep 'forwarding: PATH-dispatched AgentTrace matches the published apphost under deployments/A; spaced relative skill sync; invalid exit preserved' {
        $direct = Get-ManifestApphost $script:deployA 'agenttrace'
        $dispatched = Invoke-SmokeChild -FilePath 'agenttrace' -Arguments @('skill', 'show')
        $directRun = Invoke-SmokeChild -FilePath $direct -Arguments @('skill', 'show')
        Assert-Smoke ($dispatched.ExitCode -eq 0 -and $dispatched.Stdout -ceq $directRun.Stdout) 'PATH-dispatched skill output differs from the published AgentTrace apphost'
        $sync = Invoke-SmokeChild -FilePath 'agenttrace' -Arguments @('skill', 'sync', '--target', '.agents/skills with space')
        Assert-Smoke ($sync.ExitCode -eq 0) "skill sync exited $($sync.ExitCode): $($sync.Stderr.Trim())"
        Assert-Smoke (Test-Path -LiteralPath (Join-Path $consumer '.agents\skills with space\dotnet-agenttrace\SKILL.md')) 'skill was not written beneath the relative cwd-resolved target'
        $invalid = Invoke-SmokeChild -FilePath 'agenttrace' -Arguments @('--no-such-option')
        $invalidDirect = Invoke-SmokeChild -FilePath $direct -Arguments @('--no-such-option')
        Assert-Smoke ($invalid.ExitCode -ne 0 -and $invalid.ExitCode -eq $invalidDirect.ExitCode) 'invalid invocation did not keep the product exit code'
        "skill output identical; spaced skill sync written; invalid exit $($invalid.ExitCode) preserved"
    }

    Invoke-SmokeStep 'status: a missing expected PATH command is attention required, not healthy' {
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $statusScript) -Environment @{ PATH = $consumer }
        Assert-Smoke ($run.ExitCode -ne 0) "status exited $($run.ExitCode) with the expected command absent"
        Assert-Smoke ($run.Stdout -match 'attention required' -and $run.Stdout -notmatch 'Status: healthy') 'status did not report attention required'
        'status exited nonzero with attention required'
    }
}
finally {
    if (Test-Path -LiteralPath $worktree) {
        $null = Invoke-SmokeChild -FilePath 'git' -Arguments @('-C', $source, 'worktree', 'remove', '--force', $worktree) -WorkingDirectory $source
        $null = Invoke-SmokeChild -FilePath 'git' -Arguments @('-C', $source, 'worktree', 'prune') -WorkingDirectory $source
    }
    $env:WORKBENCH_HOME = $savedHome
    $env:WORKBENCH_REVISION = $savedRevision
    $env:PATH = $savedPath
    if (-not $KeepTemporaryRoot -and (Test-Path -LiteralPath $base)) {
        Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$failed = @($results | Where-Object { $_.Result -eq 'FAIL' })
Write-SmokeLine ''
Write-SmokeLine "Focused deployment check: $($results.Count - $failed.Count) passed, $($failed.Count) failed."
if ($failed.Count -gt 0) { throw "Focused deployment check failed: $($failed.Check -join '; ')" }
