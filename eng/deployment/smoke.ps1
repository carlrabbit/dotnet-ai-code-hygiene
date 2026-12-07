#requires -Version 7.0
<#
.SYNOPSIS
Disposable acceptance smoke for environment-independent setup, the protocol-2 to protocol-3 in-place launcher upgrade and the
two channels (M0043).

.DESCRIPTION
Runs against this checkout's clean committed source. Everything happens under a fresh temporary base with a consumer directory
whose path contains spaces. Settings, installation roots and PATH are process-local; no real installation, user environment,
hook, trace database or persistent PATH is touched. The protocol-2 installation is built from the accepted previous revision in
a separate temporary worktree (the real migration boundary, not a fake marker). Failure injection is exercised deterministically
through the explicit test seam of eng/deploy.ps1.
#>
[CmdletBinding()]
param(
    [string] $PreviousRevision = '81fba36086b98adf733bfec20f7456d0aac225bd',
    [switch] $KeepTemporaryRoot,
    [switch] $Help
)
$ErrorActionPreference = 'Stop'

if ($Help) {
    Write-Output 'Usage: pwsh -NoProfile -File eng/deployment/smoke.ps1 [-PreviousRevision <sha>] [-KeepTemporaryRoot]'
    Write-Output 'Disposable acceptance smoke for setup, root precedence, protocol-2 refusal, injected upgrade failure, in-place upgrade and channels.'
    return
}

Import-Module (Join-Path $PSScriptRoot 'Deployment.psm1') -Force
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$pwshPath = [string] (Get-Process -Id $PID).Path
$setupScript = Join-Path $sourceRoot 'eng/setup.ps1'
$deployScript = Join-Path $sourceRoot 'eng/deploy.ps1'
$statusScript = Join-Path $sourceRoot 'eng/status.ps1'
$base = Join-Path ([IO.Path]::GetTempPath()) ('workbench smoke ' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$consumer = Join-Path $base 'consumer with spaces'
$settings = Join-Path $base 'settings with spaces/setup.json'
$freshRoot = Join-Path $base 'fresh install root'
$protocolTwoRoot = Join-Path $base 'protocol two root'
$previousWorktree = Join-Path $base 'previous revision source'
$script:passed = 0
$script:failed = 0
$obsoleteNames = Get-WorkbenchObsoleteVariables
$absentEnvironment = @{}
foreach ($name in $obsoleteNames) { $absentEnvironment[$name] = $null }
$staleEnvironment = @{}
foreach ($name in $obsoleteNames) { $staleEnvironment[$name] = 'stale-value-not-an-installation' }
$staleEnvironment['WORKBENCH_DEV'] = '1'
$staleEnvironment['WORKBENCH_REVISION'] = ('0' * 40) + '-20000101T000000Z-00000000'

$entrypointExecutables = [ordered]@{ autoformat = 'dotnet-autoformat.exe'; hygiene = 'dotnet-hygiene.exe'; agenttrace = 'agenttrace.exe' }
$productApphosts = [ordered]@{ autoformat = 'autoformat/DotNetAiWorkbench.Autoformat.Cli.exe'; hygiene = 'hygiene/DotNetAiCodeHygiene.Cli.exe'; agenttrace = 'agenttrace/DotNetAiWorkbench.AgentTrace.Cli.exe' }

function Merge-SmokeEnvironment {
    param([Parameter(Mandatory)][hashtable] $Overrides, [hashtable] $Base = $absentEnvironment)
    $merged = @{}
    foreach ($key in $Base.Keys) { $merged[$key] = $Base[$key] }
    foreach ($key in $Overrides.Keys) { $merged[$key] = $Overrides[$key] }
    $merged
}

function Invoke-SmokeStep {
    param([Parameter(Mandatory)][string] $Name, [Parameter(Mandatory)][scriptblock] $Body)
    try {
        & $Body
        $script:passed++
        Write-Output "PASS  $Name"
    }
    catch {
        $script:failed++
        Write-Output "FAIL  $Name :: $($_.Exception.Message)"
    }
}

function Assert-Smoke {
    param([bool] $Condition, [string] $Message)
    if (-not $Condition) { throw $Message }
}

function Invoke-SmokeChild {
    param([Parameter(Mandatory)][string] $FilePath, [string[]] $Arguments = @(), [hashtable] $Environment = @{}, [string] $WorkingDirectory)
    Push-Location $WorkingDirectory
    try { $run = Invoke-WorkbenchProcess -FilePath $FilePath -Arguments $Arguments -Environment $Environment }
    finally { Pop-Location }
    $run | Add-Member -NotePropertyName Text -NotePropertyValue (($run.Stdout + $run.Stderr)) -PassThru
}

function Invoke-SmokeDeploy {
    param([string[]] $Arguments = @(), [hashtable] $Environment = @{})
    Invoke-SmokeChild -FilePath $pwshPath -Arguments (@('-NoProfile', '-File', $deployScript) + $Arguments) -Environment $Environment -WorkingDirectory $consumer
}

function Get-SmokeValue {
    param([string] $Text, [string] $Label)
    $match = [regex]::Match($Text, "(?m)^$([regex]::Escape($Label)): (.+?)\s*$")
    if (-not $match.Success) { throw "The output has no '$Label' line." }
    $match.Groups[1].Value
}

function Get-StateFingerprint {
    param([Parameter(Mandatory)][string] $Root)
    $items = [System.Collections.Generic.List[string]]::new()
    foreach ($file in 'workbench-installation.json', 'active.json', 'dev.json') {
        $path = Join-Path $Root $file
        $items.Add("$file|" + $(if (Test-Path -LiteralPath $path -PathType Leaf) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash } else { 'absent' }))
    }
    $bin = Join-Path $Root 'bin'
    if (Test-Path -LiteralPath $bin) {
        foreach ($file in Get-ChildItem -LiteralPath $bin -File | Sort-Object Name) {
            $items.Add("bin/$($file.Name)|" + (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash)
        }
    }
    $items.ToArray()
}

function Get-BuildInfoId {
    param([string] $Apphost, [hashtable] $Environment, [string[]] $Prefix = @())
    $run = Invoke-SmokeChild -FilePath $Apphost -Arguments (@($Prefix) + @('--build-info')) -Environment $Environment -WorkingDirectory $consumer
    if ($run.ExitCode -ne 0) { throw "$([IO.Path]::GetFileName($Apphost)) --build-info exited $($run.ExitCode): $($run.Stderr.Trim())" }
    ($run.Stdout | ConvertFrom-Json).deploymentId
}

try {
    New-Item -ItemType Directory -Path $consumer -Force | Out-Null
    New-Item -ItemType Directory -Path (Split-Path -Parent $settings) -Force | Out-Null

    Invoke-SmokeStep 'setup saves the operator root and refuses relative and source-overlapping roots without writing' {
        $saved = Invoke-SmokeChild -FilePath $pwshPath -Arguments @('-NoProfile', '-File', $setupScript, '-InstallationRoot', $freshRoot, '-SettingsPath', $settings) -WorkingDirectory $sourceRoot
        Assert-Smoke ($saved.ExitCode -eq 0) "setup exited $($saved.ExitCode): $($saved.Text)"
        $value = Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json
        Assert-Smoke ($value.installationRoot -eq $freshRoot -and $value.schemaVersion -eq 1) 'the setup file does not hold the saved root'
        $before = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
        $relative = Invoke-SmokeChild -FilePath $pwshPath -Arguments @('-NoProfile', '-File', $setupScript, '-InstallationRoot', 'relative root', '-SettingsPath', $settings) -WorkingDirectory $sourceRoot
        Assert-Smoke ($relative.ExitCode -ne 0) 'a relative installation root was accepted'
        $overlap = Invoke-SmokeChild -FilePath $pwshPath -Arguments @('-NoProfile', '-File', $setupScript, '-InstallationRoot', $sourceRoot, '-SettingsPath', $settings) -WorkingDirectory $sourceRoot
        Assert-Smoke ($overlap.ExitCode -ne 0) 'a root overlapping the source checkout was accepted'
        Assert-Smoke ((Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash -eq $before) 'a refused setup changed the saved setup file'
    }

    Invoke-SmokeStep 'fresh deploy uses the saved root, ignores stale environment and WORKBENCH_DEV in the deploy process' {
        $run = Invoke-SmokeDeploy -Arguments @('-SettingsPath', $settings) -Environment $staleEnvironment
        Assert-Smoke ($run.ExitCode -eq 0) "deploy exited $($run.ExitCode): $($run.Text)"
        Assert-Smoke ($run.Text -match [regex]::Escape("Installation root: $freshRoot (from saved setup)")) 'the deploy did not use the saved root'
        Assert-Smoke ($run.Text -match 'Launcher: installed') 'the first deploy did not install the launcher'
        $script:freshId = Get-SmokeValue -Text $run.Text -Label 'Deployment ID'
        $marker = Get-Content -LiteralPath (Join-Path $freshRoot 'workbench-installation.json') -Raw | ConvertFrom-Json
        Assert-Smoke ($marker.schemaVersion -eq 3) 'the fresh installation is not protocol 3'
        Assert-Smoke (-not (Test-Path -LiteralPath (Join-Path $freshRoot 'dev.json'))) 'a deploy without -Dev created the development channel'
    }

    Invoke-SmokeStep 'entrypoints report the default deployment under absent and stale environment' {
        foreach ($key in $entrypointExecutables.Keys) {
            $apphost = Join-Path $freshRoot (Join-Path 'bin' $entrypointExecutables[$key])
            foreach ($environment in $absentEnvironment, $staleEnvironment) {
                $id = Get-BuildInfoId -Apphost $apphost -Environment $environment
                Assert-Smoke ($id -ceq $script:freshId) "$key resolved $id instead of the default deployment"
            }
        }
    }

    Invoke-SmokeStep 'the development channel is absent until deployed: --workbench-dev fails with exit 70 and no product output' {
        $run = Invoke-SmokeChild -FilePath (Join-Path $freshRoot 'bin\agenttrace.exe') -Arguments @('--workbench-dev', '--build-info') -Environment $absentEnvironment -WorkingDirectory $consumer
        Assert-Smoke ($run.ExitCode -eq 70) "expected exit 70, got $($run.ExitCode)"
        Assert-Smoke ([string]::IsNullOrWhiteSpace($run.Stdout)) 'the absent development channel wrote product output'
        Assert-Smoke ($run.Stderr -match 'dev') 'the stderr does not name the development channel'
    }

    Invoke-SmokeStep 'status is read-only and healthy with the installation first on PATH' {
        $before = Get-StateFingerprint -Root $freshRoot
        $pathFirst = "$(Join-Path $freshRoot 'bin');$env:PATH"
        $run = Invoke-SmokeChild -FilePath $pwshPath -Arguments @('-NoProfile', '-File', $statusScript, '-SettingsPath', $settings) -Environment (Merge-SmokeEnvironment -Overrides @{ PATH = $pathFirst }) -WorkingDirectory $consumer
        Assert-Smoke ($run.ExitCode -eq 0) "status exited $($run.ExitCode): $($run.Text)"
        Assert-Smoke ($run.Text -match 'Status: healthy\.') 'status is not healthy'
        Assert-Smoke ((Compare-Object $before (Get-StateFingerprint -Root $freshRoot)).Count -eq 0) 'status changed installation state'
    }

    Invoke-SmokeStep 'protocol-2 installation from the accepted revision: ordinary deploy refuses and the explicit root overrides the saved setup without writing it' {
        $null = & git -C $sourceRoot worktree add --detach $previousWorktree $PreviousRevision 2>&1
        Assert-Smoke ($LASTEXITCODE -eq 0) "git worktree for $PreviousRevision could not be created"
        $build = Invoke-SmokeChild -FilePath $pwshPath -Arguments @('-NoProfile', '-File', (Join-Path $previousWorktree 'eng/deploy.ps1')) -Environment @{ WORKBENCH_HOME = $protocolTwoRoot } -WorkingDirectory $previousWorktree
        Assert-Smoke ($build.ExitCode -eq 0) "protocol-2 build exited $($build.ExitCode): $($build.Text)"
        $script:oldId = Get-SmokeValue -Text $build.Text -Label 'Deployment ID'
        $marker = Get-Content -LiteralPath (Join-Path $protocolTwoRoot 'workbench-installation.json') -Raw | ConvertFrom-Json
        Assert-Smoke ($marker.schemaVersion -eq 2) 'the previous revision did not create a protocol-2 marker'
        $settingsBefore = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
        $refused = Invoke-SmokeDeploy -Arguments @('-InstallationRoot', $protocolTwoRoot, '-SettingsPath', $settings)
        Assert-Smoke ($refused.ExitCode -ne 0) 'an ordinary deploy changed a protocol-2 installation'
        Assert-Smoke ($refused.Text -match '-UpgradeLauncher') 'the refusal does not name the explicit upgrade'
        Assert-Smoke ((Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash -eq $settingsBefore) 'an explicit root persisted into the setup file'
    }

    Invoke-SmokeStep 'injected pre-switch verification failure changes nothing and keeps protocol 2' {
        $before = Get-StateFingerprint -Root $protocolTwoRoot
        $run = Invoke-SmokeDeploy -Arguments @('-InstallationRoot', $protocolTwoRoot, '-UpgradeLauncher', '-InjectUpgradeFault', 'staged')
        Assert-Smoke ($run.ExitCode -ne 0) 'the injected pre-switch failure did not fail'
        Assert-Smoke ((Compare-Object $before (Get-StateFingerprint -Root $protocolTwoRoot)).Count -eq 0) 'a pre-switch failure changed the marker, pointer or bin'
        Assert-Smoke (-not (Test-Path -LiteralPath (Join-Path $protocolTwoRoot 'upgrade-backups'))) 'a pre-switch failure created a backup'
    }

    Invoke-SmokeStep 'injected post-switch failure restores the marker, pointer and bin byte-for-byte and the old launcher stays usable' {
        $before = Get-StateFingerprint -Root $protocolTwoRoot
        $run = Invoke-SmokeDeploy -Arguments @('-InstallationRoot', $protocolTwoRoot, '-UpgradeLauncher', '-InjectUpgradeFault', 'switched')
        Assert-Smoke ($run.ExitCode -ne 0) 'the injected post-switch failure did not fail'
        Assert-Smoke ($run.Text -match 'restored exactly') 'the failure did not report an exact restoration'
        Assert-Smoke ((Compare-Object $before (Get-StateFingerprint -Root $protocolTwoRoot)).Count -eq 0) 'restoration did not return the exact previous files'
        $previousId = Get-BuildInfoId -Apphost (Join-Path $protocolTwoRoot 'bin\agenttrace.exe') -Environment (Merge-SmokeEnvironment -Overrides @{ WORKBENCH_HOME = $protocolTwoRoot })
        Assert-Smoke ($previousId -ceq $script:oldId) 'the restored launcher does not resolve its previous deployment'
    }

    Invoke-SmokeStep 'explicit in-place upgrade keeps an identified backup and the old deployment, and switches to protocol 3' {
        $run = Invoke-SmokeDeploy -Arguments @('-InstallationRoot', $protocolTwoRoot, '-UpgradeLauncher')
        Assert-Smoke ($run.ExitCode -eq 0) "upgrade exited $($run.ExitCode): $($run.Text)"
        Assert-Smoke ($run.Text -match 'Launcher: upgraded to protocol 3') 'the upgrade did not report protocol 3'
        $script:upgradeId = Get-SmokeValue -Text $run.Text -Label 'Deployment ID'
        $backup = Get-SmokeValue -Text $run.Text -Label 'Upgrade backup'
        Assert-Smoke (Test-Path -LiteralPath (Join-Path $backup 'workbench-installation.json')) 'the backup does not hold the previous marker'
        Assert-Smoke (Test-Path -LiteralPath (Join-Path $backup 'bin\agenttrace.exe')) 'the backup does not hold the previous bin'
        $backupMarker = Get-Content -LiteralPath (Join-Path $backup 'workbench-installation.json') -Raw | ConvertFrom-Json
        Assert-Smoke ($backupMarker.schemaVersion -eq 2) 'the backup marker is not the protocol-2 marker'
        Assert-Smoke (Test-Path -LiteralPath (Join-Path $protocolTwoRoot "deployments\$($script:oldId)\manifest.json")) 'the old deployment was removed'
        $marker = Get-Content -LiteralPath (Join-Path $protocolTwoRoot 'workbench-installation.json') -Raw | ConvertFrom-Json
        Assert-Smoke ($marker.schemaVersion -eq 3) 'the upgraded marker is not protocol 3'
    }

    Invoke-SmokeStep 'upgraded entrypoints resolve the new default under absent and stale environment; arguments and exit codes forward exactly' {
        foreach ($key in $entrypointExecutables.Keys) {
            $apphost = Join-Path $protocolTwoRoot (Join-Path 'bin' $entrypointExecutables[$key])
            foreach ($environment in $absentEnvironment, $staleEnvironment) {
                $id = Get-BuildInfoId -Apphost $apphost -Environment $environment
                Assert-Smoke ($id -ceq $script:upgradeId) "$key resolved $id instead of $($script:upgradeId)"
            }
        }
        $direct = Join-Path $protocolTwoRoot "deployments\$($script:upgradeId)\agenttrace\DotNetAiWorkbench.AgentTrace.Cli.exe"
        $viaLauncher = Invoke-SmokeChild -FilePath (Join-Path $protocolTwoRoot 'bin\agenttrace.exe') -Arguments @('definitely-not-a-command') -Environment $absentEnvironment -WorkingDirectory $consumer
        $viaDirect = Invoke-SmokeChild -FilePath $direct -Arguments @('definitely-not-a-command') -Environment $absentEnvironment -WorkingDirectory $consumer
        Assert-Smoke ($viaLauncher.ExitCode -ne 0 -and $viaLauncher.ExitCode -eq $viaDirect.ExitCode) "exit codes differ: launcher $($viaLauncher.ExitCode), direct $($viaDirect.ExitCode)"
    }

    Invoke-SmokeStep 'explicit development deploy updates only dev.json, reuses the launcher, and --workbench-dev selects it per invocation' {
        $activeBefore = (Get-FileHash -LiteralPath (Join-Path $protocolTwoRoot 'active.json') -Algorithm SHA256).Hash
        $binBefore = @(Get-StateFingerprint -Root $protocolTwoRoot | Where-Object { $_ -like 'bin/*' })
        $run = Invoke-SmokeDeploy -Arguments @('-InstallationRoot', $protocolTwoRoot, '-Dev') -Environment $staleEnvironment
        $binAfter = @(Get-StateFingerprint -Root $protocolTwoRoot | Where-Object { $_ -like 'bin/*' })
        $binDiff = @(Compare-Object -ReferenceObject $binBefore -DifferenceObject $binAfter)
        Assert-Smoke ($binDiff.Count -eq 0) "the development deploy changed launcher files: $(($binDiff | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join '; ')"
        Assert-Smoke ($run.ExitCode -eq 0) "development deploy exited $($run.ExitCode): $($run.Text)"
        Assert-Smoke ($run.Text -match 'Launcher: reused unchanged') 'the development deploy did not reuse the launcher'
        $devId = Get-SmokeValue -Text $run.Text -Label 'Deployment ID'
        Assert-Smoke ($devId -cne $script:upgradeId) 'the development deployment reused the default identifier'
        Assert-Smoke ((Get-FileHash -LiteralPath (Join-Path $protocolTwoRoot 'active.json') -Algorithm SHA256).Hash -eq $activeBefore) 'the development deploy changed the default pointer'
        foreach ($key in $entrypointExecutables.Keys) {
            $apphost = Join-Path $protocolTwoRoot (Join-Path 'bin' $entrypointExecutables[$key])
            Assert-Smoke ((Get-BuildInfoId -Apphost $apphost -Environment $absentEnvironment -Prefix @('--workbench-dev')) -ceq $devId) "$key --workbench-dev did not select the development deployment"
            Assert-Smoke ((Get-BuildInfoId -Apphost $apphost -Environment $absentEnvironment) -ceq $script:upgradeId) "$key without --workbench-dev did not select the default deployment"
        }
    }

    Invoke-SmokeStep 'status reports both channels and the effective selection without changing state' {
        $before = Get-StateFingerprint -Root $protocolTwoRoot
        $pathFirst = "$(Join-Path $protocolTwoRoot 'bin');$env:PATH"
        $run = Invoke-SmokeChild -FilePath $pwshPath -Arguments @('-NoProfile', '-File', $statusScript, '-InstallationRoot', $protocolTwoRoot, '-SettingsPath', $settings) -Environment (Merge-SmokeEnvironment -Overrides @{ PATH = $pathFirst }) -WorkingDirectory $consumer
        Assert-Smoke ($run.ExitCode -eq 0) "status exited $($run.ExitCode): $($run.Text)"
        Assert-Smoke ($run.Text -match 'Default channel \(active\.json\): ' + [regex]::Escape($script:upgradeId)) 'status does not show the default deployment'
        Assert-Smoke ($run.Text -match 'Development channel \(dev\.json\): ') 'status does not show the development channel'
        Assert-Smoke ((Compare-Object $before (Get-StateFingerprint -Root $protocolTwoRoot)).Count -eq 0) 'status changed installation state'
    }
}
finally {
    if (Test-Path -LiteralPath $previousWorktree) {
        $null = & git -C $sourceRoot worktree remove --force $previousWorktree 2>&1
    }
    if ($KeepTemporaryRoot) { Write-Output "Temporary root kept: $base" }
    elseif (Test-Path -LiteralPath $base) { Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Output "Smoke: $script:passed passed, $script:failed failed."
if ($script:failed -gt 0) { exit 1 }
