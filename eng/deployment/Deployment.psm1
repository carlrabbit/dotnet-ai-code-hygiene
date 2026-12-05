#requires -Version 7.0
# Local workbench deployment lifecycle (M0038; two fixed channels in M0039). Entry scripts in eng/ select an explicit
# operation; the product behavior lives in the native launcher and the published CLIs. Everything here is local: no package
# feed, no release version, no persistent environment or PATH change. Requires PowerShell 7.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Manifest and channel pointer schema.
$script:SchemaVersion = 1
# Installation protocol carried by the ownership marker (launcher compatibility), separate from the manifest/pointer schema.
$script:InstallationProtocolVersion = 2
$script:OwnerName = 'DotNetAiWorkbench'
$script:RuntimeIdentifier = 'win-x64'
$script:RevisionPattern = '^[0-9a-f]{40}-[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}$'
$script:Sha40Pattern = '^[0-9a-f]{40}$'
$script:MarkerFileName = 'workbench-installation.json'
$script:ManifestFileName = 'manifest.json'
$script:LockFileName = 'activation.lock'
$script:LauncherProject = 'src/DotNetAiWorkbench.Launcher/DotNetAiWorkbench.Launcher.csproj'
$script:LauncherFiles = @('DotNetAiWorkbench.Launcher.dll', 'DotNetAiWorkbench.Launcher.runtimeconfig.json', 'DotNetAiWorkbench.Launcher.deps.json')
$script:LauncherApphost = 'DotNetAiWorkbench.Launcher.exe'

# Exactly two fixed channels, each with one pointer file. There is no catalog and no revision selection.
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

function Get-WorkbenchChannelSelection {
    <#
    WORKBENCH_DEV for launchers and status: unset or empty and 0 select the default channel, exactly 1 selects the development
    channel, and any other value is a configuration error. The launcher implements the same rule.
    #>
    param([AllowNull()][AllowEmptyString()][string] $Value)
    if ([string]::IsNullOrEmpty($Value) -or $Value -ceq '0') { return 'default' }
    if ($Value -ceq '1') { return 'development' }
    throw 'WORKBENCH_DEV must be unset, empty or 0 for the default channel, or 1 for the development channel. No channel was selected; correct the value.'
}

function Get-WorkbenchConfiguredRoot {
    <# WORKBENCH_HOME: explicit, absolute, local, non-redirected. Never defaults to a machine path. #>
    $configured = [Environment]::GetEnvironmentVariable('WORKBENCH_HOME')
    if ([string]::IsNullOrWhiteSpace($configured)) {
        throw 'WORKBENCH_HOME is not set. Set it to an absolute local installation root, for example in this PowerShell session: $env:WORKBENCH_HOME = ''<absolute path to local installation root>''.'
    }
    if (-not [IO.Path]::IsPathFullyQualified($configured) -or $configured.StartsWith('\\')) { throw 'WORKBENCH_HOME must be an absolute local path with a drive letter.' }
    $root = [IO.Path]::GetFullPath($configured).TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)
    $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($root))
    if ($drive.DriveType -ne [IO.DriveType]::Fixed) {
        throw 'WORKBENCH_HOME must be on a fixed local volume, not a network, removable or virtual location.'
    }
    if (Test-Path -LiteralPath $root) { Assert-WorkbenchNoReparse -Path $root }
    $root
}

function Assert-WorkbenchNoReparse {
    param([Parameter(Mandatory)][string] $Path)
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $attributes = [IO.File]::GetAttributes($Path)
    if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw 'A managed installation path is a junction or symbolic link. Use a plain local directory for WORKBENCH_HOME.'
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
    Accepts only the current installation protocol owned by this workbench. A protocol-1 root is refused with a fresh-root
    migration instruction; nothing here modifies it.
    #>
    param([Parameter(Mandatory)][string] $Marker)
    $fields = Read-WorkbenchMarker -Marker $Marker
    if ($null -eq $fields -or $fields['owner'] -cne $script:OwnerName) {
        throw 'The installation ownership marker is malformed or belongs to another tool. Correct the configured root; nothing was changed.'
    }
    if ($fields['schemaVersion'] -eq 1) {
        throw 'WORKBENCH_HOME holds an installation of protocol 1 (M0038 revision-pinning launchers). Protocol 2 does not upgrade it in place; nothing was changed. Deploy from a clean committed checkout to a new absent or empty WORKBENCH_HOME, then replace the bin directory in your user PATH and clear WORKBENCH_REVISION. Leave the old root untouched until no tools are running.'
    }
    if ($fields['schemaVersion'] -ne $script:InstallationProtocolVersion) {
        throw 'The installation ownership marker uses an unsupported protocol. Use a new absent or empty WORKBENCH_HOME; nothing was changed.'
    }
}

function Assert-WorkbenchOwnedRoot {
    <# Operations other than deploy require an initialized root that this workbench owns at the current protocol. #>
    param([Parameter(Mandatory)][string] $Root)
    $marker = Join-Path $Root $script:MarkerFileName
    if (-not (Test-Path -LiteralPath $marker -PathType Leaf)) {
        throw "WORKBENCH_HOME has no workbench ownership marker. Run eng/deploy.ps1 once to initialize an empty configured root, or correct WORKBENCH_HOME."
    }
    Assert-WorkbenchMarker -Marker $marker
}

function Initialize-WorkbenchRoot {
    <#
    Creates an absent or empty configured root, or accepts a root already owned by this protocol. The ownership marker is verified
    before anything in an existing root is created or modified; a protocol-1 or foreign root is refused unchanged.
    #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $SourceRoot)
    if ((Test-WorkbenchPathWithin -Path $Root -Container $SourceRoot) -or (Test-WorkbenchPathWithin -Path $SourceRoot -Container $Root)) {
        throw 'WORKBENCH_HOME must not overlap the workbench source checkout. Choose a separate local installation root.'
    }
    $marker = Join-Path $Root $script:MarkerFileName
    if (Test-Path -LiteralPath $Root) {
        Assert-WorkbenchNoReparse -Path $Root
        $existing = @(Get-ChildItem -LiteralPath $Root -Force)
        if (Test-Path -LiteralPath $marker -PathType Leaf) {
            Assert-WorkbenchMarker -Marker $marker
        }
        elseif ($existing.Count -gt 0) {
            throw 'WORKBENCH_HOME exists, is not empty and has no workbench ownership marker. Choose an absent or empty directory; nothing was changed.'
        }
    }
    foreach ($directory in @($Root, (Join-Path $Root 'bin'), (Join-Path $Root 'deployments'), (Join-Path $Root 'staging'))) {
        if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Path $directory | Out-Null }
    }
    if (-not (Test-Path -LiteralPath $marker)) {
        Write-WorkbenchUtf8 -Path $marker -Text (ConvertTo-Json -InputObject ([ordered]@{ schemaVersion = $script:InstallationProtocolVersion; owner = $script:OwnerName; kind = 'local-installation' }) -Compress)
    }
}

function Write-WorkbenchUtf8 {
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)][string] $Text)
    [IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($false))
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

function Get-WorkbenchLauncherState {
    <#
    Protocol-2 launcher compatibility: the ownership marker plus the presence of the expected installed launcher files.
    Returns 'fresh' (no launcher yet) or 'compatible' (reuse unchanged, no publish, no hash comparison). Anything partial or
    unsupported stops deployment with a repair or fresh-root instruction.
    #>
    param([Parameter(Mandatory)][string] $Root)
    $bin = Join-Path $Root 'bin'
    $expected = @($script:LauncherFiles) + @($script:Entrypoints.Values)
    $present = @($expected | Where-Object { Test-Path -LiteralPath (Join-Path $bin $_) -PathType Leaf })
    if ($present.Count -eq 0) { return 'fresh' }
    if ($present.Count -ne $expected.Count) {
        throw 'The configured bin directory holds an incomplete launcher. Repair the bin directory, or reinitialize in a new WORKBENCH_HOME; nothing was changed.'
    }
    Assert-WorkbenchMarker -Marker (Join-Path $Root $script:MarkerFileName)
    'compatible'
}

function Install-WorkbenchLauncher {
    <# Installs the launcher once for a fresh root. A compatible existing launcher is reused unchanged and never republished. #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $LauncherStaging, [Parameter(Mandatory)][string] $State)
    if ($State -eq 'compatible') { return 'already-installed' }
    $bin = Join-Path $Root 'bin'
    $apphostSource = Join-Path $LauncherStaging $script:LauncherApphost
    if (-not (Test-Path -LiteralPath $apphostSource -PathType Leaf)) { throw 'The launcher build did not produce its apphost.' }
    foreach ($file in $script:LauncherFiles) { Copy-Item -LiteralPath (Join-Path $LauncherStaging $file) -Destination (Join-Path $bin $file) }
    foreach ($entry in $script:Entrypoints.Values) { Copy-Item -LiteralPath $apphostSource -Destination (Join-Path $bin $entry) }
    'installed'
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
    Builds one complete immutable three-tool deployment from the clean committed source checkout of $SourceRoot and, only after
    every apphost is built and verified, atomically replaces the pointer of exactly one channel. The default channel and the
    development channel are independent; the process's WORKBENCH_DEV selector is never consulted. A failure leaves every
    pointer unchanged.
    #>
    param(
        [Parameter(Mandatory)][string] $SourceRoot,
        [ValidateSet('default', 'development')][string] $Channel = 'default'
    )
    $root = Get-WorkbenchConfiguredRoot
    Initialize-WorkbenchRoot -Root $root -SourceRoot $SourceRoot
    $identity = Get-WorkbenchSourceIdentity -SourceRoot $SourceRoot
    $sha = $identity.Head
    $products = @(Get-WorkbenchProducts -SourceRoot $SourceRoot)
    $deploymentId = New-WorkbenchDeploymentId -Sha $sha
    $staging = Join-Path $root (Join-Path 'staging' $deploymentId)
    $launcherStaging = "$staging.launcher"
    $finalDirectory = Join-Path $root (Join-Path 'deployments' $deploymentId)
    if ((Test-Path -LiteralPath $staging) -or (Test-Path -LiteralPath $finalDirectory)) { throw 'The generated deployment ID collided with an existing directory; nothing was built.' }
    $launcherState = Get-WorkbenchLauncherState -Root $root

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
        if ($launcherState -eq 'fresh') {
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

        $launcherState = Install-WorkbenchLauncher -Root $root -LauncherStaging $launcherOutput -State $launcherState

        $manifest = New-WorkbenchManifest -DeploymentId $deploymentId -Sha $sha -Version $version
        Write-WorkbenchUtf8 -Path (Join-Path $staging $script:ManifestFileName) -Text (ConvertTo-Json -InputObject $manifest -Depth 6)

        # Publication of the complete deployment: a same-volume rename. Every apphost was verified above.
        [IO.Directory]::Move($staging, $finalDirectory)
        Remove-Item -LiteralPath $launcherStaging -Recurse -Force -ErrorAction SilentlyContinue
    }
    catch
    {
        if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
        if (Test-Path -LiteralPath $launcherStaging) { Remove-Item -LiteralPath $launcherStaging -Recurse -Force -ErrorAction SilentlyContinue }
        throw
    }

    # Only the explicitly targeted channel pointer changes, after the complete deployment exists.
    $previous = Set-WorkbenchPointer -Root $root -Channel $Channel -DeploymentId $deploymentId
    [pscustomobject]@{
        Root = $root
        Channel = $Channel
        DeploymentId = $deploymentId
        SourceRevision = $sha
        Version = $version
        PreviousDeployment = $previous
        LauncherState = $launcherState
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

Export-ModuleMember -Function Get-WorkbenchConfiguredRoot, Assert-WorkbenchOwnedRoot, Initialize-WorkbenchRoot, Invoke-WorkbenchDeploy,
    Test-WorkbenchDeployment, Get-WorkbenchChannelDeploymentId, Get-WorkbenchChannelSelection, Get-WorkbenchPointerFileName,
    Get-WorkbenchProducts, Get-WorkbenchEntrypoints, Get-WorkbenchBuildInfo, Get-WorkbenchSourceIdentity
