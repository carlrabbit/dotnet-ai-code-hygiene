# Installed-consumer qualification for DotNetAiWorkbench.Autoformat.Tool (M0035).
# Installs the exact candidate into an isolated tool path and drives the installed `dotnet-autoformat` shim through
# its supported command surface in disposable Git consumer repositories. Scenarios are preserved from the prior
# M0026 and M0025 Autoformat consumer evidence; the shim path replaces the former PATH-dependent invocation.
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
$workspace = New-QualificationWorkspace -Name 'autoformat'
$scenarios = [System.Collections.Generic.List[string]]::new()

function Invoke-Git([string] $Directory, [string[]] $Arguments) {
    $result = Invoke-ReleaseProcess -FilePath 'git' -Arguments $Arguments -WorkingDirectory $Directory
    if ($result.ExitCode -ne 0) { throw "git $($Arguments -join ' ') failed in the consumer fixture: $($result.Output)" }
    $result.Output
}

function Invoke-Shim([string] $Shim, [string] $Directory, [string[]] $Arguments) {
    Invoke-InstalledShim -Shim $Shim -Arguments $Arguments -WorkingDirectory $Directory
}

function Invoke-ShimJson([string] $Shim, [string] $Directory, [string[]] $Arguments) {
    $result = Invoke-Shim $Shim $Directory $Arguments
    if ($result.ExitCode -ne 0) { throw "Installed command '$($Arguments -join ' ')' failed with exit code $($result.ExitCode): $($result.Output)" }
    ConvertFrom-Json $result.Output -Depth 32
}

function New-ConsumerRepository([string] $Path) {
    New-Item -ItemType Directory -Force -Path $Path | Out-Null
    Invoke-Git $Path @('init', '-q', '-b', 'main') | Out-Null
    Invoke-Git $Path @('config', 'user.email', 'm0035-autoformat@example.invalid') | Out-Null
    Invoke-Git $Path @('config', 'user.name', 'M0035 Autoformat Qualification') | Out-Null
    [IO.File]::WriteAllText((Join-Path $Path '.gitignore'), "**/bin/`n**/obj/`n", [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $Path 'Consumer.csproj'), '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>', [Text.UTF8Encoding]::new($false))
}

function Save-Checkpoint([string] $Path, [string] $Message) {
    Invoke-Git $Path @('add', '-A') | Out-Null
    Invoke-Git $Path @('commit', '-q', '-m', $Message) | Out-Null
}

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
    if ($help.ExitCode -ne 0 -or $help.Output -notmatch 'format' -or $help.Output -notmatch 'normalize' -or $help.Output -notmatch 'init') { throw 'Installed Autoformat help did not describe its supported command surface.' }
    $scenarios.Add('help')

    $skill = Assert-EmbeddedSkillMatchesCommit -Shim $shim -Root $Root -Commit $SourceCommit -SkillPath 'src/DotNetAiWorkbench.Autoformat.Cli/Skill/SKILL.md'
    $scenarios.Add('embedded-skill-bytes-match-source-commit')

    # Fresh init, repeat idempotence, explicit whitespace format, explicit normalization and idempotence.
    $consumer = Join-Path $workspace.Root 'consumer'
    New-ConsumerRepository $consumer
    [IO.File]::WriteAllText((Join-Path $consumer 'Sample.cs'), 'using System; public class Sample{public object Create(){return new object();}}', [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $consumer 'FormatOnly.cs'), 'public class FormatOnly{public int Value(){return 1;}}', [Text.UTF8Encoding]::new($false))
    Save-Checkpoint $consumer 'baseline'
    Push-Location $consumer
    try {
        $init = Invoke-ShimJson $shim $consumer @('init', '--output', 'json')
        if ($init.status -ne 'initialized') { throw 'Installed Autoformat fresh init did not report initialized.' }
        $policyHash = (Get-FileHash -LiteralPath (Join-Path $consumer '.editorconfig') -Algorithm SHA256).Hash
        $repeatInit = Invoke-ShimJson $shim $consumer @('init', '--output', 'json')
        if ($repeatInit.status -ne 'ready' -or (Get-FileHash -LiteralPath (Join-Path $consumer '.editorconfig') -Algorithm SHA256).Hash -ne $policyHash) { throw 'Installed Autoformat init was not byte-stable on repeat.' }
        $scenarios.Add('fresh-init-idempotence')
        Save-Checkpoint $consumer 'policy'

        $formatResult = Invoke-ShimJson $shim $consumer @('format', 'FormatOnly.cs', '--output', 'json')
        if ($formatResult.selectedPaths.Count -ne 1 -or $formatResult.changedPaths -notcontains 'FormatOnly.cs') { throw 'Installed Autoformat whitespace mutation did not report the explicit changed file.' }
        $scenarios.Add('explicit-format-write')
        Save-Checkpoint $consumer 'format source'

        $normalizeResult = Invoke-ShimJson $shim $consumer @('normalize', 'Sample.cs', '--output', 'json')
        if ($normalizeResult.selectedPaths.Count -ne 1 -or $normalizeResult.changedPaths -notcontains 'Sample.cs') { throw 'Installed Autoformat explicit normalization did not mutate the selected path.' }
        $scenarios.Add('explicit-normalize-write')
        Save-Checkpoint $consumer 'normalize source'

        $beforeRepeat = Get-FileHash -LiteralPath (Join-Path $consumer 'Sample.cs') -Algorithm SHA256
        $repeat = Invoke-ShimJson $shim $consumer @('normalize', 'Sample.cs', '--output', 'json')
        if ($repeat.changedCount -ne 0 -or (Get-FileHash -LiteralPath (Join-Path $consumer 'Sample.cs') -Algorithm SHA256).Hash -ne $beforeRepeat.Hash) { throw 'Installed Autoformat normalization was not stable on a clean repeat.' }
        $scenarios.Add('normalize-idempotence')

        # Removed switches must be rejected without changing source.
        $beforeRemovedFlag = (Get-FileHash -LiteralPath (Join-Path $consumer 'Sample.cs') -Algorithm SHA256).Hash
        $removedCheck = Invoke-Shim $shim $consumer @('normalize', '--check', '--output', 'json')
        if ($removedCheck.ExitCode -eq 0 -or (Get-FileHash -LiteralPath (Join-Path $consumer 'Sample.cs') -Algorithm SHA256).Hash -ne $beforeRemovedFlag) { throw 'Removed Autoformat --check was accepted or changed source.' }
        $scenarios.Add('removed-check-rejection')

        # Dirty checkpoint: mutation refuses and changes nothing; removed --changed is rejected.
        [IO.File]::WriteAllText((Join-Path $consumer 'Staged.cs'), 'public class Staged { }', [Text.UTF8Encoding]::new($false))
        Invoke-Git $consumer @('add', 'Staged.cs') | Out-Null
        [IO.File]::WriteAllText((Join-Path $consumer 'Unstaged.cs'), 'public class Unstaged { }', [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText((Join-Path $consumer 'Untracked.cs'), 'public class Untracked { }', [Text.UTF8Encoding]::new($false))
        $dirtyFiles = @('Staged.cs', 'Unstaged.cs', 'Untracked.cs')
        $beforeChanged = @{}; foreach ($file in $dirtyFiles) { $beforeChanged[$file] = (Get-FileHash -LiteralPath (Join-Path $consumer $file) -Algorithm SHA256).Hash }
        $removedChanged = Invoke-Shim $shim $consumer @('--changed', '--output', 'json')
        if ($removedChanged.ExitCode -eq 0) { throw 'Removed Autoformat --changed was accepted.' }
        foreach ($file in $dirtyFiles) { if ((Get-FileHash -LiteralPath (Join-Path $consumer $file) -Algorithm SHA256).Hash -ne $beforeChanged[$file]) { throw "Rejected Autoformat --changed modified '$file'." } }
        $dirtyMutation = Invoke-Shim $shim $consumer @('format')
        if ($dirtyMutation.ExitCode -ne 2 -or $dirtyMutation.Output -notmatch 'clean Git worktree') { throw 'Installed Autoformat mutation did not reject the dirty checkpoint.' }
        foreach ($file in $dirtyFiles) { if ((Get-FileHash -LiteralPath (Join-Path $consumer $file) -Algorithm SHA256).Hash -ne $beforeChanged[$file]) { throw "Rejected dirty mutation changed '$file'." } }
        $scenarios.Add('dirty-mutation-rejection')
        Invoke-Git $consumer @('reset', '-q') | Out-Null
        Remove-Item -LiteralPath (Join-Path $consumer 'Staged.cs'), (Join-Path $consumer 'Unstaged.cs'), (Join-Path $consumer 'Untracked.cs') -Force
        Invoke-Git $consumer @('checkout', '--', 'Sample.cs') | Out-Null

        # A nested policy override that changes a root mechanical setting is an effective conflict for files beneath it;
        # the run is refused with exit 2 and no source changes. The override applies only where a selected file lies.
        $nested = Join-Path $consumer 'nested'
        New-Item -ItemType Directory -Force -Path $nested | Out-Null
        [IO.File]::WriteAllText((Join-Path $nested '.editorconfig'), "[*.cs]`ncsharp_style_implicit_object_creation_when_type_is_apparent = false`n", [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText((Join-Path $nested 'Nested.cs'), 'public class Nested { public object V = new object(); }', [Text.UTF8Encoding]::new($false))
        Save-Checkpoint $consumer 'nested policy override'
        $nestedBefore = Get-Content -LiteralPath (Join-Path $consumer 'Sample.cs') -Raw
        $nestedConflict = Invoke-Shim $shim $consumer @('format', '--output', 'json')
        if ($nestedConflict.ExitCode -ne 2 -or $nestedConflict.Output -notmatch 'Effective mechanical setting conflict' -or (Get-Content -LiteralPath (Join-Path $consumer 'Sample.cs') -Raw) -cne $nestedBefore) { throw 'Nested mechanical policy conflict was not reported safely.' }
        $scenarios.Add('nested-policy-conflict-rejection')
        Invoke-Git $consumer @('rm', '-rq', 'nested') | Out-Null
        Save-Checkpoint $consumer 'remove nested override'

        # Malformed managed markers are rejected without overwriting the consumer's configuration.
        $editorPath = Join-Path $consumer '.editorconfig'
        Add-Content -LiteralPath $editorPath '# autoformat profile:begin'
        $malformedBefore = Get-Content -LiteralPath $editorPath -Raw
        $malformed = Invoke-Shim $shim $consumer @('init', '--output', 'json')
        if ($malformed.ExitCode -ne 2 -or $malformed.Output -notmatch 'Malformed or duplicate Autoformat policy markers' -or (Get-Content -LiteralPath $editorPath -Raw) -cne $malformedBefore) { throw 'Malformed policy markers were not rejected without overwriting configuration.' }
        $scenarios.Add('malformed-marker-rejection')
        Invoke-Git $consumer @('checkout', '--', '.editorconfig') | Out-Null
    }
    finally { Pop-Location }

    # Current contract (docs/ARCHITECTURE.md): Autoformat independently owns its mechanical block and validates effective
    # settings; Hygiene does not project or adopt mechanical settings. An existing hygiene-managed block and user text are
    # preserved byte-for-byte, and no Hygiene state is created by Autoformat initialization.
    $adoptionRoot = Join-Path $workspace.Root 'adoption-consumer'
    New-ConsumerRepository $adoptionRoot
    [IO.File]::WriteAllText((Join-Path $adoptionRoot 'Sample.cs'), 'public class Sample { }', [Text.UTF8Encoding]::new($false))
    $hygieneBlockOriginal = "# hygiene profile:begin`n[*.cs]`ncsharp_prefer_braces = true`ndotnet_diagnostic.IDE0011.severity = error`n# hygiene profile:end`n"
    [IO.File]::WriteAllText((Join-Path $adoptionRoot '.editorconfig'), "# retained user note`nroot = true`n$hygieneBlockOriginal", [Text.UTF8Encoding]::new($false))
    Save-Checkpoint $adoptionRoot 'hygiene-managed policy fixture'
    Push-Location $adoptionRoot
    try {
        $independent = Invoke-ShimJson $shim $adoptionRoot @('init', '--output', 'json')
        if ($independent.status -ne 'initialized' -or $independent.changedPaths -notcontains '.editorconfig') { throw 'Installed Autoformat did not initialize its independent policy beside the existing configuration.' }
        $configText = Get-Content -LiteralPath (Join-Path $adoptionRoot '.editorconfig') -Raw
        if ($configText -notmatch '(?m)^# retained user note' -or $configText -notmatch '# autoformat profile:begin' -or -not $configText.Contains($hygieneBlockOriginal)) { throw 'Autoformat initialization altered user text or the hygiene-managed block instead of preserving them.' }
        if (Test-Path -LiteralPath (Join-Path $adoptionRoot '.hygiene')) { throw 'Autoformat initialization created Hygiene state.' }
        $scenarios.Add('independent-policy-beside-hygiene-block')
    }
    finally { Pop-Location }

    $result = [pscustomobject]@{
        key = 'autoformat'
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
finally { Remove-QualificationWorkspace -Workspace $workspace }
