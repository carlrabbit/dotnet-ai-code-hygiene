# Explicit NuGet publication of a previously qualified candidate (M0035).
# Verification happens completely before any push. Publication never rebuilds packages; it consumes only the exact
# bytes recorded in the candidate manifest. Each package outcome is recorded durably per candidate and per feed, so
# a resumed run skips only confirmed successes bound to the same manifest hashes and feed identity.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'ReleaseCommon.psm1')

$script:PushOperation = $null
# Source inputs whose unchanged state lets publication run from a documentation-only descendant of the candidate commit.
$script:ReleaseInputPaths = @('Directory.Build.props', 'DotNetAiWorkbench.slnx', 'global.json', 'src', 'tests', 'eng')

function Set-WorkbenchPublicationPushOperation {
    <#
    Replaces the operation that performs one `dotnet nuget push`. Tests use this seam to inject deterministic
    failures and interruptions around real local pushes. Passing $null restores the real operation.
    #>
    [CmdletBinding()]
    param([scriptblock] $ScriptBlock)
    $script:PushOperation = $ScriptBlock
}

function Invoke-NuGetPushOperation {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $PackagePath, [Parameter(Mandatory)][string] $Source, [string] $ApiKey)
    $arguments = @('nuget', 'push', $PackagePath, '--source', $Source)
    if ($ApiKey) { $arguments += @('--api-key', $ApiKey) }
    $result = Invoke-ReleaseProcess -FilePath 'dotnet' -Arguments $arguments
    $output = $result.Output
    if ($ApiKey) { $output = $output.Replace($ApiKey, '***') }
    [pscustomobject]@{ ExitCode = $result.ExitCode; Output = $output }
}

function Invoke-PushPackage {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $PackagePath, [Parameter(Mandatory)][string] $Source, [string] $ApiKey)
    if ($null -ne $script:PushOperation) { return & $script:PushOperation $PackagePath $Source $ApiKey }
    Invoke-NuGetPushOperation -PackagePath $PackagePath -Source $Source -ApiKey $ApiKey
}

function Get-FeedIdentity {
    <#
    Classifies the explicit publication target. Remote feeds must be HTTPS and must not carry credentials in the URL.
    The identity is a hash, so the record never stores a raw source string that could contain secrets.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Source)
    if (Test-Path -LiteralPath $Source -PathType Container) {
        $full = [IO.Path]::GetFullPath($Source).TrimEnd('\', '/')
        return [pscustomobject]@{ kind = 'local-directory'; identitySha256 = Get-TextSha256Hex -Text ('local|' + $full.ToLowerInvariant()) }
    }
    if ($Source -notmatch '^https://') { throw 'Publication source must be an existing local directory or an https:// NuGet feed.' }
    $uri = [Uri] $Source
    if (-not [string]::IsNullOrEmpty($uri.UserInfo)) { throw 'Publication source must not embed credentials; supply the key through the environment.' }
    if ($uri.Query -match '(?i)(^|[?&])(api[-_]?key|apikey|key|token|access[-_]?token|password|pwd|secret|sig|signature|auth|authorization|credential)s?=') {
        throw 'Publication source must not carry credentials in its query string; supply the key through the environment.'
    }
    # Only the scheme and host are case-insensitive; path and query are case-sensitive endpoint semantics and must stay distinct.
    $port = if ($uri.Port -ne 443) { ":$($uri.Port)" } else { '' }
    $canonical = 'https://' + $uri.Host.ToLowerInvariant() + $port + $uri.AbsolutePath.TrimEnd('/') + $uri.Query
    [pscustomobject]@{ kind = 'remote'; identitySha256 = Get-TextSha256Hex -Text ('remote|' + $canonical) }
}

function Assert-PublicationSourceAuthority {
    <#
    Publication consumes only a candidate whose source authority is verifiable. HEAD must be the recorded candidate
    commit, or a clean descendant whose release inputs (build authority, sources, tests and release engineering)
    are byte-identical to the candidate commit. Documentation-only commits after a candidate are permitted.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $SourceCommit)
    $checkpoint = Get-GitCheckpoint -Root $Root
    if (-not $checkpoint.Clean) { throw 'Publication requires a clean source checkout; commit or discard local changes first.' }
    if ($checkpoint.Commit -ceq $SourceCommit) { return }
    $ancestor = Invoke-ReleaseProcess -FilePath 'git' -Arguments @('merge-base', '--is-ancestor', $SourceCommit, $checkpoint.Commit) -WorkingDirectory $Root
    if ($ancestor.ExitCode -ne 0) { throw "HEAD $($checkpoint.Commit) does not descend from the recorded candidate source commit $SourceCommit." }
    $inputs = Invoke-ReleaseProcess -FilePath 'git' -Arguments (@('diff', '--quiet', $SourceCommit, $checkpoint.Commit, '--') + @($script:ReleaseInputPaths)) -WorkingDirectory $Root
    if ($inputs.ExitCode -ne 0) { throw "Release inputs changed after candidate $SourceCommit; publish from that candidate revision or prepare a new candidate." }
}

function Assert-RemoteReconciliationEvidence {
    <#
    A remote outcome is never confirmed by a bare operator assertion. The operator must supply a file that names the
    exact package, its SHA-256, the feed identity and the manifest, and records who examined which feed evidence.
    #>
    [CmdletBinding()]
    param([string] $Path, [Parameter(Mandatory)][string] $PackageId, [Parameter(Mandatory)][string] $Sha256,
        [Parameter(Mandatory)][string] $FeedIdentitySha256, [Parameter(Mandatory)][string] $ManifestSha256)
    if ([string]::IsNullOrEmpty($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Operator reconciliation of '$PackageId' on a remote feed requires -ReconciliationEvidence with the examined feed state."
    }
    $evidence = Read-JsonFile -Path $Path
    if ($evidence.schemaVersion -ne 1 -or $evidence.packageId -cne $PackageId -or $evidence.sha256 -cne $Sha256 -or
        $evidence.feedIdentitySha256 -cne $FeedIdentitySha256 -or $evidence.manifestSha256 -cne $ManifestSha256) {
        throw "Reconciliation evidence does not match package '$PackageId', its exact SHA-256, the feed identity and the manifest."
    }
    if ([string]::IsNullOrWhiteSpace([string] $evidence.reconciledBy) -or [string]::IsNullOrWhiteSpace([string] $evidence.evidence)) {
        throw 'Reconciliation evidence must name the reconciling operator and describe the feed evidence examined.'
    }
}

function Read-CandidateManifest {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Candidate manifest '$Path' does not exist." }
    [pscustomobject]@{
        Path = (Resolve-Path -LiteralPath $Path).Path
        Directory = (Resolve-Path -LiteralPath (Split-Path -Parent $Path)).Path
        Sha256 = Get-FileSha256Hex -Path $Path
        Manifest = Read-JsonFile -Path $Path
    }
}

function Assert-CandidateManifest {
    <#
    Verifies the complete candidate before publication: manifest schema and channel, source authority, the exact
    registry-derived package set, package identities from the .nupkg files, hashes, sizes, and the absence of any
    unexpected or stale artifact. Throws on the first violation. Returns the verified package list.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)] $ManifestRecord,
        [Parameter(Mandatory)][bool] $Stable
    )
    $m = $ManifestRecord.Manifest
    if ($m.schemaVersion -ne 2) { throw "Unsupported candidate manifest schema '$($m.schemaVersion)'; only official candidate schema 2 can be published." }
    if ($m.kind -cne 'official-candidate') { throw "Manifest kind '$($m.kind)' is not an official candidate; diagnostic or synthetic manifests are never eligible for publication." }
    $expectedStages = @(Get-OfficialStageNames | ForEach-Object { "$_|passed" })
    $recordedStages = @($m.stages | ForEach-Object { "$($_.name)|$($_.status)" })
    if ($recordedStages.Count -ne $expectedStages.Count -or (Compare-Object $expectedStages $recordedStages -CaseSensitive)) {
        throw 'The candidate lacks a complete, passed preparation summary; it was not successfully prepared as an official candidate.'
    }
    if ($m.mode -notin @('prerelease', 'stable')) { throw "Candidate mode '$($m.mode)' is not recognized." }
    if ($m.mode -eq 'stable' -and -not $Stable) { throw 'This stable candidate requires the explicit -Stable publication switch.' }
    if ($m.mode -eq 'prerelease' -and $Stable) { throw 'A prerelease candidate cannot be published with -Stable.' }
    $effective = [string] $m.effectiveVersion
    if ($m.mode -eq 'stable') {
        if (-not (Test-StableVersionText $effective) -or $effective -cne $m.workbenchVersion) { throw "Stable candidate version '$effective' is inconsistent with its channel." }
        $sequence = '0'
    }
    else {
        if (-not (Test-PreviewVersionText $effective) -or -not $effective.StartsWith("$($m.workbenchVersion)-preview.")) { throw "Prerelease candidate version '$effective' is inconsistent with its channel." }
        $sequence = $effective.Substring($effective.LastIndexOf('.') + 1)
        if (-not (Test-PrereleaseSequenceText $sequence)) { throw "Prerelease candidate identifier '$sequence' is invalid." }
    }
    if ($m.sourceClean -ne $true) { throw 'The candidate was not prepared from a clean source checkpoint.' }
    if ($m.qualification.status -ne 'passed') { throw 'The candidate has no passed installed-package qualification.' }
    if ($m.packageDirectory -cne 'packages') { throw "Unexpected package directory '$($m.packageDirectory)'." }

    $packages = @($m.packages)
    if ($packages.Count -eq 0) { throw 'The candidate lists no packages.' }
    foreach ($package in $packages) {
        if ($package.version -cne $effective) { throw "Package '$($package.packageId)' records version '$($package.version)', not '$effective'." }
        if ($package.fileName -cne "$($package.packageId).$effective.nupkg" -or $package.fileName -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*\.nupkg$') { throw "Package file name '$($package.fileName)' is not a plain expected artifact name." }
        if ($package.sha256 -notmatch '^[0-9a-f]{64}$') { throw "Package '$($package.packageId)' has an invalid SHA-256 value." }
        if ($package.sizeBytes -isnot [long] -and $package.sizeBytes -isnot [int]) { throw "Package '$($package.packageId)' has an invalid size." }
    }
    foreach ($field in 'key', 'packageId', 'fileName') {
        $values = @($packages | ForEach-Object { $_.$field })
        if (@($values | Sort-Object -Unique).Count -ne $values.Count) { throw "The candidate manifest repeats a package '$field'." }
    }

    # The expected set is evaluated from the registry at the candidate's channel, not copied from the manifest.
    $registry = Get-RegistryDefinition -Root $Root
    Assert-PackableToolDiscovery -Root $Root -Registry $registry
    $globals = Get-MSBuildGlobalArguments -Stable ([bool] $Stable -and $m.mode -eq 'stable') -Sequence $sequence
    $registered = @(Get-RegisteredToolPlan -Root $Root -Registry $registry -GlobalArguments $globals)
    $expectedSet = @($registered | ForEach-Object { "$($_.Key)|$($_.PackageId)|$($_.Command)|$($_.Version)" } | Sort-Object)
    $actualSet = @($packages | ForEach-Object { "$($_.key)|$($_.packageId)|$($_.command)|$($_.version)" } | Sort-Object)
    if (Compare-Object -ReferenceObject $expectedSet -DifferenceObject $actualSet -CaseSensitive) {
        throw "The candidate package set does not match the registered tools. Expected: $($expectedSet -join '; ')."
    }
    foreach ($tool in $registered) {
        $result = @($m.qualification.tools | Where-Object { $_.key -ceq $tool.Key })
        if ($result.Count -ne 1) { throw "The candidate has no single qualification result for registered tool '$($tool.Key)'." }
    }

    $packageDirectory = Join-Path $ManifestRecord.Directory 'packages'
    if (-not (Test-Path -LiteralPath $packageDirectory -PathType Container)) { throw 'The candidate package directory is missing.' }
    $allowed = @($packages | ForEach-Object { $_.fileName })
    $present = @(Get-ChildItem -LiteralPath $packageDirectory -Force)
    $unexpected = @($present | Where-Object { $_.PSIsContainer -or $_.Name -notin $allowed })
    if ($unexpected.Count -gt 0) { throw "The candidate contains unexpected artifacts: $($unexpected.Name -join ', ')." }

    $verified = foreach ($package in $packages | Sort-Object packageId) {
        $file = Join-Path $packageDirectory $package.fileName
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Candidate package '$($package.fileName)' is missing." }
        $info = Get-Item -LiteralPath $file
        if ($info.Length -ne [long] $package.sizeBytes) { throw "Candidate package '$($package.fileName)' size differs from the manifest; it was changed or is stale." }
        if ((Get-FileSha256Hex -Path $file) -cne $package.sha256) { throw "Candidate package '$($package.fileName)' bytes differ from the manifest; it was changed or is stale." }
        $metadata = Get-NupkgMetadata -Path $file
        if ($metadata.PackageId -cne $package.packageId -or $metadata.Version -cne $effective -or @($metadata.Commands) -cne @($package.command)) {
            throw "Candidate package '$($package.fileName)' metadata does not match its manifest identity."
        }
        # The installed-package result must be bound to these exact bytes and to the candidate source commit.
        $qualified = @($m.qualification.tools | Where-Object { $_.key -ceq $package.key })
        if ($qualified.Count -ne 1) { throw "The candidate has no single qualification result for '$($package.key)'." }
        Assert-QualificationBinding -Result $qualified[0] -Entry $package -PackagePath $file -Version $effective -SourceCommit $m.sourceCommit
        [pscustomobject]@{ PackageId = $package.packageId; FileName = $package.fileName; Sha256 = $package.sha256; Path = $file; Version = $effective }
    }

    Assert-PublicationSourceAuthority -Root $Root -SourceCommit $m.sourceCommit
    @($verified)
}

function New-PublicationRecord {
    [CmdletBinding()]
    param($Manifest, [string] $ManifestSha256, $Feed, $Verified)
    [ordered]@{
        schemaVersion = 1
        milestone = 'M0035'
        effectiveVersion = $Manifest.effectiveVersion
        mode = $Manifest.mode
        sourceCommit = $Manifest.sourceCommit
        manifestSha256 = $ManifestSha256
        feed = [ordered]@{ kind = $Feed.kind; identitySha256 = $Feed.identitySha256 }
        updatedUtc = (Get-Date).ToUniversalTime().ToString('o')
        packages = @($Verified | ForEach-Object {
            [ordered]@{ packageId = $_.PackageId; fileName = $_.FileName; sha256 = $_.Sha256; status = 'not-attempted'; detail = $null; updatedUtc = $null }
        })
    }
}

function Get-PublicationRecordPath {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $CandidateDirectory, [Parameter(Mandatory)] $Feed)
    Join-Path $CandidateDirectory (Join-Path 'publication' ($Feed.identitySha256 + '.json'))
}

function Save-PublicationRecord {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)] $Record)
    $Record.updatedUtc = (Get-Date).ToUniversalTime().ToString('o')
    Write-AtomicJson -Path $Path -Value $Record
}

function Set-PackageOutcome {
    [CmdletBinding()]
    param($Record, [string] $PackageId, [string] $Status, [string] $Detail)
    $entry = @($Record.packages | Where-Object { $_.packageId -ceq $PackageId })[0]
    $entry.status = $Status
    $entry.detail = $Detail
    $entry.updatedUtc = (Get-Date).ToUniversalTime().ToString('o')
}

function Get-OutcomeStatus {
    [CmdletBinding()]
    param($Record, [string] $PackageId)
    @($Record.packages | Where-Object { $_.packageId -ceq $PackageId })[0].status
}

function Invoke-WorkbenchPublication {
    <#
    Publishes the exact qualified candidate to one explicit feed. Returns a result object with status
    'complete' or 'incomplete'. Stops at the first conflict, ambiguous response, or failed push; unattempted
    packages remain recorded as not-attempted.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $ManifestPath,
        [Parameter(Mandatory)][string] $Source,
        [switch] $Stable,
        [string] $ApiKey,
        [string[]] $OperatorReconciledPackage = @(),
        [string] $ReconciliationEvidence
    )
    $manifestRecord = Read-CandidateManifest -Path $ManifestPath
    $verified = Assert-CandidateManifest -Root $Root -ManifestRecord $manifestRecord -Stable ([bool] $Stable)
    $feed = Get-FeedIdentity -Source $Source
    if ($feed.kind -eq 'remote' -and [string]::IsNullOrEmpty($ApiKey) -and -not [string]::IsNullOrEmpty($env:WORKBENCH_NUGET_API_KEY)) { $ApiKey = $env:WORKBENCH_NUGET_API_KEY }

    $recordPath = Get-PublicationRecordPath -CandidateDirectory $manifestRecord.Directory -Feed $feed
    if (Test-Path -LiteralPath $recordPath) {
        $record = Read-JsonFile -Path $recordPath
        if ($record.manifestSha256 -cne $manifestRecord.Sha256 -or $record.feed.identitySha256 -cne $feed.identitySha256 -or $record.sourceCommit -cne $manifestRecord.Manifest.sourceCommit) {
            throw 'The publication record is bound to a different manifest, source commit, or feed; it cannot be reused.'
        }
    }
    else {
        $record = New-PublicationRecord -Manifest $manifestRecord.Manifest -ManifestSha256 $manifestRecord.Sha256 -Feed $feed -Verified $verified
        Save-PublicationRecord -Path $recordPath -Record $record
    }

    # Operator reconciliation is an explicit act for a package whose remote outcome is unknown or conflicting.
    foreach ($packageId in $OperatorReconciledPackage) {
        $status = Get-OutcomeStatus -Record $record -PackageId $packageId
        if ($status -notin @('ambiguous', 'conflict')) { throw "Package '$packageId' has no ambiguous or conflicting outcome to reconcile (status '$status')." }
        $package = $verified | Where-Object { $_.PackageId -ceq $packageId }
        if ($feed.kind -eq 'local-directory') {
            $target = Join-Path $Source $package.FileName
            if (-not (Test-Path -LiteralPath $target -PathType Leaf) -or (Get-FileSha256Hex -Path $target) -cne $package.Sha256) { throw "Operator reconciliation of '$packageId' requires the identical bytes to be present in the local feed." }
        }
        else {
            Assert-RemoteReconciliationEvidence -Path $ReconciliationEvidence -PackageId $packageId -Sha256 $package.Sha256 -FeedIdentitySha256 $feed.identitySha256 -ManifestSha256 $manifestRecord.Sha256
        }
        Set-PackageOutcome -Record $record -PackageId $packageId -Status 'operator-reconciled' -Detail 'Operator reconciled the feed state for this exact package hash.'
        Save-PublicationRecord -Path $recordPath -Record $record
    }

    $confirmedStatuses = @('pushed', 'already-present', 'operator-reconciled')
    $stopped = $false
    foreach ($package in $verified) {
        $status = Get-OutcomeStatus -Record $record -PackageId $package.PackageId
        $recordedHash = @($record.packages | Where-Object { $_.packageId -ceq $package.PackageId })[0].sha256
        if ($status -in $confirmedStatuses -and $recordedHash -ceq $package.Sha256) { continue }
        if ($status -in @('ambiguous', 'conflict')) { $stopped = $true; break }
        if ($status -eq 'attempting' -and $feed.kind -eq 'remote') {
            # The earlier push was interrupted before its outcome was recorded; the remote state is unknown until reconciled.
            Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'ambiguous' -Detail 'An earlier push attempt was interrupted before its outcome was recorded; reconcile the feed with evidence before retrying.'
            Save-PublicationRecord -Path $recordPath -Record $record
            $stopped = $true; break
        }

        $target = if ($feed.kind -eq 'local-directory') { Join-Path $Source $package.FileName } else { $null }
        if ($null -ne $target -and (Test-Path -LiteralPath $target -PathType Leaf)) {
            if ((Get-FileSha256Hex -Path $target) -ceq $package.Sha256) {
                Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'already-present' -Detail 'Identical bytes already present in the feed (SHA-256 equivalence).'
                Save-PublicationRecord -Path $recordPath -Record $record
                continue
            }
            Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'conflict' -Detail 'A different package with the same identity already exists in the feed; no overwrite was attempted.'
            Save-PublicationRecord -Path $recordPath -Record $record
            $stopped = $true; break
        }

        Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'attempting' -Detail 'Push started; the outcome is recorded when it returns.'
        Save-PublicationRecord -Path $recordPath -Record $record
        $push = Invoke-PushPackage -PackagePath $package.Path -Source $Source -ApiKey $ApiKey
        $detail = ([string] $push.Output).Trim()
        if ($push.ExitCode -eq 0) {
            if ($null -ne $target) {
                if (-not (Test-Path -LiteralPath $target -PathType Leaf) -or (Get-FileSha256Hex -Path $target) -cne $package.Sha256) {
                    Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'ambiguous' -Detail 'The push reported success but the feed does not hold the exact bytes; reconcile before retrying.'
                    Save-PublicationRecord -Path $recordPath -Record $record
                    $stopped = $true; break
                }
            }
            Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'pushed' -Detail 'Push succeeded.'
            Save-PublicationRecord -Path $recordPath -Record $record
            continue
        }
        if ($null -ne $target -and (Test-Path -LiteralPath $target -PathType Leaf)) {
            if ((Get-FileSha256Hex -Path $target) -ceq $package.Sha256) {
                Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'already-present' -Detail 'Push returned an error after identical bytes reached the feed; equivalence established by SHA-256.'
                Save-PublicationRecord -Path $recordPath -Record $record
                continue
            }
            Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'conflict' -Detail 'Push failed against a different existing package; no overwrite was attempted.'
            Save-PublicationRecord -Path $recordPath -Record $record
            $stopped = $true; break
        }
        if ($null -eq $target -and $detail -match '409|Conflict|already exists|already been pushed') {
            Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'conflict' -Detail 'The feed reported an existing package with this identity; equivalence cannot be established for this remote feed.'
            Save-PublicationRecord -Path $recordPath -Record $record
            $stopped = $true; break
        }
        if ($null -eq $target) {
            Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'ambiguous' -Detail "The remote push failed with exit code $($push.ExitCode); the feed may or may not hold the package."
        }
        else {
            Set-PackageOutcome -Record $record -PackageId $package.PackageId -Status 'failed' -Detail "The local push failed with exit code $($push.ExitCode) and wrote no package; a rerun may retry it."
        }
        Save-PublicationRecord -Path $recordPath -Record $record
        $stopped = $true; break
    }

    $outcomes = @($record.packages | ForEach-Object { [pscustomobject]@{ packageId = $_.packageId; fileName = $_.fileName; status = $_.status; detail = $_.detail } })
    $unconfirmed = @($record.packages | Where-Object { $_.status -notin $confirmedStatuses })
    # Complete only when every package is confirmed; for a local feed each is re-read and matched by hash.
    $verifiedInFeed = $true
    if ($feed.kind -eq 'local-directory') {
        foreach ($package in $verified) {
            $target = Join-Path $Source $package.FileName
            if (-not (Test-Path -LiteralPath $target -PathType Leaf) -or (Get-FileSha256Hex -Path $target) -cne $package.Sha256) { $verifiedInFeed = $false }
        }
    }
    $complete = (-not $stopped) -and $unconfirmed.Count -eq 0 -and $verifiedInFeed
    [pscustomobject]@{
        status = if ($complete) { 'complete' } else { 'incomplete' }
        effectiveVersion = $manifestRecord.Manifest.effectiveVersion
        mode = $manifestRecord.Manifest.mode
        feedKind = $feed.kind
        feedIdentitySha256 = $feed.identitySha256
        recordPath = $recordPath
        packages = $outcomes
        action = if ($complete) { 'All registered packages are confirmed in the selected feed. Finalize any tag or release manually, only after this complete publication.' } else { 'Publication is incomplete. Resolve the reported state, then rerun eng/publish.ps1 with the same manifest and source; confirmed packages are not pushed again.' }
    }
}

Export-ModuleMember -Function Set-WorkbenchPublicationPushOperation, Get-FeedIdentity, Read-CandidateManifest, Assert-CandidateManifest, Get-PublicationRecordPath, Invoke-WorkbenchPublication
