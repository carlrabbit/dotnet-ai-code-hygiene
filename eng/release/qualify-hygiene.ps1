# Installed-consumer qualification for DotNetAiCodeHygiene.Tool (M0035).
# Adapted from the M0025/M0026 installed-consumer gate. It installs the exact candidate from an isolated feed and
# drives the installed `dotnet-hygiene` shim through bootstrap, baseline acceptance, update, check, review, format,
# normalize, historical-profile rejection without mutation, cross-project relationship review, and read-only exhaustive audit.
# Autoformat behavior is qualified by qualify-autoformat.ps1; the Hygiene shim is invoked by its full path.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Root,
    [Parameter(Mandatory)][string] $PackagePath,
    [Parameter(Mandatory)][string] $PackageId,
    [Parameter(Mandatory)][string] $Version,
    [Parameter(Mandatory)][string] $Command,
    [Parameter(Mandatory)][string] $SourceCommit,
    [Parameter(Mandatory)][string] $ResultPath
)

$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReleaseCommon.psm1') -Force
Import-Module (Join-Path $PSScriptRoot 'Qualification.psm1') -Force
$workspace = New-QualificationWorkspace -Name 'hygiene'
$tierRoot = $workspace.Root
$consumer = Join-Path $tierRoot 'consumer'
$migration = Join-Path $tierRoot 'migration'
$relationshipConsumer = Join-Path $tierRoot 'relationship-consumer'
$nugetConfig = $workspace.NuGetConfig
New-Item -ItemType Directory -Force -Path $consumer, $migration, $relationshipConsumer | Out-Null
$scenarios = [System.Collections.Generic.List[string]]::new()
$oldSkipUpdate = $env:DOTNET_HYGIENE_SKIP_UPDATE
$env:DOTNET_HYGIENE_SKIP_UPDATE = '1'
try {
    $metadata = Assert-PackageIdentity -PackagePath $PackagePath -PackageId $PackageId -Version $Version -Command $Command
    $packageSha256 = Get-FileSha256Hex -Path $PackagePath
    Set-QualificationFeed -Workspace $workspace -PackagePath $PackagePath -PackageId $PackageId
    $shim = Install-CandidateTool -Workspace $workspace -PackageId $PackageId -Version $Version -Command $Command
    $shimSha256 = (Get-FileHash -LiteralPath $shim -Algorithm SHA256).Hash.ToLowerInvariant()
    $scenarios.Add('exact-candidate-install')
    Assert-InstalledVersion -Shim $shim -ExpectedVersion $Version
    $scenarios.Add('full-prerelease-version')
    $help = Invoke-InstalledShim -Shim $shim -Arguments @('--help')
    if ($help.ExitCode -ne 0 -or $help.Output -notmatch 'bootstrap') { throw 'Installed Hygiene command surface unavailable.' }
    $scenarios.Add('help')
    $skill = Assert-EmbeddedSkillMatchesCommit -Shim $shim -Root $Root -Commit $SourceCommit -SkillPath 'src/DotNetAiCodeHygiene.Cli/Skill/SKILL.md'
    $scenarios.Add('embedded-skill-bytes-match-source-commit')

    # Hygiene commands are invoked through the exact installed shim, never through a PATH lookup or repository binary.
    $script:HygieneShim = $shim
    function Invoke-Hygiene { & $script:HygieneShim @args }

    # Preview installations never replace themselves automatically; discovery is not consulted and no channel switch occurs.
    # The scenario applies to prerelease candidates only; a stable candidate is never exercised against live discovery here.
    if ($Version -match '-') {
    $previewRoot = Join-Path $tierRoot 'preview-status'
    New-Item -ItemType Directory -Force -Path $previewRoot | Out-Null
    Push-Location $previewRoot
    try {
        git init -q -b main
        git config user.email hygiene-m0035@example.invalid
        git config user.name 'M0035 Hygiene Preview'
        Set-Content -NoNewline -Path Sample.cs -Value 'public class Sample { }'
        git add Sample.cs; git commit -q -m 'preview fixture' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not establish the preview-status checkpoint.' }
        $previousSkip = $env:DOTNET_HYGIENE_SKIP_UPDATE
        Remove-Item Env:\DOTNET_HYGIENE_SKIP_UPDATE -ErrorAction SilentlyContinue
        try { $previewRun = Invoke-Hygiene --output json }
        finally { $env:DOTNET_HYGIENE_SKIP_UPDATE = $previousSkip }
        $previewReport = (@($previewRun) -join "`n") | ConvertFrom-Json -Depth 64
        if ($previewReport.releaseUpdate.status -ne 'preview-installation' -or $previewReport.releaseUpdate.currentVersion -cne $Version) { throw "Installed preview did not report explicit-update status (got '$($previewReport.releaseUpdate.status)')." }
    }
    finally { Pop-Location }
    $scenarios.Add('preview-installation-not-auto-replaced')
    }

    Push-Location $consumer
    try {
        git init -q -b main
        git config user.email hygiene-m0025@example.invalid
        git config user.name 'M0025 Installed Consumer'
        Set-Content -NoNewline -Path .gitignore -Value "**/bin/`n**/obj/`n**/.hygiene/.state/`n"
        Set-Content -NoNewline -Path Consumer.csproj -Value '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>'
        Set-Content -NoNewline -Path Sample.cs -Value 'using System; public class Sample{public object Create(){return new object();}}'
        dotnet restore .\Consumer.csproj --configfile $nugetConfig | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Consumer project restore failed.' }
        git add .gitignore Consumer.csproj Sample.cs
        git commit -m 'consumer baseline' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit clean consumer checkpoint.' }

        $bootstrap = Invoke-Hygiene bootstrap --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or $bootstrap.status -ne 'approval-required' -or $bootstrap.lifecycle -ne 'bootstrap') { throw 'Installed bootstrap did not prepare an approval-required v3 profile baseline.' }
        $profile = Get-Content -LiteralPath .hygiene/profile.json -Raw | ConvertFrom-Json
        if ($profile.version -ne 3) { throw 'Installed bootstrap did not write profile v3.' }
        # Current ownership (M0027 and later): Hygiene's MSBuild profile is imported from Directory.Build.props, and the
        # mechanical EditorConfig block is owned by Autoformat. Bootstrap must not write Hygiene markers into .editorconfig.
        if (-not (Test-Path -LiteralPath .hygiene/profile/Hygiene.props -PathType Leaf)) { throw 'Installed bootstrap did not write the Hygiene MSBuild profile.' }
        if ((Get-Content -LiteralPath Directory.Build.props -Raw) -notmatch [regex]::Escape('.hygiene/profile/Hygiene.props')) { throw 'Installed bootstrap did not import the Hygiene MSBuild profile.' }
        $editor = Get-Content -LiteralPath .editorconfig -Raw
        if ($editor -notmatch '(?m)^# autoformat profile:begin$' -or $editor -match '(?m)^# hygiene profile:' -or $editor -match '<!-- hygiene profile:' -or $editor -notmatch 'dotnet_diagnostic.IDE0090.severity = warning' -or $editor -notmatch 'csharp_style_implicit_object_creation_when_type_is_apparent = true' -or $editor -match 'dotnet_style_object_creation_when_type_is_apparent' -or $editor -notmatch 'csharp_preferred_modifier_order = public,private,protected,internal,file,static,extern,new,virtual,abstract,sealed,override,readonly,unsafe,required,volatile,async' -or $editor -match 'dotnet_diagnostic.IDE0071.severity') { throw 'Installed bootstrap did not generate the corrected v3 EditorConfig profile and modifier order.' }
        if (-not (Test-Path -LiteralPath $bootstrap.reportPath)) { throw 'Installed bootstrap omitted its source-bound baseline report.' }
        git add -A
        git commit -m 'accept reviewed profile artifacts' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not establish the clean profile checkpoint.' }
        Invoke-Hygiene baseline accept --approver 'Isolated M0025 fixture reviewer' --report-sha256 $bootstrap.reportSha256 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'The exact installed bootstrap report could not be accepted in the isolated fixture.' }

        Set-Content -NoNewline -Path Sample.cs -Value 'using System; public class Sample{public object Create(){return new object();}}'
        git add Sample.cs; git commit -m 'manual format input' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit clean manual format input.' }
        $formatBefore = Get-Content -LiteralPath Sample.cs -Raw
        $formatResult = Invoke-Hygiene format --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or $formatResult.targetCount -ne 1 -or $formatResult.changedPaths -notcontains 'Sample.cs' -or (Get-Content -LiteralPath Sample.cs -Raw) -ceq $formatBefore) { throw 'Installed Hygiene format did not mutate and report the selected source.' }
        git add Sample.cs; git commit -m 'formatted sample' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit clean formatted source.' }

        Set-Content -NoNewline -Path Sample.cs -Value 'public class Sample{public object Create = new object();}'
        git add Sample.cs; git commit -m 'manual normalize input' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit clean manual normalize input.' }
        Invoke-Hygiene normalize | Out-Null
        if ($LASTEXITCODE -ne 0 -or (Get-Content -Raw Sample.cs) -notmatch 'Create = new\(\);') { throw 'Installed SDK style normalization did not apply IDE0090.' }
        git add Sample.cs; git commit -m 'normalized sample' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit clean normalized source.' }

        Set-Content -NoNewline -Path Sample.cs -Value @'
public class Sample
{
#pragma warning disable IDE0090 // This explicit construction is required by the serializer contract.
    public object Explicit = new object();
#pragma warning restore IDE0090
    public object Ordinary = new object();
    public int Count = default(int);
}
'@
        git add Sample.cs; git commit -m 'native suppression fixture' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit clean native suppression fixture.' }
        $nativeCheck = Invoke-Hygiene check --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or @($nativeCheck.findings | Where-Object { $_.ruleId -eq 'modernization.source-exception' }).Count -ne 0) { throw 'The valid installed IDE0090 suppression was reported stale or malformed.' }
        Invoke-Hygiene normalize | Out-Null
        $nativeNormalized = Get-Content -LiteralPath Sample.cs -Raw
        if ($LASTEXITCODE -ne 0 -or $nativeNormalized -notmatch 'Explicit = new object\(\)' -or $nativeNormalized -notmatch 'Ordinary = new\(\)' -or $nativeNormalized -notmatch 'Count = default;') { throw 'The IDE0090 suppression affected unrelated fixes or allowed its intended diagnostic through.' }
        git add Sample.cs; git commit -m 'normalized native suppression fixture' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit normalized native suppression fixture.' }
        Set-Content -NoNewline -Path Sample.cs -Value "#pragma warning disable IDE0090 // This explicit construction is required by the serializer contract.`npublic class Sample { public object Value = new(); }`n#pragma warning restore IDE0090`n"
        $ineffective = Invoke-Hygiene check --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or -not ($ineffective.findings | Where-Object { $_.ruleId -eq 'modernization.source-exception' -and $_.message -match 'Ineffective or stale' })) { throw 'The installed tool did not report an ineffective IDE0090 suppression.' }
        git checkout -- Sample.cs
        if ($LASTEXITCODE -ne 0) { throw 'Could not restore the clean installed suppression fixture.' }

        Set-Content -NoNewline -Path .editorconfig -Value "root = true`n[*.cs]`ncsharp_style_var_for_built_in_types = false:warning`ncsharp_style_var_when_type_is_apparent = false:warning`ncsharp_style_var_elsewhere = false:warning`n[Exact.cs]`ncsharp_style_var_for_built_in_types = true:warning`ncsharp_style_var_when_type_is_apparent = false:warning`n"
        Set-Content -NoNewline -Path Sample.cs -Value @'
public class Sample
{
    public void Run()
    {
        // hygiene:retain modernization.var-style -- The inferred framework type is required at this interop boundary.
        var retained = System.DateTime.Now; var reviewed = System.DateTime.UtcNow;
    }
}
'@
        Set-Content -NoNewline -Path Exact.cs -Value @'
#pragma warning disable IDE0007 // This explicit type is required at the interop boundary.
public class Exact { public void Run() { var apparent = new Widget(); int retained = 1; } }
#pragma warning restore IDE0007
public class Widget { }
'@
        Set-Content -NoNewline -Path Closing.cs -Value @'
public class Closing
{
    public void Run()
    {
        var earlier = 42;

        // hygiene:retain modernization.var-style -- Explicit typing is required by an interoperability constraint.
    }
}
'@
        git add .editorconfig Sample.cs Exact.cs Closing.cs; git commit -m 'source-owned exception fixture' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit clean source-exception fixture.' }
        $review = Invoke-Hygiene check --review-all --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0) { throw 'Installed review-all check failed on the exception fixture.' }
        $varReview = $review.reviewBatches | Where-Object ruleId -eq 'modernization.var-style'
        if (-not $varReview -or -not ($varReview.items | Where-Object { $_.path -eq 'Sample.cs' -and $_.summary -match 'source-owned retention exception' })) { throw 'A valid source-owned exception did not exclude only its candidate from the normal review sample.' }
        $reviewOccurrences = @($varReview.items | ForEach-Object { $_.occurrences })
        if (-not ($reviewOccurrences | Where-Object { $_.path -eq 'Sample.cs' -and $_.originalSyntax -match 'reviewed =' }) -or ($reviewOccurrences | Where-Object { $_.path -eq 'Sample.cs' -and $_.originalSyntax -match 'retained =' })) { throw 'Installed hygiene retention did not attach to only the first same-line syntax subject.' }
        if (-not ($reviewOccurrences | Where-Object { $_.path -eq 'Exact.cs' -and $_.diagnosticId -eq 'IDE0008' }) -or ($reviewOccurrences | Where-Object { $_.path -eq 'Exact.cs' -and $_.diagnosticId -eq 'IDE0007' })) { throw 'Installed native pragma did not suppress only its exact modernization diagnostic identity.' }
        if (-not ($reviewOccurrences | Where-Object { $_.path -eq 'Closing.cs' -and $_.originalSyntax -match 'earlier = 42' })) { throw 'Installed review omitted the earlier candidate when a retention comment preceded the method closing brace.' }
        if (-not ($review.findings | Where-Object { $_.ruleId -eq 'modernization.source-exception' -and $_.path -eq 'Closing.cs' -and $_.message -match 'Malformed' })) { throw 'Installed hygiene check did not report the closing-brace annotation as unattached.' }
        if (Test-Path -LiteralPath '.hygiene/.state/modernization-decisions.json') { throw 'Installed tool created retired durable modernization verdict state.' }
        $dirtyBefore = Get-Content -LiteralPath Sample.cs -Raw
        Set-Content -NoNewline -Path Sample.cs -Value ($dirtyBefore + "`npublic object Dirty(){return new object();}`n")
        $dirtySource = Get-Content -LiteralPath Sample.cs -Raw
        $beforeRemovedCheck = (Get-FileHash -LiteralPath Sample.cs -Algorithm SHA256).Hash
        $removedCheck = Invoke-Hygiene format --check --output json 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0 -or (Get-FileHash -LiteralPath Sample.cs -Algorithm SHA256).Hash -ne $beforeRemovedCheck) { throw 'Removed Hygiene formatter --check was accepted or changed source.' }
        $dirtyMutation = Invoke-Hygiene format --output json 2>&1
        if ($LASTEXITCODE -ne 3 -or (Get-Content -LiteralPath Sample.cs -Raw) -cne $dirtySource) { throw 'A dirty mutating formatter did not stop without changing source.' }
        git checkout -- Sample.cs
        if ($LASTEXITCODE -ne 0) { throw 'Could not restore the isolated dirty consumer fixture.' }
    }
    finally { Pop-Location }
    $scenarios.Add("bootstrap-approval-update-check-review-format-normalize-native-suppression-and-source-exceptions")
    # Current-profile-only boundary: an installed update of a historical profile marker fails with the unsupported-profile
    # code, before any mutation. No migration is attempted and the repository state is byte-identical afterwards.
    Push-Location $migration
    try {
        git init -q -b main
        git config user.email hygiene-m0035@example.invalid
        git config user.name 'M0035 Installed Boundary'
        Set-Content -NoNewline -Path .gitignore -Value "**/bin/`n**/obj/`n**/.hygiene/.state/`n"
        New-Item -ItemType Directory -Force src, .hygiene | Out-Null
        Set-Content -NoNewline -Path src\Consumer.csproj -Value '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>'
        Set-Content -NoNewline -Path src\Sample.cs -Value 'public class Sample { }'
        Set-Content -NoNewline -Path .hygiene\profile.json -Value "{`n  `"schemaVersion`": 1,`n  `"profile`": `"dotnet-11`",`n  `"version`": 2`n}"
        Set-Content -NoNewline -Path .hygiene\config.json -Value '{"schemaVersion":1,"disabledRules":["docs.summary.quality.review"]}'
        dotnet restore .\src\Consumer.csproj --configfile $nugetConfig | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Historical-boundary consumer restore failed.' }
        git add .; git commit -m 'historical profile input' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit the historical profile fixture.' }
        $statusBefore = (git status --porcelain --untracked-files=all) -join "`n"
        $markerBefore = Get-Content -Raw .hygiene\profile.json
        Invoke-Hygiene update --output json 2>&1 | Out-Null
        if ($LASTEXITCODE -ne 3) { throw "Installed update of a historical profile exited $LASTEXITCODE instead of the unsupported-profile code 3." }
        if ((Get-Content -Raw .hygiene\profile.json) -cne $markerBefore) { throw 'Installed update rewrote a historical profile marker.' }
        if (((git status --porcelain --untracked-files=all) -join "`n") -cne $statusBefore) { throw 'Installed update of a historical profile changed repository files.' }
    }
    finally { Pop-Location }
    $scenarios.Add("historical-profile-rejected-without-mutation")
    Push-Location $relationshipConsumer
    try {
        git init -q -b main
        git config user.email hygiene-m0025@example.invalid
        git config user.name 'M0025 Relationship Consumer'
        Set-Content -NoNewline -Path .gitignore -Value "**/bin/`n**/obj/`n**/.hygiene/.state/`n"
        New-Item -ItemType Directory -Force Provider, Consumer | Out-Null
        Set-Content -NoNewline -Path Provider\Provider.csproj -Value '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework><AssemblyName>ProviderLib</AssemblyName></PropertyGroup></Project>'
        Set-Content -NoNewline -Path Provider\Provider.cs -Value 'namespace ProviderLib; public sealed class Provider { public string GetValue() => "v1"; }'
        Set-Content -NoNewline -Path Consumer\Consumer.csproj -Value '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include="..\Provider\Provider.csproj" /></ItemGroup></Project>'
        Set-Content -NoNewline -Path Consumer\Service.cs -Value 'using ProviderLib; public sealed class ConsumerService { public string Read() => new Provider().GetValue(); }'
        dotnet restore .\Consumer\Consumer.csproj --configfile $nugetConfig | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'M0025 relationship consumer restore failed.' }
        git add -A; git commit -m 'relationship consumer baseline' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit M0025 relationship baseline.' }
        $bootstrap = Invoke-Hygiene bootstrap --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or $bootstrap.status -ne 'approval-required') { throw 'Installed M0025 bootstrap did not create an approval-required baseline.' }
        git add -A; git commit -m 'reviewed M0025 profile artifacts' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit M0025 reviewed profile artifacts.' }
        Invoke-Hygiene baseline accept --approver 'Isolated M0025 fixture reviewer' --report-sha256 $bootstrap.reportSha256 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Installed M0025 baseline acceptance failed.' }

        Set-Content -NoNewline -Path Provider\Provider.cs -Value 'namespace ProviderLib; public sealed class Provider { public string GetDisplayValue() => "v2"; }'
        Set-Content -NoNewline -Path Consumer\Service.cs -Value 'using ProviderLib; public sealed class ConsumerService { public string Read() => new Provider().GetDisplayValue(); }'
        git add Provider\Provider.cs Consumer\Service.cs; git commit -m 'change provider contract and consumer' | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not commit M0025 cross-project change.' }
        $base = (git rev-parse HEAD^).Trim()
        $review = Invoke-Hygiene check --base $base --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0) { throw 'Installed Invoke-Hygiene check failed on the M0025 relationship change.' }
        $boundary = $review.reviewBatches | Where-Object ruleId -eq 'architecture.boundary.ownership'
        $related = @($boundary.items | Where-Object { $_.relatedAnchors.Count -gt 0 })
        if (-not $boundary -or $boundary.sampleCount -lt 1 -or -not $related) { throw 'Installed consumer did not report selected cross-project boundary review work.' }
        # Select the relationship obligation by the changed provider path it must relate to, not by array position.
        $relatedItem = $related | Where-Object { @($_.relatedAnchors | ForEach-Object path) -contains 'Provider/Provider.cs' } | Select-Object -First 1
        if (-not $relatedItem) { throw 'Installed consumer reported no relationship obligation related to the changed provider contract.' }
        if ($relatedItem.evidence.Count -lt 2 -or $relatedItem.contextStatus -ne 'available') { throw "Installed relationship review did not include bounded evidence from both projects (status=$($relatedItem.contextStatus), excerpts=$($relatedItem.evidence.Count), missing=$($relatedItem.missingEvidence -join '; '), relatedPaths=$((@($relatedItem.relatedAnchors | ForEach-Object path) -join ', ')))." }
        if (($review.reviewBatches | Where-Object { $_.ruleId -in @('architecture.abstraction.necessity','architecture.indirection.value','architecture.responsibility.cohesion','architecture.boundary.ownership','architecture.authority.uniqueness','architecture.lifecycle.binding','architecture.mechanism.explicitness','behavior.error.contract','behavior.validation.boundary','behavior.state.consistency','behavior.resource.ownership','tests.assertion.effectiveness','tests.change-contract.coverage','tests.isolation.coupling','docs.summary.quality.review','docs.summary.language.german.review','comments.intent.review') } | ForEach-Object sampleCount | Measure-Object -Sum).Sum -gt 10) { throw 'Installed consumer exceeded the shared ten-obligation portfolio budget.' }
        Invoke-Hygiene review accept $boundary.handle $relatedItem.id | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Installed consumer could not accept the selected relationship obligation.' }
        $afterAcceptance = Invoke-Hygiene check --base $base --output json | ConvertFrom-Json
        $afterBoundary = $afterAcceptance.reviewBatches | Where-Object ruleId -eq 'architecture.boundary.ownership'
        if ($LASTEXITCODE -ne 0 -or @($afterBoundary.items | Where-Object id -eq $relatedItem.id).Count -ne 0) { throw 'Same-gate accepted relationship work was not suppressed without a replacement obligation.' }

        $protectedPaths = @('Provider/Provider.cs','Consumer/Service.cs','.git/index','.hygiene/profile.json','.hygiene/.state/latest-run.json','.hygiene/.state/gate-reviews.json')
        $protectedBefore = @{}
        foreach ($path in $protectedPaths) { if (Test-Path -LiteralPath $path) { $protectedBefore[$path] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash } }
        $audit = Join-Path $tierRoot 'm0025-audit'
        $auditStart = Invoke-Hygiene --yolo-all --attest-explicit-task --report-dir $audit --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or $auditStart.status -ne 'collecting') { throw 'Installed exhaustive audit did not start after explicit task attestation.' }
        $auditRun = $auditStart.auditDirectory
        $auditWork = Invoke-Hygiene audit next --run $auditRun --output json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or $null -eq $auditWork) { throw 'Installed exhaustive audit did not produce bounded next work.' }
        foreach ($path in $protectedPaths) { if ($protectedBefore.ContainsKey($path) -and (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $protectedBefore[$path]) { throw "Exhaustive audit modified protected file '$path'." } }
    }
    finally { Pop-Location }
    $scenarios.Add("cross-project-relationship-review-acceptance-and-read-only-exhaustive-audit")

    $result = [pscustomobject]@{
        key = 'hygiene'
        packageId = $PackageId
        version = $Version
        command = $Command
        packageFileName = $metadata.FileName
        packageSha256 = $packageSha256
        sourceCommit = $SourceCommit
        qualificationSchemaVersion = 2
        installedShimSha256 = $shimSha256
        embeddedSkillSha256 = $skill.sha256
        status = 'passed'
        scenarios = @($scenarios)
    }
    Assert-PackageUnchanged -PackagePath $PackagePath -Sha256 $packageSha256
    Write-AtomicJson -Path $ResultPath -Value $result
}
finally {
    if ($null -eq $oldSkipUpdate) { Remove-Item Env:\DOTNET_HYGIENE_SKIP_UPDATE -ErrorAction SilentlyContinue } else { $env:DOTNET_HYGIENE_SKIP_UPDATE = $oldSkipUpdate }
    Remove-QualificationWorkspace -Workspace $workspace
}
