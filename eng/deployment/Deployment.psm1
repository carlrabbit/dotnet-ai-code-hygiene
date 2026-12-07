#requires -Version 7.0
# Local workbench deployment lifecycle (M0038; two fixed channels in M0039; environment-independent setup and in-place launcher
# upgrade in M0043). Entry scripts in eng/ select one explicit operation; the product behavior lives in the native launchers and
# the published CLIs. Everything here is local: no package feed, no release version, no persistent environment or PATH change.
# Requires PowerShell 7.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Manifest and channel pointer schema.
$script:SchemaVersion = 1
# Installation protocol carried by the ownership marker (launcher compatibility), separate from the manifest/pointer schema.
# Protocol 3 launchers find their installation from their own location and read no Workbench environment variables.
$script:InstallationProtocolVersion = 3
# The previous protocol read WORKBENCH_HOME and WORKBENCH_DEV; it is upgraded in place only by Invoke-WorkbenchDeploy -UpgradeLauncher.
$script:PreviousProtocolVersion = 2
$script:OwnerName = 'DotNetAiWorkbench'
$script:RuntimeIdentifier = 'win-x64'
$script:RevisionPattern = '^[0-9a-f]{40}-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}$'
$script:Sha40Pattern = '^[0-9a-f]{40}$'
$script:MarkerFileName = 'workbench-installation.json'
$script:ManifestFileName = 'manifest.json'
$script:LockFileName = 'activation.lock'
$script:BackupDirectoryName = 'upgrade-backups'
$script:SetupDirectoryName = 'DotNetAiWorkbench'
$script:SetupFileName = 'setup.json'
$script:LauncherProject = 'src/DotNetAiWorkbench.Launcher/DotNetAiWorkbench.Launcher.csproj'
$script:LauncherFiles = @('DotNetAiWorkbench.Launcher.dll', 'DotNetAiWorkbench.Launcher.runtimeconfig.json', 'DotNetAiWorkbench.Launcher.deps.json')
$script:LauncherApphost = 'DotNetAiWorkbench.Launcher.exe'

# Exactly two fixed channels, each with one pointer file. There is no catalog and no revision selection. Ordinary invocations use
# the default channel; the development channel is selected only by a leading --workbench-dev argument of the launcher.
$script:ChannelPointers = [ordered]@{
    default     = 'active.json'
    development = 'dev.json'
}

# Stable entrypoint names and the product keys they dispatch to. Product projects come from the shared release registry.
$script:Entrypoints = [ordered]@{
    autoformat = 'dotnet-autoformat.exe'
    hygiene    = 'dotnet-hygiene.exe'
    agenttrace = 'agenttrace.exe'
}

# Obsolete variables that the launchers and deployment no longer read. Status reports them; they are never inputs.
$script:ObsoleteVariables = @('WORKBENCH_HOME', 'WORKBENCH_DEV', 'WORKBENCH_REVISION', 'WORKBENCH_SOURCE', 'AGENTTRACE_SESSION', 'AGENTTRACE_ACTOR', 'AGENTTRACE_CAPTURE_COMMANDS')

function Get-WorkbenchEntrypoints {
    <# Entrypoint file name by product key, for callers outside this module. #>
    $script:Entrypoints
}

function Get-WorkbenchProducts {
    <# The three product projects, read from the shared release registry rather than a second list. #>
    param([Parameter(Mandatory)][string] $SourceRoot)
    $registry = Import-PowerShellDataFile -LiteralPath (Join-Path $SourceRoot 'eng/release/registry.psd1')
    foreach ($key in $script:Entrypoints.Keys) {
        $entry = @($registry.Tools | Where-Object { $_.Key -ceq $key })
        if ($entry.Count -ne 1) { throw "The release registry must list exactly one '$key' tool; found $($entry.Count)." }
        [pscustomobject]@{
            Key        = $key
            Project    = $entry[0].Project
            Executable = [IO.Path]::GetFileNameWithoutExtension($entry[0].Project) + '.exe'
            Entrypoint = $script:Entrypoints[$key]
        }
    }
}

function Get-WorkbenchPointerFileName {
    <# The fixed pointer file that selects one channel's deployment. #>
    param([Parameter(Mandatory)][ValidateSet('default', 'development')][string] $Channel)
    $script:ChannelPointers[$Channel]
}

function Get-WorkbenchSettingsPath {
    <#
    The operator-local setup file: DotNetAiWorkbench/setup.json under the OS LocalApplicationData folder. An explicit absolute
    -SettingsPath replaces that location for disposable administration and tests; it is never read from the environment.
    #>
    param([AllowNull()][AllowEmptyString()][string] $SettingsPath)
    if (-not [string]::IsNullOrEmpty($SettingsPath)) {
        if (-not [IO.Path]::IsPathFullyQualified($SettingsPath)) { throw '-SettingsPath must be an absolute file path.' }
        return [IO.Path]::GetFullPath($SettingsPath)
    }
    Join-Path (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) $script:SetupDirectoryName) $script:SetupFileName
}

function Get-WorkbenchValidatedRoot {
    <# An absolute, local, fixed-volume, non-redirected installation root, normalized. Never defaults to a machine path. #>
    param([Parameter(Mandatory)][string] $Path)
    if (-not [IO.Path]::IsPathFullyQualified($Path) -or $Path.StartsWith('\\')) { throw 'The installation root must be an absolute local path with a drive letter.' }
    $root = [IO.Path]::GetFullPath($Path).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
    $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($root))
    if ($drive.DriveType -ne [IO.DriveType]::Fixed) {
        throw 'The installation root must be on a fixed local volume, not a network, removable or virtual location.'
    }
    if (Test-Path -LiteralPath $root) { Assert-WorkbenchNoReparse -Path $root }
    $root
}

function Read-WorkbenchSetup {
    <# The saved installation root, or $null when no setup has been saved. A malformed setup is an error, never a guess. #>
    param([Parameter(Mandatory)][string] $SettingsPath)
    if (-not (Test-Path -LiteralPath $SettingsPath -PathType Leaf)) { return $null }
    $malformed = 'The saved installation setup is malformed. Replace it with .\eng\setup.ps1 -InstallationRoot <absolute local path>; nothing was changed.'
    try { $value = Get-Content -LiteralPath $SettingsPath -Raw | ConvertFrom-Json } catch { throw $malformed }
    if ($value -isnot [pscustomobject]) { throw $malformed }
    $names = @($value.PSObject.Properties.Name | Sort-Object)
    if (($names -join ',') -cne 'installationRoot,schemaVersion' -or $value.schemaVersion -ne 1 -or $value.installationRoot -isnot [string] -or -not [IO.Path]::IsPathFullyQualified($value.installationRoot)) {
        throw $malformed
    }
    [IO.Path]::GetFullPath($value.installationRoot).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
}

function Save-WorkbenchSetup {
    <# Atomically replaces the setup file (same-directory temporary file, then replacement). A failed write keeps the previous file. #>
    param([Parameter(Mandatory)][string] $SettingsPath, [Parameter(Mandatory)][string] $Root)
    $directory = Split-Path -Parent $SettingsPath
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    $text = ConvertTo-Json -InputObject ([ordered]@{ schemaVersion = 1; installationRoot = $Root }) -Compress
    $temporary = Join-Path $directory ('.setup.' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        Write-WorkbenchUtf8 -Path $temporary -Text $text
        [IO.File]::Move($temporary, $SettingsPath, $true)
    }
    finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force -ErrorAction SilentlyContinue }
    }
}

function Resolve-WorkbenchRoot {
    <#
    The installation root for one administrative invocation. An explicit -InstallationRoot is an invocation override and is never
    saved. Otherwise the saved setup supplies it; with neither, the caller receives an actionable setup instruction and nothing is
    changed. Returns the root and where it came from.
    #>
    param([AllowNull()][AllowEmptyString()][string] $InstallationRoot, [AllowNull()][AllowEmptyString()][string] $SettingsPath)
    if (-not [string]::IsNullOrEmpty($InstallationRoot)) {
        return [pscustomobject]@{ Root = (Get-WorkbenchValidatedRoot -Path $InstallationRoot); Source = 'explicit invocation'; SettingsPath = (Get-WorkbenchSettingsPath -SettingsPath $SettingsPath) }
    }
    $settings = Get-WorkbenchSettingsPath -SettingsPath $SettingsPath
    $saved = Read-WorkbenchSetup -SettingsPath $settings
    if ($null -eq $saved) {
        throw "No installation root is configured. Run .\eng\setup.ps1 -InstallationRoot <absolute local path> once, or pass -InstallationRoot to this command. Setup file: $settings. Nothing was changed."
    }
    [pscustomobject]@{ Root = (Get-WorkbenchValidatedRoot -Path $saved); Source = 'saved setup'; SettingsPath = $settings }
}

function Assert-WorkbenchNoReparse {
    param([Parameter(Mandatory)][string] $Path)
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $attributes = [IO.File]::GetAttributes($Path)
    if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'A managed installation path is a junction or symbolic link. Use a plain local directory for the installation root.'
    }
}

function Test-WorkbenchPathWithin {
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)][string] $Container)
    $p = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $c = [IO.Path]::GetFullPath($Container).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $p.StartsWith($c, [StringComparison]::OrdinalIgnoreCase)
}

function Read-WorkbenchMarker {
    <# The ownership marker as a hashtable of its top-level fields, or $null when it is not a JSON object. #>
    param([Parameter(Mandatory)][string] $Marker)
    try { $value = Get-Content -LiteralPath $Marker -Raw | ConvertFrom-Json } catch { return $null }
    if ($value -isnot [pscustomobject]) { return $null }
    $fields = @{}
    foreach ($property in $value.PSObject.Properties) { $fields[$property.Name] = $property.Value }
    $fields
}

function Assert-WorkbenchMarker {
    <#
    Accepts the current installation protocol owned by this workbench. Protocol 2 is refused with the explicit upgrade instruction
    unless -AllowProtocol2 is given (setup and the explicit upgrade only). Protocol 1 and foreign roots are refused unchanged.
    #>
    param([Parameter(Mandatory)][string] $Marker, [switch] $AllowProtocol2)
    $fields = Read-WorkbenchMarker -Marker $Marker
    if ($null -eq $fields -or $fields['owner'] -cne $script:OwnerName) {
        throw 'The installation ownership marker is malformed or belongs to another tool. Correct the configured installation root; nothing was changed.'
    }
    if ($fields['schemaVersion'] -eq $script:PreviousProtocolVersion) {
        if ($AllowProtocol2) { return }
        throw 'The installation uses protocol 2 launchers, which read WORKBENCH_HOME and WORKBENCH_DEV. Run .\eng\deploy.ps1 -UpgradeLauncher with no Workbench tool running (close agent runtimes first); the same root is upgraded in place. Nothing was changed.'
    }
    if ($fields['schemaVersion'] -eq 1) {
        throw 'The installation root holds protocol 1 (M0038 revision-pinning launchers), which is not upgraded in place. Deploy from a clean committed checkout to a new absent or empty installation root, then replace the bin directory in your user PATH and clear obsolete WORKBENCH_REVISION. Leave the old root untouched until no tools are running.'
    }
    if ($fields['schemaVersion'] -ne $script:InstallationProtocolVersion) {
        throw 'The installation ownership marker uses an unsupported protocol. Use a new absent or empty installation root; nothing was changed.'
    }
}

function Assert-WorkbenchRootEligible {
    <#
    Classifies an installation root before anything is created or saved: 'absent', 'empty' or 'owned'. Overlap with the source
    checkout, a foreign or nonempty unowned directory, and a protocol that is not accepted here are refused without changes.
    #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $SourceRoot, [switch] $AllowProtocol2)
    if ((Test-WorkbenchPathWithin -Path $Root -Container $SourceRoot) -or (Test-WorkbenchPathWithin -Path $SourceRoot -Container $Root)) {
        throw 'The installation root must not overlap the workbench source checkout. Choose a separate local installation root.'
    }
    if (-not (Test-Path -LiteralPath $Root)) { return 'absent' }
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) { throw 'The installation root exists but is not a directory. Choose another path; nothing was changed.' }
    Assert-WorkbenchNoReparse -Path $Root
    $marker = Join-Path $Root $script:MarkerFileName
    if (Test-Path -LiteralPath $marker -PathType Leaf) {
        Assert-WorkbenchMarker -Marker $marker -AllowProtocol2:$AllowProtocol2
        return 'owned'
    }
    if (@(Get-ChildItem -LiteralPath $Root -Force).Count -gt 0) {
        throw 'The installation root exists, is not empty and has no workbench ownership marker. Choose an absent or empty directory; nothing was changed.'
    }
    'empty'
}

function Assert-WorkbenchOwnedRoot {
    <# Operations other than deploy require an initialized root that this workbench owns at the current protocol. #>
    param([Parameter(Mandatory)][string] $Root)
    $marker = Join-Path $Root $script:MarkerFileName
    if (-not (Test-Path -LiteralPath $marker -PathType Leaf)) {
        throw 'The installation root has no workbench ownership marker. Run .\eng\deploy.ps1 once to initialize an empty configured root, or correct the installation root.'
    }
    Assert-WorkbenchMarker -Marker $marker
}

function Initialize-WorkbenchRoot {
    <#
    Creates an absent or empty root, or accepts a root already owned by the current protocol. A protocol-2 root is refused with the
    explicit upgrade instruction; a protocol-1 or foreign root is refused unchanged.
    #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $SourceRoot)
    $classification = Assert-WorkbenchRootEligible -Root $Root -SourceRoot $SourceRoot
    $marker = Join-Path $Root $script:MarkerFileName
    foreach ($directory in @($Root, (Join-Path $Root 'bin'), (Join-Path $Root 'deployments'), (Join-Path $Root 'staging'))) {
        if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Path $directory | Out-Null }
    }
    if ($classification -ne 'owned') {
        Write-WorkbenchUtf8 -Path $marker -Text (ConvertTo-Json -InputObject ([ordered]@{ schemaVersion = $script:InstallationProtocolVersion; owner = $script:OwnerName; kind = 'local-installation' }) -Compress)
    }
}

function Write-WorkbenchUtf8 {
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)][string] $Text)
    [IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($false))
}

function Write-WorkbenchBytesAtomically {
    <# Same-directory temporary file, then replacement: an interrupted write leaves the previous complete file. #>
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)][byte[]] $Bytes)
    $temporary = Join-Path (Split-Path -Parent $Path) ('.' + (Split-Path -Leaf $Path) + '.' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::WriteAllBytes($temporary, $Bytes)
        [IO.File]::Move($temporary, $Path, $true)
    }
    finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force -ErrorAction SilentlyContinue }
    }
}

function Get-WorkbenchMarkerText {
    <# The current-protocol ownership marker text for a root. #>
    ConvertTo-Json -InputObject ([ordered]@{ schemaVersion = $script:InstallationProtocolVersion; owner = $script:OwnerName; kind = 'local-installation' }) -Compress
}

function Get-WorkbenchSourceIdentity {
    <# The committed source identity. Dirty tracked or untracked source is refused; ignored build output is not source. #>
    param([Parameter(Mandatory)][string] $SourceRoot)
    $head = (& git -C $SourceRoot rev-parse --verify HEAD 2>$null)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($head)) { throw 'The source checkout has no identifiable Git HEAD. Commit the intended source before deploying.' }
    $head = $head.Trim()
    if ($head -notmatch $script:Sha40Pattern) { throw 'The source checkout HEAD is not a full Git SHA.' }
    $status = @(& git -C $SourceRoot status --porcelain=v1 --untracked-files=all 2>$null)
    if ($LASTEXITCODE -ne 0) { throw 'Git status could not be read for the source checkout.' }
    if ($status.Count -gt 0) {
        throw "The source checkout has uncommitted or untracked source ($($status.Count) entries). Commit or remove them before deploying; deploy never resets or cleans."
    }
    [pscustomobject]@{ Head = $head }
}

function New-WorkbenchDeploymentId {
    param([Parameter(Mandatory)][string] $Sha)
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd', [Globalization.CultureInfo]::InvariantCulture) + 'T' + [DateTime]::UtcNow.ToString('HHmmss', [Globalization.CultureInfo]::InvariantCulture) + 'Z'
    $suffix = [guid]::NewGuid().ToString('N').Substring(0, 8)
    "$Sha-$stamp-$suffix"
}

function Invoke-WorkbenchNative {
    <# Runs a native command with captured output; a failure is reported with its own output, never swallowed. #>
    param([Parameter(Mandatory)][string] $FilePath, [Parameter(Mandatory)][string[]] $Arguments, [Parameter(Mandatory)][string] $Description)
    # Native stderr is data here, not an error record: the exit code is the contract.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $FilePath @Arguments 2>&1
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previous }
    if ($code -ne 0) {
        $output | ForEach-Object { Write-Host $_ }
        throw "$Description failed with exit code $code."
    }
    @($output)
}

function Invoke-WorkbenchProcess {
    <#
    Runs one executable with an exact environment: each value sets a variable and $null removes it. Returns the exit code and both
    streams, so probes can compare behavior under contradictory inherited values without the caller's environment leaking in.
    #>
    param([Parameter(Mandatory)][string] $FilePath, [string[]] $Arguments = @(), [hashtable] $Environment = @{})
    $start = [Diagnostics.ProcessStartInfo]::new($FilePath)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    foreach ($key in $Environment.Keys) {
        if ($null -eq $Environment[$key]) { [void]$start.Environment.Remove($key) } else { $start.Environment[$key] = [string]$Environment[$key] }
    }
    $process = [Diagnostics.Process]::Start($start)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    [pscustomobject]@{ ExitCode = $process.ExitCode; Stdout = $stdout.Result; Stderr = $stderr.Result }
}

function Publish-WorkbenchProduct {
    param(
        [Parameter(Mandatory)][string] $SourceRoot,
        [Parameter(Mandatory)] $Product,
        [Parameter(Mandatory)][string] $OutputDirectory,
        [Parameter(Mandatory)][string] $DeploymentId,
        [Parameter(Mandatory)][string] $Sha
    )
    $project = Join-Path $SourceRoot $Product.Project
    $arguments = @('publish', $project, '-c', 'Release', '-r', $script:RuntimeIdentifier, '--self-contained', 'false', '-o', $OutputDirectory, '--nologo',
        "-p:WorkbenchDeploymentId=$DeploymentId", "-p:WorkbenchSourceRevision=$Sha", '-p:WorkbenchSourceState=clean')
    Invoke-WorkbenchNative -FilePath 'dotnet' -Arguments $arguments -Description "Publishing $($Product.Key)" | Out-Null
    $apphost = Join-Path $OutputDirectory $Product.Executable
    if (-not (Test-Path -LiteralPath $apphost -PathType Leaf)) { throw "Publishing $($Product.Key) did not produce its apphost." }
    $apphost
}

function Get-WorkbenchBuildInfo {
    param([Parameter(Mandatory)][string] $Apphost)
    $lines = Invoke-WorkbenchNative -FilePath $Apphost -Arguments @('--build-info') -Description "Build information for $([IO.Path]::GetFileName($Apphost))"
    $json = ($lines -join [Environment]::NewLine)
    try { $json | ConvertFrom-Json } catch { throw "Build information for $([IO.Path]::GetFileName($Apphost)) is not valid JSON." }
}

function Assert-WorkbenchBuildInfo {
    <# A product must identify exactly the expected key, deployment and commit as clean; never inferred. #>
    param($Info, [string] $Key, [string] $DeploymentId, [string] $Sha)
    if ($Info.tool -cne $Key) { throw "Build information reports tool '$($Info.tool)' where '$Key' was expected." }
    if ($Info.deploymentId -cne $DeploymentId) { throw "Build information for '$Key' does not carry the deployment ID being verified." }
    if ($Info.sourceRevision -cne $Sha) { throw "Build information for '$Key' does not carry the source commit being verified." }
    if ($Info.sourceState -cne 'clean') { throw "Build information for '$Key' does not verify a clean source state." }
}

function Assert-WorkbenchLauncherProbe {
    <#
    Runs every installed entrypoint's --build-info twice: once with every obsolete Workbench variable absent and once with
    contradictory stale values for them. Each run must identify the expected deployment and commit through its own installation.
    #>
    param([Parameter(Mandatory)][string] $BinDirectory, [Parameter(Mandatory)][string] $DeploymentId, [Parameter(Mandatory)][string] $Sha)
    $absent = @{}
    $stale = @{}
    foreach ($name in $script:ObsoleteVariables) { $absent[$name] = $null; $stale[$name] = $null }
    $stale['WORKBENCH_HOME'] = Join-Path ([IO.Path]::GetTempPath()) 'workbench-stale-home-not-an-installation'
    $stale['WORKBENCH_DEV'] = '1'
    $stale['WORKBENCH_REVISION'] = ('0' * 40) + '-20000101T000000Z-00000000'
    $stale['WORKBENCH_SOURCE'] = Join-Path ([IO.Path]::GetTempPath()) 'workbench-stale-source-not-a-checkout'
    $stale['AGENTTRACE_SESSION'] = 'stale-session'
    $stale['AGENTTRACE_ACTOR'] = 'stale-actor'
    foreach ($label in 'absent', 'stale') {
        $environment = if ($label -eq 'absent') { $absent } else { $stale }
        foreach ($key in $script:Entrypoints.Keys) {
            $run = Invoke-WorkbenchProcess -FilePath (Join-Path $BinDirectory $script:Entrypoints[$key]) -Arguments @('--build-info') -Environment $environment
            if ($run.ExitCode -ne 0) { throw "$key --build-info exited $($run.ExitCode) with $label Workbench variables: $($run.Stderr.Trim())" }
            $info = $run.Stdout | ConvertFrom-Json
            Assert-WorkbenchBuildInfo -Info $info -Key $key -DeploymentId $DeploymentId -Sha $Sha
        }
    }
}

function Get-WorkbenchLauncherState {
    <#
    Protocol-3 launcher compatibility: the ownership marker plus the presence of the expected installed launcher files. Returns
    'fresh' (no launcher yet) or 'compatible' (reuse unchanged, no publish). A protocol-2 root is refused with the upgrade instruction.
    #>
    param([Parameter(Mandatory)][string] $Root)
    $bin = Join-Path $Root 'bin'
    $expected = @($script:LauncherFiles) + @($script:Entrypoints.Values)
    $present = @($expected | Where-Object { Test-Path -LiteralPath (Join-Path $bin $_) -PathType Leaf })
    if ($present.Count -eq 0) { return 'fresh' }
    if ($present.Count -ne $expected.Count) {
        throw 'The configured bin directory holds an incomplete launcher. Repair the bin directory, or reinitialize in a new installation root; nothing was changed.'
    }
    Assert-WorkbenchMarker -Marker (Join-Path $Root $script:MarkerFileName)
    'compatible'
}

function Assert-WorkbenchExactLauncherBin {
    <# The installed bin holds exactly the protocol-2 or protocol-3 launcher set; anything else is refused rather than replaced. #>
    param([Parameter(Mandatory)][string] $Bin)
    $expected = @(@($script:LauncherFiles) + @($script:Entrypoints.Values) | Sort-Object)
    $actual = @(Get-ChildItem -LiteralPath $Bin -Force | ForEach-Object { if ($_.PSIsContainer) { throw 'The bin directory contains a subdirectory; it is not replaced. Nothing was changed.' }; $_.Name } | Sort-Object)
    if (($expected -join ',') -cne ($actual -join ',')) {
        throw 'The bin directory holds unexpected files and is not replaced automatically. Remove or move them manually, then retry; nothing was changed.'
    }
}

function Install-WorkbenchLauncher {
    <# Installs the launcher once for a fresh root. A compatible existing launcher is reused unchanged and never republished. #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $LauncherStaging, [Parameter(Mandatory)][string] $State)
    if ($State -eq 'compatible') { return 'reused unchanged' }
    $bin = Join-Path $Root 'bin'
    $apphostSource = Join-Path $LauncherStaging $script:LauncherApphost
    if (-not (Test-Path -LiteralPath $apphostSource -PathType Leaf)) { throw 'The launcher build did not produce its apphost.' }
    foreach ($file in $script:LauncherFiles) { Copy-Item -LiteralPath (Join-Path $LauncherStaging $file) -Destination (Join-Path $bin $file) }
    foreach ($entry in $script:Entrypoints.Values) { Copy-Item -LiteralPath $apphostSource -Destination (Join-Path $bin $entry) }
    'installed'
}

function Stage-WorkbenchLauncherUpgrade {
    <#
    Builds the complete new launcher bin set and its candidate marker inside the root's staging area. Nothing installed is touched.
    Returns the staged bin and candidate marker paths after checking that every launcher file is present.
    #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $LauncherStaging, [Parameter(Mandatory)][string] $DeploymentId)
    # A short name keeps the nested verification copy under the Windows path limit; the full deployment ID is in the manifest.
    $stage = Join-Path $Root (Join-Path 'staging' ('upgrade-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))
    $stagedBin = Join-Path $stage 'bin'
    if (Test-Path -LiteralPath $stage) { throw 'The upgrade staging area already exists; nothing was changed.' }
    New-Item -ItemType Directory -Path $stagedBin | Out-Null
    $apphostSource = Join-Path $LauncherStaging $script:LauncherApphost
    foreach ($file in $script:LauncherFiles) {
        $source = Join-Path $LauncherStaging $file
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "The new launcher build is incomplete: $file is missing." }
        Copy-Item -LiteralPath $source -Destination (Join-Path $stagedBin $file)
    }
    if (-not (Test-Path -LiteralPath $apphostSource -PathType Leaf)) { throw 'The new launcher build did not produce its apphost.' }
    foreach ($entry in $script:Entrypoints.Values) { Copy-Item -LiteralPath $apphostSource -Destination (Join-Path $stagedBin $entry) }
    $candidate = Join-Path $stage $script:MarkerFileName
    Write-WorkbenchUtf8 -Path $candidate -Text (Get-WorkbenchMarkerText)
    [pscustomobject]@{ Stage = $stage; Bin = $stagedBin; Marker = $candidate }
}

function Test-WorkbenchStagedLauncher {
    <#
    Verifies the staged launcher before the installed one is touched: a disposable copy of the new bin, candidate marker, a
    pointer to the new deployment and a copy of that deployment must pass the full probe. The copy is removed afterwards.
    #>
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)] $Staged,
        [Parameter(Mandatory)][string] $DeploymentId,
        [Parameter(Mandatory)][string] $Sha
    )
    $verify = Join-Path $Staged.Stage 'verify'
    try {
        New-Item -ItemType Directory -Path (Join-Path $verify 'deployments') -Force | Out-Null
        Copy-Item -LiteralPath $Staged.Bin -Destination (Join-Path $verify 'bin') -Recurse
        Copy-Item -LiteralPath $Staged.Marker -Destination (Join-Path $verify $script:MarkerFileName)
        Write-WorkbenchUtf8 -Path (Join-Path $verify 'active.json') -Text (ConvertTo-Json -InputObject ([ordered]@{ schemaVersion = $script:SchemaVersion; deploymentId = $DeploymentId }) -Compress)
        Copy-Item -LiteralPath (Join-Path $Root (Join-Path 'deployments' $DeploymentId)) -Destination (Join-Path $verify (Join-Path 'deployments' $DeploymentId)) -Recurse
        Assert-WorkbenchLauncherProbe -BinDirectory (Join-Path $verify 'bin') -DeploymentId $DeploymentId -Sha $Sha
    }
    finally {
        if (Test-Path -LiteralPath $verify) { Remove-Item -LiteralPath $verify -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

function Invoke-WorkbenchLauncherSwitch {
    <#
    The explicit quiescent switch, under the installation lock. The previous marker, bin and default pointer are preserved in an
    identified backup under the root; the new bin, marker and pointer are installed; the installed launchers are probed. Any failure
    restores the previous files exactly and verifies the restored launcher, or reports the exact recovery locations.
    #>
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)] $Staged,
        [Parameter(Mandatory)][string] $DeploymentId,
        [Parameter(Mandatory)][string] $Sha,
        [string] $InjectFault = ''
    )
    $bin = Join-Path $Root 'bin'
    $marker = Join-Path $Root $script:MarkerFileName
    $pointer = Join-Path $Root $script:ChannelPointers['default']
    $lock = Enter-WorkbenchLock -Root $Root
    try {
        Assert-WorkbenchExactLauncherBin -Bin $bin
        $markerBytes = [IO.File]::ReadAllBytes($marker)
        $hadPointer = Test-Path -LiteralPath $pointer -PathType Leaf
        $pointerBytes = if ($hadPointer) { [IO.File]::ReadAllBytes($pointer) } else { [byte[]]@() }
        $previousDeployment = $null
        if ($hadPointer) { try { $previousDeployment = Get-WorkbenchChannelDeploymentId -Root $Root -Channel default } catch { $previousDeployment = $null } }

        $stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssZ', [Globalization.CultureInfo]::InvariantCulture)
        $backup = Join-Path $Root (Join-Path $script:BackupDirectoryName ("$stamp-" + [guid]::NewGuid().ToString('N').Substring(0, 8)))
        New-Item -ItemType Directory -Path $backup | Out-Null
        [IO.File]::WriteAllBytes((Join-Path $backup $script:MarkerFileName), $markerBytes)
        if ($hadPointer) { [IO.File]::WriteAllBytes((Join-Path $backup $script:ChannelPointers['default']), $pointerBytes) }
        [IO.Directory]::Move($bin, (Join-Path $backup 'bin'))

        $failedBin = $null
        try {
            [IO.Directory]::Move($Staged.Bin, $bin)
            Write-WorkbenchBytesAtomically -Path $marker -Bytes ([Text.Encoding]::UTF8.GetBytes((Get-WorkbenchMarkerText)))
            Write-WorkbenchBytesAtomically -Path $pointer -Bytes ([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject ([ordered]@{ schemaVersion = $script:SchemaVersion; deploymentId = $DeploymentId }) -Compress)))
            if ($InjectFault -eq 'switched') { throw 'Injected post-switch verification fault (test seam).' }
            Assert-WorkbenchLauncherProbe -BinDirectory $bin -DeploymentId $DeploymentId -Sha $Sha
            return [pscustomobject]@{ Backup = $backup; PreviousDeployment = $previousDeployment }
        }
        catch {
            $failure = $_
            $recovery = Restore-WorkbenchLauncherUpgrade -Root $Root -Backup $backup -Bin $bin -MarkerBytes $markerBytes -PointerBytes $pointerBytes -HadPointer $hadPointer -PreviousDeployment $previousDeployment
            if ($recovery.Restored) {
                throw "The launcher upgrade failed and the previous installation was restored exactly: $($failure.Exception.Message) Backup kept at $backup."
            }
            throw "The launcher upgrade failed and the previous installation could not be fully restored: $($failure.Exception.Message) $($recovery.Message)"
        }
    }
    finally {
        $lock.Dispose()
    }
}

function Restore-WorkbenchLauncherUpgrade {
    <#
    Puts back the exact previous marker, bin and default pointer from the backup and verifies that the previous launcher resolves its
    previous deployment under its original environment (WORKBENCH_HOME set to this root). Returns Restored and a recovery message.
    #>
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Backup,
        [Parameter(Mandatory)][string] $Bin,
        [Parameter(Mandatory)][byte[]] $MarkerBytes,
        [Parameter(Mandatory)][byte[]] $PointerBytes,
        [Parameter(Mandatory)][bool] $HadPointer,
        [AllowNull()][string] $PreviousDeployment
    )
    $failedBin = Join-Path $Backup ('failed-bin-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    try {
        if (Test-Path -LiteralPath $Bin) { [IO.Directory]::Move($Bin, $failedBin) }
        [IO.Directory]::Move((Join-Path $Backup 'bin'), $Bin)
        Write-WorkbenchBytesAtomically -Path (Join-Path $Root $script:MarkerFileName) -Bytes $MarkerBytes
        $pointer = Join-Path $Root $script:ChannelPointers['default']
        if ($HadPointer) { Write-WorkbenchBytesAtomically -Path $pointer -Bytes $PointerBytes }
        elseif (Test-Path -LiteralPath $pointer) { Remove-Item -LiteralPath $pointer -Force }
        if ($null -ne $PreviousDeployment) {
            $run = Invoke-WorkbenchProcess -FilePath (Join-Path $Bin 'agenttrace.exe') -Arguments @('--build-info') -Environment @{ WORKBENCH_HOME = $Root; WORKBENCH_DEV = $null; WORKBENCH_REVISION = $null; WORKBENCH_SOURCE = $null }
            if ($run.ExitCode -ne 0 -or (($run.Stdout | ConvertFrom-Json).deploymentId -cne $PreviousDeployment)) {
                throw 'the restored launcher did not resolve its previous deployment'
            }
        }
        [pscustomobject]@{ Restored = $true; Message = '' }
    }
    catch {
        $location = if (Test-Path -LiteralPath $failedBin) { " The new bin was kept at $failedBin." } else { '' }
        [pscustomobject]@{ Restored = $false; Message = "Recovery: the saved previous files are in $Backup (marker, active.json and bin subfolder). Restore them manually while no Workbench tool runs.$location Detail: $($_.Exception.Message)" }
    }
}

function Test-WorkbenchDeployment {
    <# A deployment is selectable only when its manifest is complete and every declared apphost reports matching identity. #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $DeploymentId)
    if ($DeploymentId -notmatch $script:RevisionPattern) { throw 'The deployment ID is not a complete deployment identifier.' }
    $directory = Join-Path $Root (Join-Path 'deployments' $DeploymentId)
    $manifestPath = Join-Path $directory $script:ManifestFileName
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "Deployment $DeploymentId is missing or incomplete (no manifest)." }
    Assert-WorkbenchNoReparse -Path $directory
    try { $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json } catch { throw "Deployment $DeploymentId has an unreadable manifest." }
    if ($manifest.schemaVersion -ne $script:SchemaVersion -or $manifest.deploymentId -cne $DeploymentId -or $manifest.sourceRevision -notmatch $script:Sha40Pattern) {
        throw "Deployment $DeploymentId has an invalid manifest."
    }
    foreach ($key in $script:Entrypoints.Keys)
    {
        $relative = $manifest.products.$key
        if ([string]::IsNullOrEmpty($relative) -or $relative.Contains('..') -or [IO.Path]::IsPathRooted($relative)) {
            throw "Deployment $DeploymentId names an unsafe $key path."
        }
        $apphost = Join-Path $directory ($relative -replace '/', [IO.Path]::DirectorySeparatorChar)
        if (-not (Test-Path -LiteralPath $apphost -PathType Leaf)) { throw "Deployment $DeploymentId does not contain its $key apphost." }
        $info = Get-WorkbenchBuildInfo -Apphost $apphost
        Assert-WorkbenchBuildInfo -Info $info -Key $key -DeploymentId $DeploymentId -Sha $manifest.sourceRevision
    }
    $manifest
}

function Get-WorkbenchChannelDeploymentId {
    <# A channel's selected deployment: $null when its pointer is absent; throws when present but unreadable or invalid. #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][ValidateSet('default', 'development')][string] $Channel)
    $pointer = Join-Path $Root (Get-WorkbenchPointerFileName -Channel $Channel)
    if (-not (Test-Path -LiteralPath $pointer -PathType Leaf)) { return $null }
    try {
        $selected = Get-Content -LiteralPath $pointer -Raw | ConvertFrom-Json
        $schema = $selected.schemaVersion
        $id = [string]$selected.deploymentId
    }
    catch { throw "The $Channel deployment pointer is unreadable." }
    if ($schema -ne $script:SchemaVersion -or $id -notmatch $script:RevisionPattern) {
        throw "The $Channel deployment pointer is invalid."
    }
    $id
}

function Set-WorkbenchPointer {
    <#
    Replaces one channel pointer after validating the complete candidate. Writers are serialized by an installation-local lock and
    the pointer is replaced atomically through a same-directory temporary file. Returns the previously selected ID of that channel.
    #>
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][ValidateSet('default', 'development')][string] $Channel,
        [Parameter(Mandatory)][string] $DeploymentId
    )
    Assert-WorkbenchOwnedRoot -Root $Root
    $null = Test-WorkbenchDeployment -Root $Root -DeploymentId $DeploymentId
    $lock = Enter-WorkbenchLock -Root $Root
    try
    {
        $previous = $null
        try { $previous = Get-WorkbenchChannelDeploymentId -Root $Root -Channel $Channel } catch { $previous = $null }
        $pointer = Join-Path $Root (Get-WorkbenchPointerFileName -Channel $Channel)
        $temporary = Join-Path $Root ("pointer.$([guid]::NewGuid().ToString('N')).tmp")
        Write-WorkbenchUtf8 -Path $temporary -Text (ConvertTo-Json -InputObject ([ordered]@{ schemaVersion = $script:SchemaVersion; deploymentId = $DeploymentId }) -Compress)
        # Readers that hold the pointer open briefly can refuse the replacement; retry under the installation lock.
        $replaced = $false
        for ($attempt = 1; $attempt -le 50 -and -not $replaced; $attempt++) {
            try { [IO.File]::Move($temporary, $pointer, $true); $replaced = $true }
            catch [IO.IOException] { if ($attempt -eq 50) { Remove-Item -LiteralPath $temporary -Force -ErrorAction SilentlyContinue; throw }; Start-Sleep -Milliseconds 100 }
        }
        $previous
    }
    finally
    {
        $lock.Dispose()
    }
}

function Enter-WorkbenchLock {
    param([Parameter(Mandatory)][string] $Root)
    $path = Join-Path $Root $script:LockFileName
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ($true)
    {
        try { return [IO.File]::Open($path, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
        catch [IO.IOException] {
            if ([DateTime]::UtcNow -gt $deadline) { throw 'Another deployment holds the installation lock; try again after it finishes.' }
            Start-Sleep -Milliseconds 100
        }
    }
}

function New-WorkbenchManifest {
    param([string] $DeploymentId, [string] $Sha, [string] $Version)
    [ordered]@{
        schemaVersion = $script:SchemaVersion
        deploymentId  = $DeploymentId
        sourceRevision = $Sha
        sourceState   = 'clean'
        version       = $Version
        products      = [ordered]@{
            autoformat = 'autoformat/DotNetAiWorkbench.Autoformat.Cli.exe'
            hygiene    = 'hygiene/DotNetAiCodeHygiene.Cli.exe'
            agenttrace = 'agenttrace/DotNetAiWorkbench.AgentTrace.Cli.exe'
        }
    }
}

function Invoke-WorkbenchDeploy {
    <#
    Builds one complete immutable three-tool deployment from the clean committed source checkout of $SourceRoot into the installation
    root $Root and, only after every apphost is built and verified, atomically replaces the pointer of exactly one channel. The
    default and development channels are independent. -UpgradeLauncher additionally replaces a protocol-2 launcher set in place
    through the verified, recoverable switch (default channel only). A failure leaves every pointer unchanged.
    #>
    param(
        [Parameter(Mandatory)][string] $SourceRoot,
        [Parameter(Mandatory)][string] $Root,
        [ValidateSet('default', 'development')][string] $Channel = 'default',
        [switch] $UpgradeLauncher,
        [ValidateSet('', 'staged', 'switched')][string] $InjectUpgradeFault = ''
    )
    if ($UpgradeLauncher -and $Channel -ne 'default') { throw '-UpgradeLauncher replaces the launchers for every channel and is not combined with -Dev. Run it without -Dev.' }
    if ($UpgradeLauncher) { Assert-WorkbenchUpgradeable -Root $Root -SourceRoot $SourceRoot } else { Initialize-WorkbenchRoot -Root $Root -SourceRoot $SourceRoot }
    $identity = Get-WorkbenchSourceIdentity -SourceRoot $SourceRoot
    $sha = $identity.Head
    $products = @(Get-WorkbenchProducts -SourceRoot $SourceRoot)
    $deploymentId = New-WorkbenchDeploymentId -Sha $sha
    $staging = Join-Path $Root (Join-Path 'staging' $deploymentId)
    $launcherStaging = "$staging.launcher"
    $finalDirectory = Join-Path $Root (Join-Path 'deployments' $deploymentId)
    if ((Test-Path -LiteralPath $staging) -or (Test-Path -LiteralPath $finalDirectory)) { throw 'The generated deployment ID collided with an existing directory; nothing was built.' }
    $launcherState = if ($UpgradeLauncher) { 'upgrade' } else { Get-WorkbenchLauncherState -Root $Root }
    $devBefore = Get-WorkbenchPointerBytes -Root $Root -Channel development
    $staged = $null

    try
    {
        New-Item -ItemType Directory -Path $staging | Out-Null
        $apphosts = [ordered]@{}
        foreach ($product in $products)
        {
            $outputDirectory = Join-Path $staging $product.Key
            $apphosts[$product.Key] = Publish-WorkbenchProduct -SourceRoot $SourceRoot -Product $product -OutputDirectory $outputDirectory -DeploymentId $deploymentId -Sha $sha
        }
        $launcherOutput = Join-Path $launcherStaging 'launcher'
        if ($launcherState -ne 'compatible') {
            New-Item -ItemType Directory -Path $launcherOutput -Force | Out-Null
            Invoke-WorkbenchNative -FilePath 'dotnet' -Arguments @('publish', (Join-Path $SourceRoot $script:LauncherProject), '-c', 'Release', '-r', $script:RuntimeIdentifier, '--self-contained', 'false', '-o', $launcherOutput, '--nologo') -Description 'Publishing the launcher' | Out-Null
        }

        # The source must still be exactly the verified commit after the build; a build may not change tracked or untracked source.
        $after = Get-WorkbenchSourceIdentity -SourceRoot $SourceRoot
        if ($after.Head -cne $sha) { throw 'Git HEAD changed during deployment; nothing was published.' }

        $versions = @()
        foreach ($product in $products)
        {
            $info = Get-WorkbenchBuildInfo -Apphost $apphosts[$product.Key]
            Assert-WorkbenchBuildInfo -Info $info -Key $product.Key -DeploymentId $deploymentId -Sha $sha
            $versions += $info.version
        }
        if (@($versions | Select-Object -Unique).Count -ne 1) { throw 'The three product builds report different versions; nothing was published.' }
        $version = $versions[0]

        if ($launcherState -eq 'upgrade') {
            Assert-WorkbenchExactLauncherBin -Bin (Join-Path $Root 'bin')
            $staged = Stage-WorkbenchLauncherUpgrade -Root $Root -LauncherStaging $launcherOutput -DeploymentId $deploymentId
        }
        else {
            $launcherState = Install-WorkbenchLauncher -Root $Root -LauncherStaging $launcherOutput -State $launcherState
        }

        $manifest = New-WorkbenchManifest -DeploymentId $deploymentId -Sha $sha -Version $version
        Write-WorkbenchUtf8 -Path (Join-Path $staging $script:ManifestFileName) -Text (ConvertTo-Json -InputObject $manifest -Depth 6)

        # Publication of the complete deployment: a same-volume rename. Every apphost was verified above.
        [IO.Directory]::Move($staging, $finalDirectory)
        Remove-Item -LiteralPath $launcherStaging -Recurse -Force -ErrorAction SilentlyContinue
    }
    catch
    {
        if ($null -ne $staged -and (Test-Path -LiteralPath $staged.Stage)) { Remove-Item -LiteralPath $staged.Stage -Recurse -Force -ErrorAction SilentlyContinue }
        if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
        if (Test-Path -LiteralPath $launcherStaging) { Remove-Item -LiteralPath $launcherStaging -Recurse -Force -ErrorAction SilentlyContinue }
        throw
    }

    if ($launcherState -eq 'upgrade')
    {
        try
        {
            Test-WorkbenchStagedLauncher -Root $Root -Staged $staged -DeploymentId $deploymentId -Sha $sha
            if ($InjectUpgradeFault -eq 'staged') { throw 'Injected pre-switch verification fault (test seam).' }
            $switch = Invoke-WorkbenchLauncherSwitch -Root $Root -Staged $staged -DeploymentId $deploymentId -Sha $sha -InjectFault $InjectUpgradeFault
        }
        catch
        {
            if (Test-Path -LiteralPath $staged.Stage) { Remove-Item -LiteralPath $staged.Stage -Recurse -Force -ErrorAction SilentlyContinue }
            throw
        }
        if (Test-Path -LiteralPath $staged.Stage) { Remove-Item -LiteralPath $staged.Stage -Recurse -Force -ErrorAction SilentlyContinue }
        if ((Get-WorkbenchPointerBytes -Root $Root -Channel development) -cne $devBefore) { throw 'The development channel pointer changed during the launcher upgrade; investigate before use.' }
        return [pscustomobject]@{
            Root = $Root
            Channel = $Channel
            DeploymentId = $deploymentId
            SourceRevision = $sha
            Version = $version
            PreviousDeployment = $switch.PreviousDeployment
            LauncherState = 'upgraded to protocol 3'
            Backup = $switch.Backup
        }
    }

    # Only the explicitly targeted channel pointer changes, after the complete deployment exists.
    $previous = Set-WorkbenchPointer -Root $Root -Channel $Channel -DeploymentId $deploymentId
    [pscustomobject]@{
        Root = $Root
        Channel = $Channel
        DeploymentId = $deploymentId
        SourceRevision = $sha
        Version = $version
        PreviousDeployment = $previous
        LauncherState = $launcherState
        Backup = $null
    }
}

function Assert-WorkbenchUpgradeable {
    <# The explicit launcher upgrade applies only to an owned protocol-2 root with exactly the expected launcher bin. #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $SourceRoot)
    if ((Assert-WorkbenchRootEligible -Root $Root -SourceRoot $SourceRoot -AllowProtocol2) -ne 'owned') {
        throw 'There is no installation to upgrade at the configured root. Run .\eng\deploy.ps1 for a new installation; nothing was changed.'
    }
    $fields = Read-WorkbenchMarker -Marker (Join-Path $Root $script:MarkerFileName)
    if ($fields['schemaVersion'] -eq $script:InstallationProtocolVersion) {
        throw 'The installation already uses protocol 3; ordinary .\eng\deploy.ps1 reuses its launchers. Nothing was changed.'
    }
    if ($fields['schemaVersion'] -ne $script:PreviousProtocolVersion) {
        throw 'Only a protocol-2 installation is upgraded in place. Nothing was changed.'
    }
    $bin = Join-Path $Root 'bin'
    if (-not (Test-Path -LiteralPath $bin -PathType Container)) { throw 'The protocol-2 installation has no bin directory to upgrade. Nothing was changed.' }
    Assert-WorkbenchExactLauncherBin -Bin $bin
}

function Get-WorkbenchPointerBytes {
    <# The exact bytes of one channel pointer, or an empty value when it is absent. Used to prove a channel was not changed. #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][ValidateSet('default', 'development')][string] $Channel)
    $pointer = Join-Path $Root (Get-WorkbenchPointerFileName -Channel $Channel)
    if (-not (Test-Path -LiteralPath $pointer -PathType Leaf)) { return '' }
    [Convert]::ToBase64String([IO.File]::ReadAllBytes($pointer))
}

function Get-WorkbenchObsoleteVariables {
    <# Obsolete Workbench variables that status reports; they are never read as inputs. #>
    $script:ObsoleteVariables
}

Export-ModuleMember -Function Get-WorkbenchEntrypoints, Get-WorkbenchProducts, Get-WorkbenchPointerFileName, Get-WorkbenchSettingsPath,
    Read-WorkbenchSetup, Save-WorkbenchSetup, Get-WorkbenchValidatedRoot, Assert-WorkbenchRootEligible, Resolve-WorkbenchRoot,
    Assert-WorkbenchOwnedRoot, Initialize-WorkbenchRoot, Invoke-WorkbenchDeploy, Test-WorkbenchDeployment, Get-WorkbenchChannelDeploymentId,
    Get-WorkbenchBuildInfo, Get-WorkbenchSourceIdentity, Read-WorkbenchMarker, Get-WorkbenchLauncherState, Invoke-WorkbenchProcess,
    Assert-WorkbenchLauncherProbe, Get-WorkbenchObsoleteVariables, Get-WorkbenchPointerBytes
