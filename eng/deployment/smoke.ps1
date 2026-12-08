#requires -Version 7.0
<#
.SYNOPSIS
Bounded disposable smoke for the direct installation of the two active products (M0049 A3).

.DESCRIPTION
Runs against this checkout's clean committed source with an owned temporary base that holds a consumer directory whose path contains
spaces, a settings file and an installation root. PATH and the environment are process-local. Exactly one real publish of each product
happens per channel (default, then development). Replacement, restoration, staging and refusal behavior are proven with cheap copies of
already verified output and a fault seam, never with extra builds. No Hygiene or launcher file, channel pointer or manifest is used.
#>
[CmdletBinding()]
param([switch] $KeepTemporaryRoot, [switch] $Help)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: pwsh -NoProfile -File eng/deployment/smoke.ps1 [-KeepTemporaryRoot]'
    Write-Output 'Bounded disposable smoke: setup, one real publish per channel, PATH and build identity, stale environment selectors,'
    Write-Output 'dev isolation, same-channel replacement, failed staging and replacement, refusals, status and PATH shadowing.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'Deployment.psm1') -Force
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$base = Join-Path ([IO.Path]::GetTempPath()) ('workbench direct smoke ' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$consumer = Join-Path $base 'consumer with spaces'
$settings = Join-Path $base 'settings with spaces/setup.json'
$root = Join-Path $base 'install root'
$otherRoot = Join-Path $base 'other root'
$originalPath = $env:PATH
$timings = [ordered]@{}

function Assert-Smoke {
    param([bool] $Condition, [string] $Name)
    if (-not $Condition) { throw "SMOKE FAILED: $Name" }
    Write-Output "PASS $Name"
}

function Get-Fingerprint {
    <# Sorted relative path and SHA-256 of every file: proves a directory's bytes are unchanged. #>
    param([Parameter(Mandatory)][string] $Directory)
    if (-not (Test-Path -LiteralPath $Directory)) { return '<absent>' }
    @(Get-ChildItem -LiteralPath $Directory -Recurse -File -Force | ForEach-Object {
        [IO.Path]::GetRelativePath($Directory, $_.FullName) + '|' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
    } | Sort-Object) -join "`n"
}

function Invoke-Pwsh {
    <# A child PowerShell running one repository entrypoint, with its output and exit status captured. #>
    param([Parameter(Mandatory)][string[]] $Arguments)
    $pwshPath = (Get-Process -Id $PID).Path
    Invoke-WorkbenchProcess -FilePath $pwshPath -Arguments (@('-NoProfile', '-File') + $Arguments)
}

try {
    $source = Get-WorkbenchSourceIdentity -SourceRoot $sourceRoot
    New-Item -ItemType Directory -Path $consumer -Force | Out-Null
    New-Item -ItemType Directory -Path (Split-Path -Parent $settings) -Force | Out-Null
    $products = @(Get-WorkbenchProducts -SourceRoot $sourceRoot)
    $defaultDirectory = Join-Path $root 'default'
    $devDirectory = Join-Path $root 'dev'
    $defaultAgentTrace = Join-Path $defaultDirectory 'agenttrace.exe'

    Write-Output '== Refusals without building'
    $volume = [IO.Path]::GetPathRoot($base).TrimEnd('\')
    $refusedVolume = $false; try { Assert-WorkbenchRootUsable -Root $volume -SourceRoot $sourceRoot } catch { $refusedVolume = $_.Exception.Message -match 'volume root' }
    Assert-Smoke $refusedVolume 'a volume root is refused as the installation root'
    $refusedOverlap = $false; try { Assert-WorkbenchRootUsable -Root (Join-Path $sourceRoot 'inside-source') -SourceRoot $sourceRoot } catch { $refusedOverlap = $_.Exception.Message -match 'inside the source checkout' }
    Assert-Smoke $refusedOverlap 'an installation root inside the source checkout is refused'

    Write-Output '== Setup saves the root and deploys nothing'
    $setup = Invoke-Pwsh @((Join-Path $sourceRoot 'eng/setup.ps1'), '-InstallationRoot', $root, '-SettingsPath', $settings)
    Assert-Smoke ($setup.ExitCode -eq 0 -and (Test-Path -LiteralPath $root -PathType Container)) 'setup saves the installation root'
    Assert-Smoke (-not (Test-Path -LiteralPath $defaultDirectory) -and -not (Test-Path -LiteralPath $devDirectory)) 'setup creates no channel directory'

    Write-Output '== Real default publish (one publish per product)'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $deployDefault = Invoke-Pwsh @((Join-Path $sourceRoot 'eng/deploy.ps1'), '-SettingsPath', $settings)
    $timings['default publish'] = [math]::Round($watch.Elapsed.TotalSeconds, 1)
    Assert-Smoke ($deployDefault.ExitCode -eq 0 -and $deployDefault.Stdout -match 'Channel: default') 'default deploy succeeds from the saved setup'
    $defaultFiles = @(Get-ChildItem -LiteralPath $defaultDirectory -File | ForEach-Object Name)
    $expectedDefault = @('dotnet-autoformat.exe', 'agenttrace.exe', 'DotNetAiWorkbench.Autoformat.Cli.dll', 'DotNetAiWorkbench.AgentTrace.Cli.dll')
    $missingDefault = @($expectedDefault | Where-Object { $_ -notin $defaultFiles })
    Assert-Smoke ($missingDefault.Count -eq 0) 'default holds both command apphosts and their managed assemblies'
    Assert-Smoke (@($defaultFiles | Where-Object { $_ -match 'Hygiene|Launcher|dotnet-hygiene' }).Count -eq 0) 'default holds no Hygiene or launcher files'
    Assert-Smoke (@(Get-ChildItem -LiteralPath $root -Force | Where-Object { $_.Name -in 'active.json', 'dev.json', 'manifest.json', 'bin', 'deployments' }).Count -eq 0) 'no pointer, manifest or legacy state is created'

    $defaultIdentity = Get-WorkbenchBuildInfo -Apphost $defaultAgentTrace
    Assert-WorkbenchBuildInfo -Info $defaultIdentity -Key 'agenttrace' -DeploymentId $defaultIdentity.deploymentId -Sha $source.Head
    Write-Output "Default build identity: deployment $($defaultIdentity.deploymentId), source $($defaultIdentity.sourceRevision), state $($defaultIdentity.sourceState)"

    Write-Output '== PATH resolution from a consumer directory (process-local PATH)'
    $env:PATH = "$defaultDirectory;$originalPath"
    try {
        Push-Location $consumer
        try {
            # The operator may already have another agenttrace on PATH; the default directory is first, so the first match must be the default apphost.
            $firstAgentTrace = (Get-Command agenttrace -CommandType Application | Select-Object -First 1).Source
            Assert-Smoke ([string]::Equals($firstAgentTrace, $defaultAgentTrace, [StringComparison]::OrdinalIgnoreCase)) 'agenttrace resolves to the real default apphost on PATH'
            $onPath = Invoke-WorkbenchProcess -FilePath 'agenttrace' -Arguments @('--build-info')
            Assert-Smoke ($onPath.ExitCode -eq 0 -and ($onPath.Stdout | ConvertFrom-Json).deploymentId -ceq $defaultIdentity.deploymentId) 'agenttrace --build-info through PATH reports the default deployment'
            $dotnetAutoformat = Invoke-WorkbenchProcess -FilePath 'dotnet' -Arguments @('autoformat', '--build-info')
            $autoformatIdentity = $dotnetAutoformat.Stdout | ConvertFrom-Json
            Assert-Smoke ($dotnetAutoformat.ExitCode -eq 0 -and $autoformatIdentity.tool -ceq 'autoformat' -and $autoformatIdentity.deploymentId -ceq $defaultIdentity.deploymentId) 'dotnet autoformat --build-info resolves the default apphost through PATH'
            # Not $help: the script's [switch] $Help parameter is the same variable, case-insensitively.
            $helpProbe = Invoke-WorkbenchProcess -FilePath 'dotnet' -Arguments @('autoformat', '--help')
            Assert-Smoke ($helpProbe.ExitCode -eq 0 -and $helpProbe.Stdout.Length -gt 0) 'dotnet autoformat --help runs with arguments from the consumer directory'

            $stale = @{ WORKBENCH_HOME = 'C:\stale'; WORKBENCH_DEV = '1'; WORKBENCH_REVISION = ('0' * 40) + '-20000101T000000Z-00000000'; AGENTTRACE_SESSION = 'stale' }
            $withStale = Invoke-WorkbenchProcess -FilePath $defaultAgentTrace -Arguments @('--build-info') -Environment $stale
            Assert-Smoke ($withStale.ExitCode -eq 0 -and ($withStale.Stdout | ConvertFrom-Json).deploymentId -ceq $defaultIdentity.deploymentId) 'stale Workbench environment selectors have no effect'
            $retired = Invoke-WorkbenchProcess -FilePath $defaultAgentTrace -Arguments @('--workbench-dev', '--build-info')
            Assert-Smoke ($retired.ExitCode -ne 0) 'the retired --workbench-dev selector fails as an ordinary unknown argument'
        }
        finally { Pop-Location }
    }
    finally { $env:PATH = $originalPath }

    Write-Output '== Development publish leaves the default directory byte-identical'
    $beforeDev = Get-Fingerprint -Directory $defaultDirectory
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $deployDev = Invoke-Pwsh @((Join-Path $sourceRoot 'eng/deploy.ps1'), '-Dev', '-SettingsPath', $settings)
    $timings['development publish'] = [math]::Round($watch.Elapsed.TotalSeconds, 1)
    Assert-Smoke ($deployDev.ExitCode -eq 0 -and $deployDev.Stdout -match 'Channel: development') 'development deploy succeeds'
    Assert-Smoke ((Get-Fingerprint -Directory $defaultDirectory) -ceq $beforeDev) 'development deploy leaves default bytes unchanged'
    $devIdentity = Get-WorkbenchBuildInfo -Apphost (Join-Path $devDirectory 'dotnet-autoformat.exe')
    Assert-Smoke ($devIdentity.tool -ceq 'autoformat' -and $devIdentity.deploymentId -cne $defaultIdentity.deploymentId) 'the development apphost runs from its full path with its own deployment identity'
    Push-Location $consumer
    try {
        $devHelp = Invoke-WorkbenchProcess -FilePath (Join-Path $devDirectory 'agenttrace.exe') -Arguments @('--help')
        Assert-Smoke ($devHelp.ExitCode -eq 0) 'the development agenttrace runs from a consumer directory by its full path'
    }
    finally { Pop-Location }

    Write-Output '== Replacement, restoration, staging and refusal (cheap copies, no rebuild)'
    $beforeDevReplace = Get-Fingerprint -Directory $devDirectory
    $replaceStaging = Join-Path $root '.staging-smoke-replace'
    Copy-Item -LiteralPath $defaultDirectory -Destination $replaceStaging -Recurse
    Set-Content -LiteralPath (Join-Path $defaultDirectory 'stale-marker.txt') -Value 'stale' -Encoding utf8
    $replaced = Install-WorkbenchChannelDirectory -Root $root -DirectoryName 'default' -Staging $replaceStaging
    Assert-Smoke ($replaced.Replaced -and -not (Test-Path -LiteralPath (Join-Path $defaultDirectory 'stale-marker.txt'))) 'same-channel replacement removes a deliberately added stale file'
    Assert-Smoke ((Get-Fingerprint -Directory $defaultDirectory) -ceq $beforeDev) 'the replaced default directory matches the verified output'
    Assert-Smoke ((Get-Fingerprint -Directory $devDirectory) -ceq $beforeDevReplace) 'the development directory is untouched by default replacement'
    Assert-Smoke (@(Get-ChildItem -LiteralPath $root -Force | Where-Object Name -like '.previous-*').Count -eq 0) 'the aside copy is deleted after success'

    $restoreStaging = Join-Path $root '.staging-smoke-restore'
    Copy-Item -LiteralPath $defaultDirectory -Destination $restoreStaging -Recurse
    Set-Content -LiteralPath (Join-Path $defaultDirectory 'restore-marker.txt') -Value 'keep' -Encoding utf8
    $beforeFault = Get-Fingerprint -Directory $defaultDirectory
    $faulted = $null
    try { Install-WorkbenchChannelDirectory -Root $root -DirectoryName 'default' -Staging $restoreStaging -BeforeReplacement { throw 'simulated fault before the staged move' } }
    catch { $faulted = $_.Exception.Message }
    Assert-Smoke ($faulted -match 'previous directory was restored') 'an injected replacement fault reports that the previous directory was restored'
    Assert-Smoke ((Get-Fingerprint -Directory $defaultDirectory) -ceq $beforeFault) 'the old selected directory remains byte-identical after the fault'
    Remove-Item -LiteralPath $restoreStaging -Recurse -Force
    Remove-Item -LiteralPath (Join-Path $defaultDirectory 'restore-marker.txt') -Force
    Assert-Smoke ((Get-Fingerprint -Directory $defaultDirectory) -ceq $beforeDev) 'the default directory is back to the verified deployment after cleanup'

    $lockedMessage = $null
    $lockedStaging = Join-Path $root '.staging-smoke-locked'
    # Copy before locking: the exclusive lock below is on the selected directory's own apphost, which the copy would need to read.
    Copy-Item -LiteralPath $defaultDirectory -Destination $lockedStaging -Recurse
    $lockedHandle = [IO.File]::Open($defaultAgentTrace, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
    try { Install-WorkbenchChannelDirectory -Root $root -DirectoryName 'default' -Staging $lockedStaging }
    catch { $lockedMessage = $_.Exception.Message }
    finally { $lockedHandle.Dispose() }
    Assert-Smoke ($lockedMessage -match 'Close the Workbench tools') 'a locked file is refused with an instruction to close the tools'
    Assert-Smoke ((Get-Fingerprint -Directory $defaultDirectory) -ceq $beforeDev) 'a refused locked replacement leaves the default directory unchanged'
    Remove-Item -LiteralPath $lockedStaging -Recurse -Force

    $incomplete = Join-Path $root '.staging-smoke-incomplete'
    Copy-Item -LiteralPath $defaultDirectory -Destination $incomplete -Recurse
    Remove-Item -LiteralPath (Join-Path $incomplete 'agenttrace.exe') -Force
    $failedStaging = $null
    try { [void](Assert-WorkbenchStagedChannel -Directory $incomplete -Products $products -DeploymentId $defaultIdentity.deploymentId -Sha $source.Head) }
    catch { $failedStaging = $_.Exception.Message }
    Assert-Smoke ($failedStaging -match "lacks 'agenttrace.exe'") 'an incomplete staged directory fails verification before any replacement'
    Assert-Smoke ((Get-Fingerprint -Directory $defaultDirectory) -ceq $beforeDev) 'a failed staging verification leaves the default directory unchanged'
    Remove-Item -LiteralPath $incomplete -Recurse -Force

    New-Item -ItemType Directory -Path (Join-Path $otherRoot 'default') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $otherRoot 'default/notes.txt') -Value 'operator notes' -Encoding utf8
    $refusedUnknown = $null
    try { [void](Assert-WorkbenchChannelReplaceable -Root $otherRoot -DirectoryName 'default' -Products $products) } catch { $refusedUnknown = $_.Exception.Message }
    Assert-Smoke ($refusedUnknown -match 'not a recognizable direct Workbench installation') 'an unrecognized nonempty channel directory is refused'
    Assert-Smoke ((Get-Content -LiteralPath (Join-Path $otherRoot 'default/notes.txt') -Raw).Trim() -ceq 'operator notes') 'the unrecognized directory and its content are never deleted'

    Write-Output '== Status is read-only and reports identities and PATH shadowing'
    $beforeStatus = (Get-Fingerprint -Directory $defaultDirectory) + "`n--`n" + (Get-Fingerprint -Directory $devDirectory)
    $env:PATH = "$defaultDirectory;$originalPath"
    try { $status = Invoke-Pwsh @((Join-Path $sourceRoot 'eng/status.ps1'), '-SettingsPath', $settings) }
    finally { $env:PATH = $originalPath }
    Assert-Smoke ($status.ExitCode -eq 0 -and $status.Stdout -match 'Status: healthy' -and $status.Stdout -match 'resolves to the default directory') 'status reports a healthy default installation with PATH resolution'
    Assert-Smoke ($status.Stdout -match '(?i)development directory[^\n]*: present') 'status reports the present development directory'
    $shadowDirectory = Join-Path $base 'shadow'
    New-Item -ItemType Directory -Path $shadowDirectory -Force | Out-Null
    New-Item -ItemType File -Path (Join-Path $shadowDirectory 'agenttrace.exe') -Force | Out-Null
    $env:PATH = "$shadowDirectory;$defaultDirectory;$originalPath"
    try { $shadowed = Invoke-Pwsh @((Join-Path $sourceRoot 'eng/status.ps1'), '-SettingsPath', $settings) }
    finally { $env:PATH = $originalPath }
    Assert-Smoke ($shadowed.ExitCode -ne 0 -and $shadowed.Stdout -match 'CONFLICT') 'a shadowing command earlier on PATH is reported with a nonzero status'
    $afterStatus = (Get-Fingerprint -Directory $defaultDirectory) + "`n--`n" + (Get-Fingerprint -Directory $devDirectory)
    Assert-Smoke ($afterStatus -ceq $beforeStatus) 'status changes nothing'

    Write-Output "Timing (seconds): $(($timings.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ', ')"
    Write-Output 'Direct installation smoke passed.'
}
finally {
    $env:PATH = $originalPath
    if ($KeepTemporaryRoot) { Write-Output "Temporary root kept: $base" }
    elseif (Test-Path -LiteralPath $base) { Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue }
}
