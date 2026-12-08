# Focused executable checks for the M0035 release infrastructure.
#
# Publication checks consume OFFICIAL candidates prepared by eng/release.ps1 (-PrereleaseCandidate and -StableCandidate
# name their candidate directories). Negative cases use isolated disposable copies. No diagnostic or synthetic manifest
# is assembled here: a synthetic fixture is refused by the publisher, as the official-kind check below demonstrates.
# Covers channel rules, registry extension with a synthetic fixture tool, manifest refusals before any push, real
# `dotnet nuget push` into disposable local folder feeds, deterministic failure, conflict and ambiguity seams, interrupted
# remote attempts, reconciliation evidence, feed identity, and credential-free records. It never publishes to a public feed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $PrereleaseCandidate,
    [string] $StableCandidate
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Import-Module (Join-Path $PSScriptRoot 'ReleaseCommon.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Publication.psm1') -Force

$script:failures = [System.Collections.Generic.List[string]]::new()
$script:passes = 0
$script:pushCalls = [System.Collections.Generic.List[string]]::new()
$workspace = Join-Path ([IO.Path]::GetTempPath()) ('workbench-m0035-release-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $workspace | Out-Null

function Assert-Check([bool] $Condition, [string] $Name) {
    if ($Condition) { $script:passes++; Write-Output "PASS $Name" }
    else { $script:failures.Add($Name); Write-Output "FAIL $Name" }
}

function Assert-Throws([scriptblock] $Action, [string] $Pattern, [string] $Name) {
    try { & $Action | Out-Null }
    catch {
        $ok = $_.Exception.Message -match $Pattern
        Assert-Check $ok "$Name (message: $($_.Exception.Message.Split("`n")[0]))"
        return
    }
    Assert-Check $false "$Name (no exception was raised)"
}

function New-Fixture([string] $Name) {
    $path = Join-Path $workspace $Name
    New-Item -ItemType Directory -Force -Path $path | Out-Null
    $path
}

function Copy-Candidate([string] $Source, [string] $Name) {
    $destination = Join-Path $workspace $Name
    Copy-Item -LiteralPath $Source -Destination $destination -Recurse -Force
    $destination
}

function Update-Manifest([string] $CandidateDirectory, [scriptblock] $Mutate) {
    $path = Join-Path $CandidateDirectory 'manifest.json'
    $manifest = Read-JsonFile -Path $path
    & $Mutate $manifest
    Write-AtomicJson -Path $path -Value $manifest
}

function New-PushSeam([string] $FailPackageId = '', [string] $Mode = 'real') {
    $calls = $script:pushCalls  # reference captured here: $script: is rebound inside GetNewClosure()
    # 'real' performs a real `dotnet nuget push`; 'fail' simulates an unambiguous failure that writes nothing;
    # 'ambiguous-written' writes the package then reports failure; 'silent-success' reports success without writing.
    return {
        param([string] $PackagePath, [string] $Source, [string] $ApiKey)
        $name = Split-Path -Leaf $PackagePath
        $calls.Add($name)
        $packageId = ($name -replace '\.\d.*$', '')
        if ($FailPackageId -and $packageId -ceq $FailPackageId) {
            if ($Mode -eq 'fail') { return [pscustomobject]@{ ExitCode = 1; Output = 'simulated transport failure before upload' } }
            if ($Mode -eq 'ambiguous-written') {
                Copy-Item -LiteralPath $PackagePath -Destination (Join-Path $Source $name)
                return [pscustomobject]@{ ExitCode = 1; Output = 'simulated response lost after upload' }
            }
            if ($Mode -eq 'silent-success') { return [pscustomobject]@{ ExitCode = 0; Output = 'reported success' } }
        }
        $result = Invoke-ReleaseProcess -FilePath 'dotnet' -Arguments @('nuget', 'push', $PackagePath, '--source', $Source)
        [pscustomobject]@{ ExitCode = $result.ExitCode; Output = $result.Output }
    }.GetNewClosure()
}

function New-RemoteSeam([string] $FailPackageId = '') {
    # Remote feeds are exercised without network: accepted pushes are recorded, and one package may report an unknown outcome.
    $calls = $script:pushCalls
    return {
        param([string] $PackagePath, [string] $Source, [string] $ApiKey)
        $name = Split-Path -Leaf $PackagePath
        $calls.Add($name)
        if ($FailPackageId -and $name.StartsWith($FailPackageId + '.', [StringComparison]::Ordinal)) {
            return [pscustomobject]@{ ExitCode = 1; Output = 'simulated transport failure; the remote outcome is unknown' }
        }
        [pscustomobject]@{ ExitCode = 0; Output = 'accepted by the harness seam (no network)' }
    }.GetNewClosure()
}

function Get-RecordFile([string] $CandidateDirectory, [string] $Source) {
    $feed = Get-FeedIdentity -Source $Source
    Get-PublicationRecordPath -CandidateDirectory $CandidateDirectory -Feed $feed
}

function Get-PackageOutcome($Result, [string] $PackageId) {
    @($Result.packages | Where-Object { $_.packageId -ceq $PackageId })[0].status
}

try {
    $prereleaseDir = (Resolve-Path -LiteralPath $PrereleaseCandidate).Path
    if ((Read-JsonFile -Path (Join-Path $prereleaseDir 'manifest.json')).kind -cne 'official-candidate') { throw "'$prereleaseDir' is not an official candidate." }
    $stableDir = $null
    if ($StableCandidate) {
        $stableDir = (Resolve-Path -LiteralPath $StableCandidate).Path
        if ((Read-JsonFile -Path (Join-Path $stableDir 'manifest.json')).kind -cne 'official-candidate') { throw "'$stableDir' is not an official candidate." }
    }

    Write-Output "== Channel and version rules"
    Assert-Check (Test-PrereleaseSequenceText '0') 'sequence 0 is a valid prerelease identifier'
    Assert-Check (Test-PrereleaseSequenceText '20261129151900') 'a UTC timestamp sequence is valid'
    Assert-Check (-not (Test-PrereleaseSequenceText '01')) 'a leading-zero sequence is rejected'
    Assert-Check (-not (Test-PrereleaseSequenceText 'abc')) 'a non-numeric sequence is rejected'
    Assert-Check (Test-StableVersionText '0.13.0') 'a stable version is X.Y.Z'
    Assert-Check (-not (Test-StableVersionText '0.13.0-preview.0')) 'a prerelease string is not a stable version'
    Assert-Check (Test-PreviewVersionText '0.13.0-preview.20261129151900') 'a preview candidate version is accepted'
    Assert-Check (-not (Test-PreviewVersionText '0.13.0-rc.1')) 'a non-preview suffix is rejected'
    Assert-Check ((Get-EffectiveVersionFromChannel -BaseVersion '0.13.0' -Stable $false -Sequence '7') -ceq '0.13.0-preview.7') 'prerelease channel derives one shared suffix'
    Assert-Check ((Get-EffectiveVersionFromChannel -BaseVersion '0.13.0' -Stable $true -Sequence '7') -ceq '0.13.0') 'stable channel drops the suffix'
    Assert-Check (((Get-MSBuildGlobalArguments -Stable $false -Sequence '7') -join ' ') -ceq '-p:WorkbenchStable=false -p:WorkbenchPrereleaseSequence=7') 'global channel arguments are explicit'

    Write-Output "== Discovery and registry extension"
    $registry = Get-RegistryDefinition -Root $root
    Assert-Check ($registry.Tools.Count -eq 2 -and (@($registry.Tools | ForEach-Object Key) -join ',') -ceq 'autoformat,agenttrace') 'the real registry registers exactly the two active tools, autoformat and agenttrace'
    Assert-PackableToolDiscovery -Root $root -Registry $registry
    Assert-Check $true 'every PackAsTool project in the repository is registered exactly once'

    # A self-contained synthetic registry: one extension tool and one control tool, both declared through data only.
    $fixture = New-Fixture 'registry-extension'
    New-Item -ItemType Directory -Force -Path (Join-Path $fixture 'eng/release'), (Join-Path $fixture 'src/Fixture.Cli'), (Join-Path $fixture 'src/Other.Cli'), (Join-Path $fixture 'tests/Fixture.Tests') | Out-Null
    $packable = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><PackAsTool>true</PackAsTool><PackageId>{0}</PackageId><ToolCommandName>{1}</ToolCommandName></PropertyGroup></Project>'
    Set-Content -LiteralPath (Join-Path $fixture 'src/Fixture.Cli/Fixture.Cli.csproj') -Value ($packable -f 'Fixture.Tool', 'fixture') -Encoding utf8
    Set-Content -LiteralPath (Join-Path $fixture 'src/Other.Cli/Other.Cli.csproj') -Value ($packable -f 'Other.Tool', 'other') -Encoding utf8
    Set-Content -LiteralPath (Join-Path $fixture 'tests/Fixture.Tests/Fixture.Tests.csproj') -Value '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>' -Encoding utf8
    foreach ($key in 'fixture', 'other') { Set-Content -LiteralPath (Join-Path $fixture "eng/release/qualify-$key.ps1") -Value 'param($Root,$PackagePath,$PackageId,$Version,$Command,$SourceCommit,$ResultPath)' -Encoding utf8 }
    $fixtureEntry = "        @{ Key = 'fixture'; Project = 'src/Fixture.Cli/Fixture.Cli.csproj'; TestProjects = @('tests/Fixture.Tests/Fixture.Tests.csproj'); Qualification = 'eng/release/qualify-fixture.ps1' }"
    $otherEntry = "        @{ Key = 'other'; Project = 'src/Other.Cli/Other.Cli.csproj'; TestProjects = @('tests/Fixture.Tests/Fixture.Tests.csproj'); Qualification = 'eng/release/qualify-other.ps1' }"
    $registryPath = Join-Path $fixture 'eng/release/registry.psd1'
    function Write-FixtureRegistry([string[]] $Entries) {
        $body = "@{`n    SchemaVersion = 1`n    Tools = @(`n" + ($Entries -join "`n") + "`n    )`n    SharedTestProjects = @()`n}`n"
        Set-Content -LiteralPath $registryPath -Value $body -Encoding utf8
    }
    Write-FixtureRegistry @($otherEntry, $fixtureEntry)
    $extended = Get-RegistryDefinition -Root $fixture
    Assert-Check ($extended.Tools.Count -eq 2 -and (@($extended.Tools | ForEach-Object Key) -contains 'fixture')) 'a synthetic fixture entry extends the registry without code changes'
    Assert-PackableToolDiscovery -Root $fixture -Registry $extended
    Assert-Check $true 'the extended fixture registry passes discovery'
    $plan = @(Get-RegisteredToolPlan -Root $fixture -Registry $extended -GlobalArguments (Get-MSBuildGlobalArguments -Stable $false -Sequence '5') | Where-Object Key -eq 'fixture')
    Assert-Check ($plan.Count -eq 1 -and $plan[0].PackageId -ceq 'Fixture.Tool' -and -not [string]::IsNullOrEmpty($plan[0].Version) -and $plan[0].Command -ceq 'fixture') 'fixture identity is read from MSBuild metadata, not from a duplicated registry list'
    # Removing the registration while the CLI stays packable must fail discovery rather than silently omitting the tool.
    Write-FixtureRegistry @($otherEntry)
    $unregisteredRegistry = Get-RegistryDefinition -Root $fixture
    Assert-Throws { Assert-PackableToolDiscovery -Root $fixture -Registry $unregisteredRegistry } 'not registered' 'an unregistered packable CLI fails discovery'
    Write-Output "== Candidate manifest guards (no push may occur)"
    $script:pushCalls.Clear()
    $feedGuard = New-Fixture 'feed-guard'
    $guardCandidate = Copy-Candidate $prereleaseDir 'guard-candidate'
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $guardCandidate 'manifest.json') -Source $feedGuard -Stable } 'requires|prerelease candidate cannot' 'a prerelease candidate is refused with -Stable'
    Assert-Check ($script:pushCalls.Count -eq 0 -and @(Get-ChildItem -LiteralPath $feedGuard -Force).Count -eq 0) 'refused -Stable publication pushes nothing and leaves the feed empty'
    Update-Manifest $guardCandidate { param($m) $m.mode = 'stable' }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $guardCandidate 'manifest.json') -Source $feedGuard } 'explicit -Stable|inconsistent' 'a stable-mode manifest without -Stable is refused'
    Assert-Check ($script:pushCalls.Count -eq 0) 'mode mismatch refusal occurs before any push'

    $tamper = Copy-Candidate $prereleaseDir 'tampered-candidate'
    $tamperedPackage = Get-ChildItem -LiteralPath (Join-Path $tamper 'packages') -Filter 'DotNetAiWorkbench.Autoformat.Tool.*.nupkg'
    [IO.File]::AppendAllText($tamperedPackage.FullName, 'x')
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $tamper 'manifest.json') -Source $feedGuard } 'size differs|bytes differ' 'a modified artifact is refused'

    $missing = Copy-Candidate $prereleaseDir 'missing-candidate'
    Remove-Item -LiteralPath (Get-ChildItem -LiteralPath (Join-Path $missing 'packages') -Filter 'DotNetAiWorkbench.AgentTrace.Tool.*.nupkg').FullName
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $missing 'manifest.json') -Source $feedGuard } 'is missing' 'a missing artifact is refused'

    $extra = Copy-Candidate $prereleaseDir 'extra-candidate'
    Copy-Item -LiteralPath (Get-ChildItem -LiteralPath (Join-Path $extra 'packages') -Filter '*.nupkg' | Select-Object -First 1).FullName -Destination (Join-Path $extra 'packages' 'Stale.Package.0.1.0.nupkg')
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $extra 'manifest.json') -Source $feedGuard } 'unexpected artifacts' 'a stray package in the candidate is refused'

    $traversal = Copy-Candidate $prereleaseDir 'traversal-candidate'
    Update-Manifest $traversal { param($m) $m.packages[0].fileName = '..\escape.nupkg' }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $traversal 'manifest.json') -Source $feedGuard } 'not a plain expected artifact name' 'a path-traversal file name is refused'

    $mixed = Copy-Candidate $prereleaseDir 'mixed-candidate'
    Update-Manifest $mixed { param($m) $m.packages[1].version = '0.12.0' }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $mixed 'manifest.json') -Source $feedGuard } 'records version' 'a mixed-version package set is refused'

    $stale = Copy-Candidate $prereleaseDir 'stale-candidate'
    Update-Manifest $stale { param($m) $m.sourceCommit = '0000000000000000000000000000000000000000' }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $stale 'manifest.json') -Source $feedGuard } 'produced for source|is not the recorded candidate source commit' 'a candidate from another source commit is refused'
    Assert-Check ($script:pushCalls.Count -eq 0) 'no guard refusal reached a push'

    $diagnostic = Copy-Candidate $prereleaseDir 'diagnostic-kind-candidate'
    Update-Manifest $diagnostic { param($m) $m.kind = 'diagnostic-fixture' }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $diagnostic 'manifest.json') -Source $feedGuard } 'not an official candidate' 'a diagnostic or synthetic manifest is never eligible for publication'

    $legacy = Copy-Candidate $prereleaseDir 'legacy-schema-candidate'
    Update-Manifest $legacy { param($m) $m.schemaVersion = 1 }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $legacy 'manifest.json') -Source $feedGuard } 'schema' 'an unsupported legacy manifest schema is refused'

    $unsummarized = Copy-Candidate $prereleaseDir 'no-stage-summary-candidate'
    Update-Manifest $unsummarized { param($m) $m.stages = @($m.stages | Where-Object { $_.name -cne 'installed-qualification' }) }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $unsummarized 'manifest.json') -Source $feedGuard } 'preparation summary' 'a candidate without a complete passed preparation summary is refused'

    $unbound = Copy-Candidate $prereleaseDir 'qualification-other-bytes-candidate'
    Update-Manifest $unbound { param($m) $m.qualification.tools[0].packageSha256 = ('0' * 64) }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $unbound 'manifest.json') -Source $feedGuard } 'different package bytes' 'a qualification result bound to other package bytes is refused'

    $foreignRevision = Copy-Candidate $prereleaseDir 'qualification-other-commit-candidate'
    Update-Manifest $foreignRevision { param($m) $m.qualification.tools[0].sourceCommit = ('1' * 40) }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $foreignRevision 'manifest.json') -Source $feedGuard } 'produced for source' 'a qualification result for another source commit is refused'

    $wrongIdentity = Copy-Candidate $prereleaseDir 'qualification-other-identity-candidate'
    Update-Manifest $wrongIdentity { param($m) $m.qualification.tools[0].packageId = 'Other.Tool' }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $wrongIdentity 'manifest.json') -Source $feedGuard } 'different package identity|single qualification' 'a qualification result naming another package identity is refused'
    $extraResult = Copy-Candidate $prereleaseDir 'extra-qualification-result-candidate'
    Update-Manifest $extraResult { param($m) $copy = $m.qualification.tools[0] | ConvertTo-Json -Depth 32 | ConvertFrom-Json; $copy.key = 'foreign-tool'; $m.qualification.tools = @($m.qualification.tools) + $copy }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $extraResult 'manifest.json') -Source $feedGuard } 'foreign or duplicate results' 'an extra foreign qualification result is refused before any push'

    $parentCommit = (& git -C $root rev-parse 'HEAD~1').Trim()
    $descendant = Copy-Candidate $prereleaseDir 'documentation-descendant-candidate'
    Update-Manifest $descendant { param($m) $m.sourceCommit = $parentCommit; foreach ($tool in $m.qualification.tools) { $tool.sourceCommit = $parentCommit } }
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $descendant 'manifest.json') -Source $feedGuard } 'is not the recorded candidate source commit' 'a checkout that is not exactly the candidate commit is refused, even as a descendant'
    Assert-Check ($script:pushCalls.Count -eq 0) 'the official-candidate refusals reach no push'

    Assert-Throws { Get-FeedIdentity -Source 'http://feed.invalid/v3/index.json' } 'https' 'a non-HTTPS remote feed is refused'
    Assert-Throws { Get-FeedIdentity -Source 'https://feed.invalid/v3/index.json?api_key=abc' } 'query string' 'a remote feed carrying a credential in its query is refused'
    $caseA = (Get-FeedIdentity -Source 'https://feed.invalid/Path/Index.json').identitySha256
    $caseB = (Get-FeedIdentity -Source 'https://feed.invalid/path/index.json').identitySha256
    $sameEndpoint = (Get-FeedIdentity -Source 'https://FEED.invalid/Path/Index.json/').identitySha256
    Assert-Check ($caseA -cne $caseB) 'remote feed identity keeps path case: distinct endpoints are never merged'
    Assert-Check ($caseA -ceq $sameEndpoint) 'remote feed identity ignores host case and a trailing slash only'
    Assert-Throws { Get-FeedIdentity -Source 'https://user:secret@feed.invalid/v3/index.json' } 'must not embed credentials' 'a feed URL with embedded credentials is refused'

    Write-Output "== Real local publication, failure and resume"
    $script:pushCalls.Clear()
    $feedA = New-Fixture 'feed-a'
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-PushSeam)
    $first = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedA
    $expectedNames = @(Get-ChildItem -LiteralPath (Join-Path $prereleaseDir 'packages') -Filter '*.nupkg' | ForEach-Object Name) | Sort-Object
    $feedNames = @(Get-ChildItem -LiteralPath $feedA -Filter '*.nupkg' | ForEach-Object Name) | Sort-Object
    Assert-Check ($first.status -eq 'complete' -and $script:pushCalls.Count -eq 2) 'a complete prerelease candidate publishes both active packages with real pushes'
    Assert-Check ((Compare-Object $expectedNames $feedNames -CaseSensitive | Measure-Object).Count -eq 0 -and $feedNames.Count -eq 2) 'the feed contains exactly the registered package set and nothing else'
    $script:pushCalls.Clear()
    $again = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedA
    Assert-Check ($again.status -eq 'complete' -and $script:pushCalls.Count -eq 0) 'rerunning a complete publication pushes nothing'

    $feedB = New-Fixture 'feed-b'
    $script:pushCalls.Clear()
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-PushSeam 'DotNetAiWorkbench.AgentTrace.Tool' 'fail')
    $partial = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedB
    $sortedIds = @($partial.packages | ForEach-Object packageId)
    Assert-Check ($partial.status -eq 'incomplete') 'a controlled second-package failure is reported as incomplete'
    Assert-Check ((Get-PackageOutcome $partial 'DotNetAiWorkbench.AgentTrace.Tool') -eq 'failed') 'the failing package is recorded as failed'
    Assert-Check (@($partial.packages | Where-Object { $_.status -eq 'pushed' }).Count -eq 1 -and @($partial.packages).Count -eq 2) 'the earlier package stays pushed when the last registered package fails'
    $record = Read-JsonFile -Path $partial.recordPath
    Assert-Check (@($record.packages | Where-Object status -eq 'pushed').Count -ge 1) 'the durable record preserves completed pushes'
    Assert-Check (@(Get-ChildItem -LiteralPath $feedB -Filter '*.nupkg').Count -lt 2) 'the feed is partial after the failure'

    $script:pushCalls.Clear()
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-PushSeam)
    $resumed = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedB
    Assert-Check ($resumed.status -eq 'complete') 'resume against the same candidate and feed completes publication'
    Assert-Check ($script:pushCalls.Count -eq (2 - @($record.packages | Where-Object status -eq 'pushed').Count)) 'resume pushes only the packages not previously confirmed'
    Assert-Check ((Compare-Object $expectedNames @(Get-ChildItem -LiteralPath $feedB -Filter '*.nupkg' | ForEach-Object Name) -CaseSensitive | Measure-Object).Count -eq 0) 'the resumed feed holds the exact complete set'

    $feedC = New-Fixture 'feed-c'
    $script:pushCalls.Clear()
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-PushSeam)
    $separate = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedC
    Assert-Check ($separate.status -eq 'complete' -and $script:pushCalls.Count -eq 2) 'a success in one feed is never reused as evidence for another feed'

    Write-Output "== Conflicting and ambiguous package identities"
    $feedConflict = New-Fixture 'feed-conflict'
    $conflictPackage = Get-ChildItem -LiteralPath (Join-Path $prereleaseDir 'packages') -Filter 'DotNetAiWorkbench.Autoformat.Tool.*.nupkg' | Select-Object -First 1
    $conflictTarget = Join-Path $feedConflict $conflictPackage.Name
    Copy-Item -LiteralPath (Get-ChildItem -LiteralPath (Join-Path $prereleaseDir 'packages') -Filter 'DotNetAiWorkbench.AgentTrace.Tool.*.nupkg').FullName -Destination $conflictTarget
    $conflictBefore = Get-FileSha256Hex -Path $conflictTarget
    $script:pushCalls.Clear()
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-PushSeam)
    $conflicted = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedConflict
    Assert-Check ($conflicted.status -eq 'incomplete' -and (Get-PackageOutcome $conflicted 'DotNetAiWorkbench.Autoformat.Tool') -eq 'conflict') 'an unrelated same-identity package is a conflict, not success'
    Assert-Check ((Get-FileSha256Hex -Path $conflictTarget) -ceq $conflictBefore) 'the conflicting existing package is never overwritten'
    Assert-Check (-not ($script:pushCalls -contains $conflictPackage.Name)) 'the conflicting package is not pushed over the existing file'
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedConflict -OperatorReconciledPackage 'DotNetAiWorkbench.AgentTrace.Tool' } 'no ambiguous or conflicting outcome' 'reconciliation is refused for a package without a conflicting outcome'
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedConflict -OperatorReconciledPackage 'DotNetAiWorkbench.Autoformat.Tool' } 'identical bytes' 'operator reconciliation cannot assert identity that the local feed does not hold'

    $feedAmbiguous = New-Fixture 'feed-ambiguous'
    $script:pushCalls.Clear()
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-PushSeam 'DotNetAiWorkbench.Autoformat.Tool' 'ambiguous-written')
    $lost = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedAmbiguous
    Assert-Check ((Get-PackageOutcome $lost 'DotNetAiWorkbench.Autoformat.Tool') -eq 'already-present') 'a push that wrote identical bytes before reporting failure is confirmed by hash equivalence'
    Assert-Check ($lost.status -eq 'complete') 'publication completes once the identical bytes are confirmed'

    $feedSilent = New-Fixture 'feed-silent'
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-PushSeam 'DotNetAiWorkbench.Autoformat.Tool' 'silent-success')
    $silent = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedSilent
    Assert-Check ((Get-PackageOutcome $silent 'DotNetAiWorkbench.Autoformat.Tool') -eq 'ambiguous' -and $silent.status -eq 'incomplete') 'a reported success without the exact bytes is never treated as complete'

    Write-Output "== Remote ambiguity, reconciliation evidence and interrupted attempts (seams only, no network)"
    $remoteSource = 'https://feed.invalid/v3/index.json'
    $remoteFeed = Get-FeedIdentity -Source $remoteSource
    $manifestSha = Get-FileSha256Hex -Path (Join-Path $prereleaseDir 'manifest.json')
    $toolPackage = @((Read-JsonFile -Path (Join-Path $prereleaseDir 'manifest.json')).packages | Where-Object { $_.packageId -ceq 'DotNetAiWorkbench.Autoformat.Tool' })[0]
    $script:pushCalls.Clear()
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-RemoteSeam 'DotNetAiWorkbench.Autoformat.Tool')
    $remoteAmbiguous = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $remoteSource
    Assert-Check ($remoteAmbiguous.status -eq 'incomplete' -and (Get-PackageOutcome $remoteAmbiguous 'DotNetAiWorkbench.Autoformat.Tool') -eq 'ambiguous') 'an unacknowledged remote failure is ambiguous, not failed or confirmed'
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $remoteSource -OperatorReconciledPackage 'DotNetAiWorkbench.Autoformat.Tool' } 'requires -ReconciliationEvidence' 'remote reconciliation without evidence is refused'
    $evidenceFile = Join-Path $workspace 'reconciliation-wrong.json'
    Write-AtomicJson -Path $evidenceFile -Value ([ordered]@{ schemaVersion = 1; packageId = 'DotNetAiWorkbench.Autoformat.Tool'; sha256 = ('f' * 64); feedIdentitySha256 = $remoteFeed.identitySha256; manifestSha256 = $manifestSha; reconciledBy = 'harness'; evidence = 'harness listing' })
    Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $remoteSource -OperatorReconciledPackage 'DotNetAiWorkbench.Autoformat.Tool' -ReconciliationEvidence $evidenceFile } 'does not match' 'reconciliation evidence for other bytes is refused'
    $evidenceFile = Join-Path $workspace 'reconciliation.json'
    Write-AtomicJson -Path $evidenceFile -Value ([ordered]@{ schemaVersion = 1; packageId = 'DotNetAiWorkbench.Autoformat.Tool'; sha256 = $toolPackage.sha256; feedIdentitySha256 = $remoteFeed.identitySha256; manifestSha256 = $manifestSha; reconciledBy = 'harness'; evidence = 'harness-simulated feed listing for the exact package' })
    $script:pushCalls.Clear()
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-RemoteSeam)
    $remoteReconciled = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $remoteSource -OperatorReconciledPackage 'DotNetAiWorkbench.Autoformat.Tool' -ReconciliationEvidence $evidenceFile
    Assert-Check ((Get-PackageOutcome $remoteReconciled 'DotNetAiWorkbench.Autoformat.Tool') -eq 'operator-reconciled' -and $remoteReconciled.status -eq 'complete') 'evidence-backed reconciliation confirms the exact package and completes the remote candidate'
    Assert-Check ($script:pushCalls.Count -eq 1 -and -not ($script:pushCalls -contains $toolPackage.fileName)) 'reconciliation never re-pushes the reconciled package; the other package is pushed'

    $interruptedSource = 'https://feed.invalid/interrupted/v3/index.json'
    Set-WorkbenchPublicationPushOperation -ScriptBlock { param([string] $PackagePath, [string] $Source, [string] $ApiKey) throw 'simulated process interruption during push' }
    try { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $interruptedSource | Out-Null } catch { }
    $script:pushCalls.Clear()
    Set-WorkbenchPublicationPushOperation -ScriptBlock (New-RemoteSeam)
    $afterInterruption = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $interruptedSource
    $firstPackage = @($afterInterruption.packages)[0]
    Assert-Check ($afterInterruption.status -eq 'incomplete' -and $firstPackage.status -eq 'ambiguous') 'a push interrupted before its outcome was recorded is ambiguous on resume'
    Assert-Check (-not ($script:pushCalls -contains $firstPackage.fileName)) 'the interrupted remote package is not blindly re-pushed'

    Write-Output "== Credentials and records"
    $secret = 'M0035-TEST-KEY-' + [guid]::NewGuid().ToString('N')
    $feedKey = New-Fixture 'feed-key'
    Set-WorkbenchPublicationPushOperation -ScriptBlock { param([string] $PackagePath, [string] $Source, [string] $ApiKey) [pscustomobject]@{ ExitCode = 0; Output = "pushed with $ApiKey" } }
    Copy-Item -LiteralPath (Get-ChildItem -LiteralPath (Join-Path $prereleaseDir 'packages') -Filter '*.nupkg' | Select-Object -First 1).FullName -Destination $feedKey
    $keyed = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $prereleaseDir 'manifest.json') -Source $feedKey -ApiKey $secret
    $recordText = Get-Content -LiteralPath $keyed.recordPath -Raw
    $manifestText = Get-Content -LiteralPath (Join-Path $prereleaseDir 'manifest.json') -Raw
    Assert-Check (-not $recordText.Contains($secret) -and -not $manifestText.Contains($secret)) 'credentials never enter the publication record or the manifest'
    $keyedJson = ($keyed | ConvertTo-Json -Depth 8)
    Assert-Check (-not $keyedJson.Contains($secret)) 'credentials never enter the operator-facing result'
    Set-WorkbenchPublicationPushOperation -ScriptBlock $null

    if ($stableDir) {
        Write-Output "== Explicit stable opt-in"
        $feedStable = New-Fixture 'feed-stable'
        Assert-Throws { Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $stableDir 'manifest.json') -Source $feedStable } 'explicit -Stable' 'a stable candidate is refused without the explicit switch'
        Assert-Check (@(Get-ChildItem -LiteralPath $feedStable -Force).Count -eq 0) 'the refused stable publication leaves the feed untouched'
        Set-WorkbenchPublicationPushOperation -ScriptBlock (New-PushSeam)
        $stableResult = Invoke-WorkbenchPublication -Root $root -ManifestPath (Join-Path $stableDir 'manifest.json') -Source $feedStable -Stable
        Assert-Check ($stableResult.status -eq 'complete' -and $stableResult.mode -eq 'stable') 'an explicit -Stable publication of the stable candidate completes to a disposable feed'
        Set-WorkbenchPublicationPushOperation -ScriptBlock $null
    }
}
finally {
    Set-WorkbenchPublicationPushOperation -ScriptBlock $null
    if (Test-Path -LiteralPath $workspace) { Remove-Item -LiteralPath $workspace -Recurse -Force }
}

Write-Output "Release infrastructure checks: $script:passes passed, $($script:failures.Count) failed."
if ($script:failures.Count -gt 0) { exit 1 }
