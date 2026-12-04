#requires -Version 7.0
<#
.SYNOPSIS
Real disposable deployment and dispatch smoke for the local workbench installation (M0038 VAL-01).

.DESCRIPTION
Builds two complete deployments from this checkout's committed source into a temporary installation root, then exercises the
real native launchers and published apphosts from a consumer directory whose path contains spaces. It covers complete
deployment identity, command dispatch, argument and stream forwarding, session pinning, activation and rollback, fail-closed
selection, corrupt and redirected candidates, concurrent activation, configuration refusals, a deliberately failed staged
deployment, a dirty-source refusal, stale-tool PATH collision and local-manifest risk diagnosis. Every change is process-local
or inside the temporary roots; no persistent environment, PATH, global tool, real installation or consumer repository is
touched. This is an exceptional distribution-boundary check, not a routine test or a release gate.
#>
[CmdletBinding()]
param([switch] $Help, [switch] $KeepTemporaryRoot)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: .\eng\deployment\smoke.ps1 [-KeepTemporaryRoot]'
    Write-Output 'Runs the disposable deployment boundary smoke. Builds two deployments (several minutes). Requires Git, PowerShell 7 and the .NET 11 SDK.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'Deployment.psm1') -Force
$source = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$deployScript = Join-Path $source 'eng/deploy.ps1'
$activateScript = Join-Path $source 'eng/activate.ps1'
$useScript = Join-Path $source 'eng/use.ps1'
$statusScript = Join-Path $source 'eng/status.ps1'
$pwsh = (Get-Process -Id $PID).Path
$base = Join-Path ([IO.Path]::GetTempPath()) ('workbench-m0038-smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$installation = Join-Path $base 'installation root'
$bin = Join-Path $installation 'bin'
$consumer = Join-Path $base 'consumer repo with spaces'
$stale = Join-Path $base 'stale tool directory'
$results = [System.Collections.Generic.List[object]]::new()

$savedHome = $env:WORKBENCH_HOME
$savedRevision = $env:WORKBENCH_REVISION
$savedPath = $env:PATH
$environmentOverrides = @{}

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

function Get-DispatchIdentity([string] $Tool) {
    # dotnet-autoformat and dotnet-hygiene dispatch through the SDK; agenttrace is invoked as its own command.
    $run = if ($Tool -eq 'agenttrace') { Invoke-SmokeChild -FilePath 'agenttrace' -Arguments @('--build-info') } else { Invoke-SmokeChild -FilePath 'dotnet' -Arguments @($Tool, '--build-info') }
    Assert-Smoke ($run.ExitCode -eq 0) "$Tool --build-info exited $($run.ExitCode): $($run.Stderr.Trim())"
    $run.Stdout | ConvertFrom-Json
}

function Get-DirectIdentity([string] $Apphost) {
    $run = Invoke-SmokeChild -FilePath $Apphost -Arguments @('--build-info')
    Assert-Smoke ($run.ExitCode -eq 0) "direct --build-info exited $($run.ExitCode)"
    $run.Stdout | ConvertFrom-Json
}

function Get-ActiveId { (Get-Content -LiteralPath (Join-Path $installation 'active.json') -Raw | ConvertFrom-Json).deploymentId }

function Copy-DeploymentAs([string] $SourceId, [string] $NewId) {
    $target = Join-Path $installation (Join-Path 'deployments' $NewId)
    Copy-Item -LiteralPath (Join-Path $installation (Join-Path 'deployments' $SourceId)) -Destination $target -Recurse
    $target
}

try {
    New-Item -ItemType Directory -Path $consumer -Force | Out-Null
    New-Item -ItemType Directory -Path $stale -Force | Out-Null
    $env:WORKBENCH_HOME = $installation
    # Process-local only: the configured bin directory is placed first for this smoke process and its children, as a shell would after eng/use.ps1.
    $env:PATH = "$bin;$savedPath"
    Remove-Item Env:\WORKBENCH_REVISION -ErrorAction SilentlyContinue

    Write-SmokeLine "Platform: $([Environment]::OSVersion.VersionString); PowerShell $($PSVersionTable.PSVersion); $((& dotnet --version) | Select-Object -First 1) SDK"
    Write-SmokeLine "Temporary root: $base"
    Write-SmokeLine "Commands: deploy, activate, use, status and the published apphosts; no real PATH, profile, global tool or consumer change."

    $identity = Get-WorkbenchSourceIdentity -SourceRoot $source
    $sha = $identity.Head

    Invoke-SmokeStep 'preflight: source checkout is clean and committed' {
        Assert-Smoke ($sha -match '^[0-9a-f]{40}$') 'HEAD is not a full SHA.'
        "HEAD $($sha.Substring(0,12))"
    }

    $deployA = $null
    Invoke-SmokeStep 'deploy A: complete deployment from an unrelated cwd, explicitly activated' {
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript, '-Activate')
        Assert-Smoke ($run.ExitCode -eq 0) "deploy exited $($run.ExitCode): $($run.Stderr.Trim())"
        $script:deployA = ([regex]::Match($run.Stdout, 'Deployment ID: (\S+)')).Groups[1].Value
        Assert-Smoke ($script:deployA -match '^[0-9a-f]{40}-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}$') 'no deployment ID was printed'
        Assert-Smoke ((Get-ActiveId) -ceq $script:deployA) 'active pointer does not name deployment A'
        $script:deployA
    }

    $deployB = $null
    Invoke-SmokeStep 'deploy B: second complete candidate from the same commit, not activated' {
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript)
        Assert-Smoke ($run.ExitCode -eq 0) "deploy exited $($run.ExitCode): $($run.Stderr.Trim())"
        $script:deployB = ([regex]::Match($run.Stdout, 'Deployment ID: (\S+)')).Groups[1].Value
        Assert-Smoke ($script:deployB -ne $script:deployA) 'the second deployment reused the first identifier'
        Assert-Smoke ((Get-ActiveId) -ceq $script:deployA) 'a candidate deployment changed the default'
        Assert-Smoke ($script:deployB.StartsWith($sha)) 'candidate identifier does not begin with the source commit'
        $script:deployB
    }

    Invoke-SmokeStep 'complete deployments verify all three apphosts with matching provenance' {
        $null = Test-WorkbenchDeployment -Root $installation -DeploymentId $script:deployA
        $null = Test-WorkbenchDeployment -Root $installation -DeploymentId $script:deployB
        "A and B each carry $sha and deployment identity in compiled build-info"
    }

    Invoke-SmokeStep 'dispatch: dotnet autoformat/hygiene and agenttrace resolve the active deployment from the consumer directory' {
        foreach ($tool in 'autoformat', 'hygiene', 'agenttrace') {
            $id = Get-DispatchIdentity $tool
            Assert-Smoke ($id.deploymentId -ceq $script:deployA) "$tool resolved $($id.deploymentId), not the active deployment"
            Assert-Smoke ($id.sourceRevision -ceq $sha) "$tool reports a different source commit"
            Assert-Smoke ($id.sourceState -ceq 'clean') "$tool does not report a clean verified source"
        }
        'autoformat, hygiene and agenttrace all report the active deployment'
    }

    Invoke-SmokeStep 'dispatch agrees with the direct apphost and the scalar version' {
        $dispatched = Get-DispatchIdentity 'hygiene'
        $direct = Get-DirectIdentity (Join-Path $installation 'bin\dotnet-hygiene.exe')
        Assert-Smoke ((ConvertTo-Json $dispatched -Compress) -ceq (ConvertTo-Json $direct -Compress)) 'dispatched and direct build-info differ'
        $scalar = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('hygiene', '--version')
        Assert-Smoke ($scalar.ExitCode -eq 0 -and $scalar.Stdout.Trim() -ceq $dispatched.version) "scalar --version '$($scalar.Stdout.Trim())' differs from build-info version"
        "version $($dispatched.version)"
    }

    Invoke-SmokeStep 'forwarding: exact skill bytes, spaced relative arguments, working directory and exit code' {
        $dispatched = Invoke-SmokeChild -FilePath 'agenttrace' -Arguments @('skill', 'show')
        $direct = Invoke-SmokeChild -FilePath (Join-Path $installation 'bin\agenttrace.exe') -Arguments @('skill', 'show')
        Assert-Smoke ($dispatched.ExitCode -eq 0 -and $dispatched.Stdout -ceq $direct.Stdout) 'dispatched skill output differs from the direct apphost'
        $sync = Invoke-SmokeChild -FilePath 'agenttrace' -Arguments @('skill', 'sync', '--target', '.agents/skills with space')
        Assert-Smoke ($sync.ExitCode -eq 0) "skill sync exited $($sync.ExitCode): $($sync.Stderr.Trim())"
        Assert-Smoke (Test-Path -LiteralPath (Join-Path $consumer '.agents\skills with space\dotnet-agenttrace\SKILL.md')) 'skill was not written beneath the relative cwd-resolved target'
        $invalid = Invoke-SmokeChild -FilePath 'agenttrace' -Arguments @('--no-such-option')
        $invalidDirect = Invoke-SmokeChild -FilePath (Join-Path $installation 'bin\agenttrace.exe') -Arguments @('--no-such-option')
        Assert-Smoke ($invalid.ExitCode -ne 0 -and $invalid.ExitCode -eq $invalidDirect.ExitCode) 'invalid invocation did not keep the product exit code'
        "skill bytes identical; invalid invocation exit $($invalid.ExitCode) preserved"
    }

    Invoke-SmokeStep 'status: healthy selection and no PATH conflict for the configured bin' {
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $statusScript)
        Assert-Smoke ($run.ExitCode -eq 0) "status exited $($run.ExitCode): $($run.Stdout.Trim()) $($run.Stderr.Trim())"
        Assert-Smoke ($run.Stdout -match 'Status: healthy') 'status did not report healthy'
        'status healthy'
    }

    Invoke-SmokeStep 'pinning: pinned process keeps its revision while activation moves, independent process follows, rollback restores' {
        $pinSession = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-Command', "& '$useScript' | Out-Null; & '$activateScript' -Revision '$($script:deployB)' | Out-Null; `$env:WORKBENCH_REVISION; dotnet autoformat --build-info") -Environment @{}
        Assert-Smoke ($pinSession.ExitCode -eq 0) "pinned session exited $($pinSession.ExitCode): $($pinSession.Stderr.Trim())"
        $lines = @($pinSession.Stdout -split "`r?`n" | Where-Object { $_ -ne '' })
        Assert-Smoke ($lines[0] -ceq $script:deployA) 'the session pin did not name the previously active deployment'
        Assert-Smoke ((Get-ActiveId) -ceq $script:deployB) 'activation of B did not change the shared default'
        $independent = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('autoformat', '--build-info') -Environment @{ WORKBENCH_REVISION = $null }
        Assert-Smoke ($independent.ExitCode -eq 0) "independent child exited $($independent.ExitCode)"
        Assert-Smoke (($independent.Stdout | ConvertFrom-Json).deploymentId -ceq $script:deployB) 'an unpinned independent process did not follow the new activation'
        $rollback = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $activateScript, '-Revision', $script:deployA)
        Assert-Smoke ($rollback.ExitCode -eq 0) 'rollback activation failed'
        $afterRollback = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('autoformat', '--build-info') -Environment @{ WORKBENCH_REVISION = $null }
        Assert-Smoke (($afterRollback.Stdout | ConvertFrom-Json).deploymentId -ceq $script:deployA) 'rollback did not restore the previous deployment'
        'pin held A during activation of B; independent process followed B; rollback to A verified'
    }

    Invoke-SmokeStep 'fail closed: invalid or missing override never invokes another binary' {
        $invalid = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('hygiene', '--build-info') -Environment @{ WORKBENCH_REVISION = 'not-a-deployment' }
        Assert-Smoke ($invalid.ExitCode -eq 70 -and [string]::IsNullOrWhiteSpace($invalid.Stdout) -and $invalid.Stderr -match 'WORKBENCH_REVISION') "invalid override gave exit $($invalid.ExitCode)"
        $missing = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('hygiene', '--build-info') -Environment @{ WORKBENCH_REVISION = ('0' * 40) + '-20990101T000000Z-00000000' }
        Assert-Smoke ($missing.ExitCode -eq 70 -and [string]::IsNullOrWhiteSpace($missing.Stdout)) "missing override gave exit $($missing.ExitCode)"
        'invalid and missing overrides exit 70 with no product output'
    }

    Invoke-SmokeStep 'corrupt candidate: activation refused and the prior default stays usable' {
        $corrupt = $sha + '-20990101T000000Z-deadbeef'
        $null = Copy-DeploymentAs -SourceId $script:deployA -NewId $corrupt
        Remove-Item -LiteralPath (Join-Path $installation "deployments\$corrupt\hygiene\DotNetAiCodeHygiene.Cli.exe") -Force
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $activateScript, '-Revision', $corrupt)
        Assert-Smoke ($run.ExitCode -ne 0) 'activation of an incomplete deployment succeeded'
        Assert-Smoke ((Get-ActiveId) -ceq $script:deployA) 'a refused activation changed the pointer'
        $still = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('autoformat', '--build-info') -Environment @{ WORKBENCH_REVISION = $null }
        Assert-Smoke (($still.Stdout | ConvertFrom-Json).deploymentId -ceq $script:deployA) 'prior default is not usable after the refused activation'
        'incomplete candidate refused; prior default A still resolves'
    }

    Invoke-SmokeStep 'path guard: traversal in a manifest and a junction redirection are refused before any launch' {
        $traversal = $sha + '-20990101T000000Z-cafe0001'
        $null = Copy-DeploymentAs -SourceId $script:deployA -NewId $traversal
        $manifestPath = Join-Path $installation "deployments\$traversal\manifest.json"
        $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        $manifest.products.hygiene = '..\..\bin\dotnet-hygiene.exe'
        [IO.File]::WriteAllText($manifestPath, (ConvertTo-Json -InputObject $manifest -Depth 6), [Text.UTF8Encoding]::new($false))
        $run = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('hygiene', '--build-info') -Environment @{ WORKBENCH_REVISION = $traversal }
        Assert-Smoke ($run.ExitCode -eq 70 -and [string]::IsNullOrWhiteSpace($run.Stdout) -and -not [string]::IsNullOrWhiteSpace($run.Stderr)) "traversal gave exit $($run.ExitCode) with stdout '$($run.Stdout.Trim())'"
        $junction = $sha + '-20990101T000000Z-cafe0002'
        $link = Join-Path $installation "deployments\$junction"
        $made = & cmd.exe /c "mklink /J `"$link`" `"$(Join-Path $installation "deployments\$($script:deployA)")`""
        Assert-Smoke (Test-Path -LiteralPath $link) "junction was not created: $made"
        $redirected = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('hygiene', '--build-info') -Environment @{ WORKBENCH_REVISION = $junction }
        Assert-Smoke ($redirected.ExitCode -eq 70 -and $redirected.Stderr -match 'junction') "junction gave exit $($redirected.ExitCode)"
        $activateJunction = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $activateScript, '-Revision', $junction)
        Assert-Smoke ($activateJunction.ExitCode -ne 0 -and (Get-ActiveId) -ceq $script:deployA) 'activation followed a junction'
        'traversal and junction candidates refused; the pointer did not move'
    }

    Invoke-SmokeStep 'concurrent activation: readers only ever see a complete old or new pointer' {
        $loops = 4
        $writers = foreach ($id in $script:deployA, $script:deployB) {
            $command = "for (`$i = 0; `$i -lt $loops; `$i++) { & '$activateScript' -Revision '$id' | Out-Null; if (`$LASTEXITCODE -ne 0) { exit 9 } }"
            $errorFile = Join-Path $base ("writer-" + [guid]::NewGuid().ToString('N').Substring(0, 6) + '.err')
            $outputFile = [IO.Path]::ChangeExtension($errorFile, '.out')
            $process = Start-Process -FilePath $pwsh -ArgumentList @('-NoProfile', '-Command', $command) -PassThru -WindowStyle Hidden -RedirectStandardError $errorFile -RedirectStandardOutput $outputFile
            [pscustomobject]@{ Process = $process; ErrorFile = $errorFile }
        }
        $pointer = Join-Path $installation 'active.json'
        $observations = 0; $torn = 0; $transient = 0
        while (@($writers | Where-Object { -not $_.Process.HasExited }).Count -gt 0) {
            try {
                $parsed = [IO.File]::ReadAllText($pointer) | ConvertFrom-Json
                if ($parsed.deploymentId -notin @($script:deployA, $script:deployB)) { $torn++ }
                $observations++
            }
            catch [IO.IOException] { $transient++ }
            catch { $torn++ }
        }
        $writerCodes = @($writers | ForEach-Object { $_.Process.ExitCode })
        $writerErrors = @($writers | ForEach-Object { (Get-Content -LiteralPath $_.ErrorFile -Raw -ErrorAction SilentlyContinue) } | Where-Object { $_ })
        # Restore the default before asserting, so a failed assertion cannot leave later checks on the wrong deployment.
        $null = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $activateScript, '-Revision', $script:deployA)
        Assert-Smoke ($torn -eq 0) "$torn readers observed a torn or unrecognized pointer"
        Assert-Smoke (@($writerCodes | Where-Object { $_ -ne 0 }).Count -eq 0) "concurrent activation exited $($writerCodes -join ','): $(($writerErrors -join ' | ').Trim())"
        "$observations readable reads and $transient transient sharing collisions during concurrent writers; no torn pointer"
    }

    Invoke-SmokeStep 'configuration: refused without WORKBENCH_HOME, with a relative path, an unrelated root, or a source overlap' {
        $none = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript) -Environment @{ WORKBENCH_HOME = $null }
        Assert-Smoke ($none.ExitCode -ne 0 -and $none.Stderr -match 'WORKBENCH_HOME is not set') 'unset WORKBENCH_HOME was not refused'
        $relative = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript) -Environment @{ WORKBENCH_HOME = 'relative\root' }
        Assert-Smoke ($relative.ExitCode -ne 0 -and $relative.Stderr -match 'absolute') 'relative WORKBENCH_HOME was not refused'
        $unrelated = Join-Path $base 'unrelated root'
        New-Item -ItemType Directory -Path $unrelated -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $unrelated 'keep.txt') -Value 'not a workbench'
        $foreign = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript) -Environment @{ WORKBENCH_HOME = $unrelated }
        Assert-Smoke ($foreign.ExitCode -ne 0 -and $foreign.Stderr -match 'no workbench ownership marker') 'an unrelated non-empty root was not refused'
        Assert-Smoke (-not (Test-Path -LiteralPath (Join-Path $unrelated 'bin'))) 'an unrelated root was modified'
        $overlap = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript) -Environment @{ WORKBENCH_HOME = (Join-Path $source 'artifacts\smoke-overlap') }
        Assert-Smoke ($overlap.ExitCode -ne 0 -and $overlap.Stderr -match 'overlap') 'an overlapping source root was not refused'
        'four configuration failures refused before any build'
    }

    Invoke-SmokeStep 'source: a dirty tracked or untracked source checkout is refused before any build' {
        $dirty = Join-Path $source 'eng/deployment/smoke-untracked-probe.tmp'
        Set-Content -LiteralPath $dirty -Value 'probe'
        try {
            $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript)
            Assert-Smoke ($run.ExitCode -ne 0 -and $run.Stderr -match 'uncommitted or untracked') "dirty source gave exit $($run.ExitCode)"
        } finally { Remove-Item -LiteralPath $dirty -Force -ErrorAction SilentlyContinue }
        'untracked source refused; nothing built'
    }

    Invoke-SmokeStep 'staged failure: a complete staged build that fails publication leaves no deployment and keeps the default' {
        $before = @(Get-ChildItem -LiteralPath (Join-Path $installation 'deployments') -Directory | ForEach-Object Name)
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $deployScript, '-Activate', '-SmokeFailBeforePublication')
        Assert-Smoke ($run.ExitCode -ne 0 -and $run.Stderr -match 'Injected publication failure') "staged failure gave exit $($run.ExitCode)"
        $after = @(Get-ChildItem -LiteralPath (Join-Path $installation 'deployments') -Directory | ForEach-Object Name)
        Assert-Smoke (($after -join ',') -ceq ($before -join ',')) 'a failed staged deployment was published'
        Assert-Smoke (@(Get-ChildItem -LiteralPath (Join-Path $installation 'staging') -Directory).Count -eq 0) 'the failed staging directory was not cleaned up'
        Assert-Smoke ((Get-ActiveId) -ceq $script:deployA) 'a failed staged deployment changed the default'
        'no published deployment, staging cleaned, default still A'
    }

    Invoke-SmokeStep 'stale tool: a same-named earlier PATH executable is diagnosed, a later one is not a conflict' {
        $hygieneDeployment = Join-Path $installation "deployments\$($script:deployB)\hygiene"
        Copy-Item -Path (Join-Path $hygieneDeployment '*') -Destination $stale -Recurse -Force
        Rename-Item -LiteralPath (Join-Path $stale 'DotNetAiCodeHygiene.Cli.exe') -NewName 'dotnet-hygiene.exe' -Force
        $earlier = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $statusScript) -Environment @{ PATH = "$stale;$bin;$savedPath" }
        Assert-Smoke ($earlier.ExitCode -eq 1 -and $earlier.Stdout -match 'CONFLICT') 'the shadowing earlier executable was not reported as a conflict'
        $earlierDispatch = Invoke-SmokeChild -FilePath 'dotnet' -Arguments @('hygiene', '--build-info') -Environment @{ PATH = "$stale;$bin;$savedPath" }
        Assert-Smoke ($earlierDispatch.Stdout -match $script:deployB) 'the earlier PATH executable was not the one dispatched (proves the collision)'
        $later = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $statusScript) -Environment @{ PATH = "$bin;$stale;$savedPath" }
        Assert-Smoke ($later.ExitCode -eq 0 -and $later.Stdout -match 'also found') 'a later same-named executable was not listed without conflict'
        'earlier stale executable diagnosed as CONFLICT and dispatched; later one listed only'
    }

    Invoke-SmokeStep 'manifest risk: an ancestor dotnet tool manifest listing a workbench package is reported, not modified' {
        $manifestDirectory = Join-Path $base '.config'
        New-Item -ItemType Directory -Path $manifestDirectory -Force | Out-Null
        $manifestFile = Join-Path $manifestDirectory 'dotnet-tools.json'
        [IO.File]::WriteAllText($manifestFile, '{"version":1,"isRoot":true,"tools":{"dotnetaicodehygiene.tool":{"version":"0.12.0","commands":["dotnet-hygiene"]}}}', [Text.UTF8Encoding]::new($false))
        $before = (Get-FileHash -LiteralPath $manifestFile -Algorithm SHA256).Hash
        $run = Invoke-SmokeChild -FilePath $pwsh -Arguments @('-NoProfile', '-File', $statusScript)
        Assert-Smoke ($run.Stdout -match 'RISK:.*dotnetaicodehygiene') 'the ancestor manifest risk was not reported'
        Assert-Smoke ((Get-FileHash -LiteralPath $manifestFile -Algorithm SHA256).Hash -eq $before) 'status modified an ancestor manifest'
        'risk reported; manifest unchanged'
    }

    Invoke-SmokeStep 'session scope: this process leaves no persistent or PATH state behind' {
        $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
        Assert-Smoke (-not ($userPath -like "*$bin*")) 'the user PATH contains the temporary bin directory'
        'no persistent environment change'
    }
}
finally {
    $env:WORKBENCH_HOME = $savedHome
    $env:WORKBENCH_REVISION = $savedRevision
    $env:PATH = $savedPath
    if (-not $KeepTemporaryRoot -and (Test-Path -LiteralPath $base)) {
        Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$failed = @($results | Where-Object { $_.Result -eq 'FAIL' })
Write-SmokeLine ''
Write-SmokeLine "Deployment smoke: $($results.Count - $failed.Count) passed, $($failed.Count) failed."
if ($failed.Count -gt 0) { throw "Deployment smoke failed: $($failed.Check -join '; ')" }
