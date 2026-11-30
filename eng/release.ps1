<#
.SYNOPSIS
Prepares a complete, locally qualified workbench release candidate. Preparation never publishes, tags, or creates releases.

.DESCRIPTION
Default preparation produces a prerelease candidate (X.Y.Z-preview.<sequence>) for every registered tool, with one
fresh sequence shared by all packages. -Stable produces the suffix-free candidate for the same numeric version and
is the only way to select a stable channel. Every official candidate requires a clean checkpoint, a fresh build of
all registered tools and shared source, focused tests, packaging into a new isolated directory, and installed-package
qualification of each exact package. Only a fully qualified candidate receives manifest.json; a failed stage leaves no
publishable manifest and no candidate directory.

.PARAMETER List
Read-only: lists the registered tools, package IDs and commands, and the common base version.

.PARAMETER Stable
Prepares the suffix-free stable candidate. Requires explicit opt-in; never implied by credentials, feed, branch or tags.

.PARAMETER PrereleaseSequence
Overrides the generated prerelease identifier for controlled preparation. Must be 0 or a number without leading zeros.
Candidates are never overwritten: a sequence that already has a candidate directory is refused.
#>
[CmdletBinding(DefaultParameterSetName = 'Prepare')]
param(
    [Parameter(ParameterSetName = 'List', Mandatory)][switch] $List,
    [Parameter(ParameterSetName = 'Prepare')][switch] $Stable,
    [Parameter(ParameterSetName = 'Prepare')][string] $PrereleaseSequence
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Import-Module (Join-Path $PSScriptRoot 'release/ReleaseCommon.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'WorkbenchTests.psm1')
Set-Location $root

$registry = Get-RegistryDefinition -Root $root
Assert-PackableToolDiscovery -Root $root -Registry $registry

if ($List) {
    $globals = Get-MSBuildGlobalArguments -Stable $false -Sequence '0'
    $plan = @(Get-RegisteredToolPlan -Root $root -Registry $registry -GlobalArguments $globals)
    $base = (Get-MSBuildProperties -Root $root -Project $registry.Tools[0].Project -Names @('WorkbenchVersion') -GlobalArguments $globals).WorkbenchVersion
    [pscustomobject]@{
        commonBaseVersion = $base
        registeredTools = @($plan | ForEach-Object { [pscustomobject]@{ key = $_.Key; packageId = $_.PackageId; command = $_.Command; project = $_.Project } })
        note = 'Versions are evaluated per candidate; default preparation is prerelease, -Stable is explicit opt-in.'
    } | ConvertTo-Json -Depth 8
    return
}

if ($Stable -and $PSBoundParameters.ContainsKey('PrereleaseSequence')) { throw '-Stable and -PrereleaseSequence are mutually exclusive: a stable candidate has no prerelease identifier.' }
if ($PSBoundParameters.ContainsKey('PrereleaseSequence') -and -not (Test-PrereleaseSequenceText $PrereleaseSequence)) { throw "PrereleaseSequence '$PrereleaseSequence' must be 0 or a number without leading zeros." }

$checkpoint = Get-GitCheckpoint -Root $root
if (-not $checkpoint.Clean) { throw "Official candidate preparation requires a clean checkpoint (tracked and untracked changes). Commit or remove:`n$($checkpoint.Status)" }
$stages = [System.Collections.Generic.List[object]]::new()
$stages.Add([ordered]@{ name = 'clean-checkpoint'; status = 'passed' })

$isStable = [bool] $Stable
$sequence = if ($isStable) { '0' } elseif ($PSBoundParameters.ContainsKey('PrereleaseSequence')) { $PrereleaseSequence } else { New-PrereleaseSequence }
$globals = Get-MSBuildGlobalArguments -Stable $isStable -Sequence $sequence

$evaluated = Get-MSBuildProperties -Root $root -Project $registry.Tools[0].Project -Names @('WorkbenchVersion', 'Version') -GlobalArguments $globals
$effective = Get-EffectiveVersionFromChannel -BaseVersion $evaluated.WorkbenchVersion -Stable $isStable -Sequence $sequence
if ($evaluated.Version -cne $effective) { throw "MSBuild evaluated effective version '$($evaluated.Version)' differs from the channel expectation '$effective'." }
if (-not (Test-StableVersionText $evaluated.WorkbenchVersion)) { throw "WorkbenchVersion '$($evaluated.WorkbenchVersion)' is not a stable numeric version." }
if ($isStable -and -not (Test-StableVersionText $effective)) { throw "Stable effective version '$effective' is invalid." }
if (-not $isStable -and -not (Test-PreviewVersionText $effective)) { throw "Prerelease effective version '$effective' is invalid." }

$plan = @(Get-RegisteredToolPlan -Root $root -Registry $registry -GlobalArguments $globals)
foreach ($entry in $plan) {
    if ($entry.Version -cne $effective) { throw "Registered tool '$($entry.Key)' evaluates to '$($entry.Version)', not the common candidate version '$effective'." }
}
if (@($plan.PackageId | Sort-Object -Unique).Count -ne $plan.Count) { throw 'Registered tools resolve to duplicate package identities.' }

$candidatesRoot = Join-Path $root 'artifacts/release/candidates'
$candidate = Join-Path $candidatesRoot $effective
if (Test-Path -LiteralPath $candidate) { throw "Candidate '$effective' already exists at '$candidate'. Existing candidates are never overwritten; choose a new -PrereleaseSequence." }
$staging = Join-Path $root "artifacts/release/staging/$effective-$([guid]::NewGuid().ToString('N'))"
$packages = Join-Path $staging 'packages'
$qualification = Join-Path $staging 'qualification'
New-Item -ItemType Directory -Force -Path $packages, $qualification | Out-Null

Write-Output "Preparing candidate $effective (mode: $(if ($isStable) { 'stable' } else { 'prerelease' }); source $($checkpoint.Commit))."
try {
    # 1. Fresh build of the complete solution (every registered tool, shared source and tests), no stale incremental outputs.
    Invoke-ReleaseCommand -Description 'Solution build' -FilePath 'dotnet' -Arguments (@('build', (Join-Path $root 'DotNetAiWorkbench.slnx'), '-c', 'Release', '--no-incremental', '-nologo') + $globals) -WorkingDirectory $root | Out-Null
    Write-Output 'PASS solution build (fresh, Release)'
    $stages.Add([ordered]@{ name = 'solution-build'; status = 'passed' })

    # 2. Complete unfiltered tests for every registered tool and the shared AgentSkills source, against the same build,
    #    through the shared execution mechanism that the development validation scripts use.
    $testProjects = @($plan | ForEach-Object { $_.TestProjects }) + @($registry.SharedTestProjects) | Sort-Object -Unique
    foreach ($project in $testProjects) {
        Invoke-WorkbenchTestProject -Root $root -Project $project -NoBuild -GlobalArguments $globals | Out-Null
        Write-Output "PASS tests $project"
    }
    $stages.Add([ordered]@{ name = 'tests'; status = 'passed' })

    # 3. Pack every registered tool into the new staging directory only.
    foreach ($entry in $plan) {
        Invoke-ReleaseCommand -Description "Pack $($entry.Key)" -FilePath 'dotnet' -Arguments (@('pack', (Join-Path $root $entry.Project), '-c', 'Release', '--no-build', '-o', $packages) + $globals) -WorkingDirectory $root | Out-Null
        Write-Output "PASS pack $($entry.PackageId)"
    }
    $stages.Add([ordered]@{ name = 'pack'; status = 'passed' })

    # 4. The staging directory must contain exactly the registered package files and nothing else.
    $expectedFiles = @($plan | ForEach-Object { "$($_.PackageId).$effective.nupkg" }) | Sort-Object
    $actualFiles = @(Get-ChildItem -LiteralPath $packages -File | ForEach-Object Name) | Sort-Object
    if (Compare-Object -ReferenceObject $expectedFiles -DifferenceObject $actualFiles -CaseSensitive) {
        throw "Packed artifacts do not match the registered set. Expected: $($expectedFiles -join ', '). Found: $($actualFiles -join ', ')."
    }
    $stages.Add([ordered]@{ name = 'package-set'; status = 'passed' })

    # 5. Identity inside each package must match the evaluated registry and be prerelease/stable consistent.
    $artifacts = foreach ($entry in $plan) {
        $file = Join-Path $packages "$($entry.PackageId).$effective.nupkg"
        $metadata = Get-NupkgMetadata -Path $file
        if ($metadata.PackageId -cne $entry.PackageId -or $metadata.Version -cne $effective -or @($metadata.Commands) -cne @($entry.Command)) {
            throw "Package '$($metadata.FileName)' declares '$($metadata.PackageId) $($metadata.Version) [$(@($metadata.Commands) -join ',')]' instead of '$($entry.PackageId) $effective [$($entry.Command)]'."
        }
        if ($isStable -and $metadata.Version -match '-') { throw "Stable candidate package '$($metadata.FileName)' carries a prerelease suffix." }
        if (-not $isStable -and $metadata.Version -notmatch '-preview\.') { throw "Prerelease candidate package '$($metadata.FileName)' lacks a prerelease identifier." }
        [pscustomobject]@{ entry = $entry; file = $file; metadata = $metadata }
    }
    $stages.Add([ordered]@{ name = 'package-identity'; status = 'passed' })

    # 6. Installed-package qualification of each exact artifact, in isolation.
    $toolResults = foreach ($artifact in $artifacts) {
        $entry = $artifact.entry
        $resultPath = Join-Path $qualification "$($entry.Key).json"
        & (Join-Path $root $entry.Qualification) -Root $root -PackagePath $artifact.file -PackageId $entry.PackageId -Version $effective -Command $entry.Command -SourceCommit $checkpoint.Commit -ResultPath $resultPath
        if (-not (Test-Path -LiteralPath $resultPath -PathType Leaf)) { throw "Qualification of '$($entry.Key)' produced no result." }
        $result = Read-JsonFile -Path $resultPath
        Assert-QualificationBinding -Result $result -Entry $entry -PackagePath $artifact.file -Version $effective -SourceCommit $checkpoint.Commit
        Write-Host "PASS installed qualification $($entry.PackageId) $effective"
        $result
    }
    $stages.Add([ordered]@{ name = 'installed-qualification'; status = 'passed' })

    # 7. The source must not have changed while the candidate was built, tested and qualified.
    $after = Get-GitCheckpoint -Root $root
    if (-not $after.Clean -or $after.Commit -cne $checkpoint.Commit) { throw 'The source checkpoint changed during candidate preparation; no candidate was retained.' }
    $stages.Add([ordered]@{ name = 'source-recheck'; status = 'passed' })

    # 8. Immutable manifest: written only after every stage above succeeded.
    $manifest = [ordered]@{
        schemaVersion = 2
        kind = 'official-candidate'
        milestone = 'M0035'
        mode = if ($isStable) { 'stable' } else { 'prerelease' }
        workbenchVersion = $evaluated.WorkbenchVersion
        effectiveVersion = $effective
        sourceCommit = $checkpoint.Commit
        sourceClean = $true
        packageDirectory = 'packages'
        registry = [ordered]@{ schemaVersion = $registry.SchemaVersion; tools = @($plan | ForEach-Object { $_.Key }) }
        toolchain = Get-ToolchainIdentity -Root $root
        packages = @($artifacts | ForEach-Object {
            [ordered]@{
                key = $_.entry.Key
                packageId = $_.entry.PackageId
                version = $effective
                command = $_.entry.Command
                fileName = $_.metadata.FileName
                sha256 = Get-FileSha256Hex -Path $_.file
                sizeBytes = (Get-Item -LiteralPath $_.file).Length
            }
        })
        stages = @($stages)
        qualification = [ordered]@{ status = 'passed'; tools = @($toolResults) }
        publication = [ordered]@{ status = 'not-published'; note = 'Local candidate evidence only; publication requires eng/publish.ps1 with an explicit source.' }
    }
    Write-AtomicJson -Path (Join-Path $staging 'manifest.json') -Value $manifest

    # 9. Atomically promote the complete candidate; never overwrite an existing one.
    New-Item -ItemType Directory -Force -Path $candidatesRoot | Out-Null
    if (Test-Path -LiteralPath $candidate) { throw "Candidate '$effective' appeared during preparation; refusing to overwrite it." }
    Move-Item -LiteralPath $staging -Destination $candidate
}
catch {
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
    throw
}

Write-Output ([pscustomobject]@{
    status = 'prepared-local-candidate'
    mode = if ($isStable) { 'stable' } else { 'prerelease' }
    effectiveVersion = $effective
    sourceCommit = $checkpoint.Commit
    manifest = [IO.Path]::GetRelativePath($root, (Join-Path $candidate 'manifest.json')).Replace('\', '/')
    packages = @($manifest.packages | ForEach-Object { $_.fileName })
    publication = 'not published; no tag or release created'
} | ConvertTo-Json -Depth 8)
