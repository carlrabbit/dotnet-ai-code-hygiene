<#
.SYNOPSIS
Reproduces the M0045 Razor parser feasibility probe in a disposable scratch copy.

.DESCRIPTION
Copies probe/ to a new scratch directory outside the repository, pins the checkout's global.json,
derives the SDK root from the evaluated MSBuildSDKsPath, builds the SDK-only and Workbench-graph
variants, and runs the fixture assertions. Results are written under results/ with host paths redacted.
Line endings of fixtures are normalized from a canonical LF source so Git autocrlf cannot change them.
#>
[CmdletBinding()]
param(
    [string]$ScratchRoot = (Join-Path ([System.IO.Path]::GetTempPath()) ("m0045-razor-probe-" + [guid]::NewGuid().ToString('N')))
)

$ErrorActionPreference = 'Stop'
$experiment = $PSScriptRoot
$repoRoot = Resolve-Path (Join-Path $experiment '..\..\..\..')
$results = Join-Path $experiment 'results'
$log = [System.Collections.Generic.List[string]]::new()

function Invoke-Recorded([string]$label, [string]$exe, [string[]]$arguments, [string]$workDir) {
    Push-Location $workDir
    try {
        $output = & $exe @arguments 2>&1
        $code = $LASTEXITCODE
    }
    finally { Pop-Location }
    $cmd = "$exe " + ($arguments -join ' ')
    $where = if ($workDir -eq $ScratchRoot) { '<SCRATCH>' } else { '<SCRATCH>/probe' }
    $log.Add("[$label] cwd=$where exit=$code :: $cmd")
    return [pscustomobject]@{ Code = $code; Output = ($output | Out-String) }
}

New-Item -ItemType Directory -Force -Path $ScratchRoot | Out-Null
$probe = Join-Path $ScratchRoot 'probe'
New-Item -ItemType Directory -Force -Path $probe | Out-Null
Copy-Item (Join-Path $experiment 'probe\M0045.Probe.csproj') $probe
Copy-Item (Join-Path $experiment 'probe\src') $probe -Recurse
Copy-Item (Join-Path $repoRoot 'global.json') $ScratchRoot

$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'

# Canonical fixtures: LF source, both line-ending variants derived here.
$inputs = Join-Path $probe 'inputs'
New-Item -ItemType Directory -Force -Path $inputs | Out-Null
$canonical = Join-Path $experiment 'probe\inputs'
foreach ($file in Get-ChildItem $canonical -Filter '*.razor') {
    $text = [System.IO.File]::ReadAllText($file.FullName, [System.Text.Encoding]::UTF8) -replace "`r`n", "`n"
    [System.IO.File]::WriteAllText((Join-Path $inputs $file.Name), $text, [System.Text.UTF8Encoding]::new($false))
}
$lfCommon = [System.IO.File]::ReadAllText((Join-Path $inputs 'f2-protected-lf.razor'), [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText((Join-Path $inputs 'f2-protected-crlf.razor'), ($lfCommon -replace "`n", "`r`n"), [System.Text.UTF8Encoding]::new($false))

# Environment: SDK selection and the evaluated SDK root (never hard-coded).
$sdkInfo = Invoke-Recorded 'env' 'dotnet' @('--info') $ScratchRoot
$sdkVer = Invoke-Recorded 'env' 'dotnet' @('--version') $ScratchRoot
$sdksList = Invoke-Recorded 'env' 'dotnet' @('--list-sdks') $ScratchRoot
$msb = Invoke-Recorded 'env' 'dotnet' @('msbuild', 'M0045.Probe.csproj', '-getProperty:MSBuildSDKsPath', '-getProperty:NETCoreSdkVersion') $probe
$props = ($msb.Output | ConvertFrom-Json).Properties
$sdksPath = $props.MSBuildSDKsPath
$sdkRoot = Split-Path -Parent $sdksPath
if (-not (Test-Path (Join-Path $sdkRoot 'Sdks\Microsoft.NET.Sdk.Razor\source-generators\Microsoft.CodeAnalysis.Razor.Compiler.dll'))) {
    throw "SDK-shipped Razor compiler not found beneath evaluated SDK root"
}

New-Item -ItemType Directory -Force -Path $results | Out-Null
$dotnetRoot = Split-Path -Parent (Split-Path -Parent $sdkRoot)
$sdkRootJson = $sdkRoot.Replace('\', '\\')
$dotnetRootJson = $dotnetRoot.Replace('\', '\\')
$redact = {
    param($s)
    $t = $s.Replace($sdkRootJson, '<SDK_ROOT>').Replace($sdkRoot, '<SDK_ROOT>')
    $t = $t.Replace($dotnetRootJson, '<DOTNET_ROOT>').Replace($dotnetRoot, '<DOTNET_ROOT>')
    $t = $t.Replace(${env:ProgramFiles(x86)}, '<PROGRAMFILES_X86>').Replace($env:ProgramFiles, '<PROGRAMFILES>')
    $t = $t.Replace($ScratchRoot, '<SCRATCH>').Replace($repoRoot.Path, '<REPO>')
    [regex]::Replace($t, '[A-Za-z]:\\[^\s"\])]*', '<PATH>')
}
$envText = @(
    '# dotnet --version', $sdkVer.Output.Trim(),
    '# dotnet --list-sdks', $sdksList.Output.Trim(),
    '# dotnet --info', $sdkInfo.Output.Trim(),
    '# evaluated properties (probe project)', $msb.Output.Trim()
) -join "`n"
[System.IO.File]::WriteAllText((Join-Path $results 'environment.txt'), (& $redact $envText), [System.Text.UTF8Encoding]::new($false))

# Builds: SDK-only (no Workbench packages) and Workbench graph (exact 5.0.0 Roslyn references).
$buildSdk = Invoke-Recorded 'build-sdk-only' 'dotnet' @('build', '-c', 'Release', '-o', 'out-sdk') $probe
$buildWb = Invoke-Recorded 'build-workbench-graph' 'dotnet' @('build', '-c', 'Release', '-p:WorkbenchGraph=true', '-o', 'out-wb') $probe
if ($buildSdk.Code -ne 0 -or $buildWb.Code -ne 0) { $log | Out-String | Write-Host; throw 'probe build failed' }

# Runs: fixture assertions against the SDK compiler; Workbench coexistence; naive same-context control.
$outSdk = Join-Path $results 'sdk'; $outWb = Join-Path $results 'workbench'; $outNaive = Join-Path $results 'naive'
$common = @('--sdk-root', $sdkRoot, '--inputs', $inputs)
$runSdk = Invoke-Recorded 'run-sdk-only' 'dotnet' (@('out-sdk\M0045.Probe.dll') + $common + @('--out', $outSdk, '--mode', 'sdk')) $probe
$runWb = Invoke-Recorded 'run-workbench-coexistence' 'dotnet' (@('out-wb\M0045.Probe.dll') + $common + @('--out', $outWb, '--mode', 'workbench')) $probe
$runNaive = Invoke-Recorded 'run-naive-same-context' 'dotnet' (@('out-wb\M0045.Probe.dll') + $common + @('--out', $outNaive, '--mode', 'naive')) $probe

$commandsText = ($log -join "`n")
[System.IO.File]::WriteAllText((Join-Path $results 'commands.txt'), (& $redact $commandsText), [System.Text.UTF8Encoding]::new($false))

foreach ($r in @($runSdk, $runWb, $runNaive)) {
    $summary = ($r.Output -split "`n" | Where-Object { $_ -like 'SUMMARY*' }) -join ''
    Write-Host ($summary + "  exit=" + $r.Code)
}
Write-Host "scratch: $ScratchRoot"
if ($runSdk.Code -ne 0 -or $runWb.Code -ne 0) { exit 1 }
exit 0
