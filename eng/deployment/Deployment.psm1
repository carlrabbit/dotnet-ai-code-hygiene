#requires -Version 7.0
# Direct local installation of the two active workbench products (M0054). One saved installation root holds two fixed
# directories, <root>\default and <root>\dev. Each channel contains the managed Autoformat publish and single-file Native AOT
# AgentTrace executable, under their command names, plus the product dependencies. AgentTrace's separately published NuGet tool stays managed.
# There is no launcher, channel pointer, manifest, protocol, migration or backup. A channel is replaced by moving the previous
# directory aside, moving a verified staged directory into place, and deleting the aside copy only after success.
# Everything here is local: no package feed, no release version, no environment selection and no PATH change.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:RuntimeIdentifier = 'win-x64'
$script:Sha40Pattern = '^[0-9a-f]{40}$'
$script:SetupDirectoryName = 'DotNetAiWorkbench'
$script:SetupFileName = 'setup.json'
# The two active products: the command-name apphost each installs, keyed by the release registry key. Hygiene is not listed.
$script:Entrypoints = [ordered]@{
    autoformat = 'dotnet-autoformat.exe'
    agenttrace = 'agenttrace.exe'
}
# The fixed channel directories under the installation root.
$script:ChannelDirectories = [ordered]@{
    default     = 'default'
    development = 'dev'
}
# Variables that no Workbench product reads any more. Status reports them by name for information only; their values are never printed.
$script:ObsoleteVariables = @('WORKBENCH_HOME', 'WORKBENCH_DEV', 'WORKBENCH_REVISION', 'WORKBENCH_SOURCE', 'AGENTTRACE_SESSION', 'AGENTTRACE_ACTOR', 'AGENTTRACE_CAPTURE_COMMANDS')

function Get-WorkbenchEntrypoints {
    <# Command-name apphost file by product key. #>
    $script:Entrypoints
}

function Get-WorkbenchChannelDirectoryName {
    <# The fixed directory name of one channel under the installation root. #>
    param([Parameter(Mandatory)][ValidateSet('default', 'development')][string] $Channel)
    $script:ChannelDirectories[$Channel]
}

function Get-WorkbenchObsoleteVariables {
    <# Obsolete Workbench variable names: informational only, never read. #>
    $script:ObsoleteVariables
}

function Get-WorkbenchProducts {
    <# The two active products, read from the shared release registry rather than a second list. Hygiene is not registered. #>
    param([Parameter(Mandatory)][string] $SourceRoot)
    $registry = Import-PowerShellDataFile -LiteralPath (Join-Path $SourceRoot 'eng/release/registry.psd1')
    foreach ($key in $script:Entrypoints.Keys) {
        $entry = @($registry.Tools | Where-Object { $_.Key -ceq $key })
        if ($entry.Count -ne 1) { throw "The release registry must list exactly one '$key' tool; found $($entry.Count)." }
        # The SDK names the apphost after the project's AssemblyName, which equals the project file name for these two products.
        $assembly = [IO.Path]::GetFileNameWithoutExtension($entry[0].Project)
        [pscustomobject]@{
            Key          = $key
            Project      = $entry[0].Project
            AssemblyName = $assembly
            Apphost      = "$assembly.exe"
            Entrypoint   = $script:Entrypoints[$key]
            NativeAot    = ($key -ceq 'agenttrace')
        }
    }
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

function Write-WorkbenchUtf8 {
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)][string] $Text)
    [IO.File]::WriteAllText($Path, $Text, [Text.UTF8Encoding]::new($false))
}

function Assert-WorkbenchNoReparse {
    param([Parameter(Mandatory)][string] $Path)
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $attributes = [IO.File]::GetAttributes($Path)
    if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "'$Path' is a junction or symbolic link. Use a plain local directory."
    }
}

function Test-WorkbenchPathWithin {
    <# True when Path is Container or lies beneath it. #>
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)][string] $Container)
    $p = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $c = [IO.Path]::GetFullPath($Container).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $p.StartsWith($c, [StringComparison]::OrdinalIgnoreCase)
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
    $root
}

function Assert-WorkbenchRootUsable {
    <# Basic filesystem hygiene for the installation root: not a volume root, not overlapping the source checkout, a plain directory if it exists. #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $SourceRoot)
    if ($Root -ieq [IO.Path]::GetPathRoot($Root).TrimEnd('\', '/')) { throw 'The installation root must not be a volume root.' }
    if (Test-WorkbenchPathWithin -Path $Root -Container $SourceRoot) { throw 'The installation root must not be inside the source checkout.' }
    if (Test-WorkbenchPathWithin -Path $SourceRoot -Container $Root) { throw 'The installation root must not contain the source checkout.' }
    if (Test-Path -LiteralPath $Root) {
        if (-not (Test-Path -LiteralPath $Root -PathType Container)) { throw 'The installation root exists and is not a directory.' }
        Assert-WorkbenchNoReparse -Path $Root
    }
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
    saved. Otherwise the saved setup supplies it; with neither, the caller receives an actionable setup instruction and nothing is changed.
    #>
    param([AllowNull()][AllowEmptyString()][string] $InstallationRoot, [AllowNull()][AllowEmptyString()][string] $SettingsPath)
    if (-not [string]::IsNullOrEmpty($InstallationRoot)) {
        return [pscustomobject]@{ Root = (Get-WorkbenchValidatedRoot -Path $InstallationRoot); Source = 'explicit invocation' }
    }
    $settings = Get-WorkbenchSettingsPath -SettingsPath $SettingsPath
    $saved = Read-WorkbenchSetup -SettingsPath $settings
    if ($null -eq $saved) {
        throw "No installation root is configured. Run .\eng\setup.ps1 -InstallationRoot <absolute local path> once, or pass -InstallationRoot to this command. Setup file: $settings. Nothing was changed."
    }
    [pscustomobject]@{ Root = (Get-WorkbenchValidatedRoot -Path $saved); Source = 'saved setup' }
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
    <# Build identity for one deployment pair: the source commit, a UTC stamp and a random suffix. It is never a directory lookup key. #>
    param([Parameter(Mandatory)][string] $Sha)
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd', [Globalization.CultureInfo]::InvariantCulture) + 'T' + [DateTime]::UtcNow.ToString('HHmmss', [Globalization.CultureInfo]::InvariantCulture) + 'Z'
    $suffix = [guid]::NewGuid().ToString('N').Substring(0, 8)
    "$Sha-$stamp-$suffix"
}

function Invoke-WorkbenchProcess {
    <#
    Runs one executable with captured output and an exact environment: each value sets a variable and $null removes it. Returns the
    exit code and both streams, so probes and status never leak the caller's environment or print unexpected output.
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

function Get-WorkbenchBuildInfo {
    <# The product's own --build-info identity, from real execution of the apphost. A nonzero exit or invalid JSON is an error. #>
    param([Parameter(Mandatory)][string] $Apphost)
    $name = [IO.Path]::GetFileName($Apphost)
    $result = Invoke-WorkbenchProcess -FilePath $Apphost -Arguments @('--build-info')
    if ($result.ExitCode -ne 0) { throw "$name --build-info exited with code $($result.ExitCode)." }
    try { $result.Stdout | ConvertFrom-Json } catch { throw "Build information for $name is not valid JSON." }
}

function Assert-WorkbenchBuildInfo {
    <# A product must identify exactly the expected key, deployment and commit as clean; never inferred. #>
    param($Info, [string] $Key, [string] $DeploymentId, [string] $Sha)
    if ($Info.tool -cne $Key) { throw "Build information reports tool '$($Info.tool)' where '$Key' was expected." }
    if ($Info.deploymentId -cne $DeploymentId) { throw "Build information for '$Key' does not carry the deployment ID being verified." }
    if ($Info.sourceRevision -cne $Sha) { throw "Build information for '$Key' does not carry the source commit being verified." }
    if ($Info.sourceState -cne 'clean') { throw "Build information for '$Key' does not verify a clean source state." }
}

function Test-WorkbenchNativePe {
    <# Verify a win-x64 PE executable without a CLR runtime header; filenames and build-info claims are not proof of AOT. #>
    param([Parameter(Mandatory)][string] $Path)
    try {
        $stream = [IO.File]::OpenRead($Path)
        $reader = [IO.BinaryReader]::new($stream)
        try {
            if ($reader.ReadUInt16() -ne 0x5A4D) { return $false }
            $stream.Position = 0x3c
            $peOffset = $reader.ReadInt32()
            if ($peOffset -lt 64 -or $peOffset -gt ($stream.Length - 96)) { return $false }
            $stream.Position = $peOffset
            if ($reader.ReadUInt32() -ne 0x00004550 -or $reader.ReadUInt16() -ne 0x8664) { return $false }
            $stream.Position += 14 # Remaining COFF fields through the number of symbols
            $optionalSize = $reader.ReadUInt16()
            $stream.Position += 2 # Characteristics follows SizeOfOptionalHeader in the COFF header
            $optionalStart = $stream.Position
            $magic = $reader.ReadUInt16()
            $directoryStart = if ($magic -eq 0x20b) { $optionalStart + 112 } elseif ($magic -eq 0x10b) { $optionalStart + 96 } else { return $false }
            if ($directoryStart + (15 * 8) -gt ($optionalStart + $optionalSize)) { return $false }
            $stream.Position = $directoryStart + (14 * 8)
            $clrRva = $reader.ReadUInt32()
            $clrSize = $reader.ReadUInt32()
            return ($clrRva -eq 0 -and $clrSize -eq 0)
        }
        finally { $reader.Dispose() }
    }
    catch { return $false }
}

function Test-WorkbenchDirectInstall {
    <# Recognize the managed Autoformat assembly and either prior managed or current verified native AgentTrace shape. #>
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)] $Products)
    foreach ($product in $Products) {
        if (-not (Test-Path -LiteralPath (Join-Path $Path $product.Entrypoint) -PathType Leaf)) { return $false }
        $assembly = Join-Path $Path "$($product.AssemblyName).dll"
        if ($product.NativeAot) {
            # Previous channels may contain the managed fallback or the new AOT shape; never infer native from filename alone.
            if (Test-Path -LiteralPath $assembly -PathType Leaf) {
                if (-not (Test-Path -LiteralPath (Join-Path $Path "$($product.AssemblyName).runtimeconfig.json") -PathType Leaf)) { return $false }
            }
            elseif (-not (Test-WorkbenchNativePe -Path (Join-Path $Path $product.Entrypoint))) { return $false }
        }
        elseif (-not (Test-Path -LiteralPath $assembly -PathType Leaf)) { return $false }
    }
    $true
}

function Assert-WorkbenchChannelReplaceable {
    <#
    Checks the fixed channel directory before anything is built: absent or empty is replaceable; a nonempty directory is replaceable only
    when it is recognizably a previous direct installation. Anything else, including a file, a reparse point or unknown content, is refused.
    #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $DirectoryName, [Parameter(Mandatory)] $Products)
    $path = Join-Path $Root $DirectoryName
    if (-not (Test-Path -LiteralPath $path)) { return 'absent' }
    $item = Get-Item -LiteralPath $path -Force
    if (-not $item.PSIsContainer) { throw "The '$DirectoryName' path '$path' is not a directory. Move it aside, then retry. Nothing was changed." }
    Assert-WorkbenchNoReparse -Path $path
    if (@(Get-ChildItem -LiteralPath $path -Force).Count -eq 0) { return 'empty' }
    if (-not (Test-WorkbenchDirectInstall -Path $path -Products $Products)) {
        throw "The '$DirectoryName' directory '$path' is not a recognizable direct Workbench installation (its command executables and managed assemblies are not all present). Choose a fresh installation root or move that directory aside. Nothing was changed."
    }
    'present'
}

function Publish-WorkbenchProduct {
    <# One real SDK publish of a product into an owned output directory. Returns the published apphost (SDK name). #>
    param(
        [Parameter(Mandatory)][string] $SourceRoot,
        [Parameter(Mandatory)] $Product,
        [Parameter(Mandatory)][string] $OutputDirectory,
        [Parameter(Mandatory)][string] $DeploymentId,
        [Parameter(Mandatory)][string] $Sha
    )
    $project = Join-Path $SourceRoot $Product.Project
    $selfContained = if ($Product.NativeAot) { 'true' } else { 'false' }
    $arguments = @('publish', $project, '-c', 'Release', '-r', $script:RuntimeIdentifier, '--self-contained', $selfContained, '-o', $OutputDirectory, '--nologo',
        "-p:WorkbenchDeploymentId=$DeploymentId", "-p:WorkbenchSourceRevision=$Sha", '-p:WorkbenchSourceState=clean')
    if ($Product.NativeAot) { $arguments += '-p:AgentTraceLocalNative=true' }
    $result = Invoke-WorkbenchProcess -FilePath 'dotnet' -Arguments $arguments
    if ($result.ExitCode -ne 0) {
        throw "Publishing $($Product.Key) failed with exit code $($result.ExitCode). Its output: $($result.Stdout)$($result.Stderr)"
    }
    $apphost = Join-Path $OutputDirectory $Product.Apphost
    if (-not (Test-Path -LiteralPath $apphost -PathType Leaf)) { throw "Publishing $($Product.Key) did not produce $($Product.Apphost)." }
    $apphost
}

function Compose-WorkbenchChannelDirectory {
    <#
    Copies every published product into one flat staging directory. The SDK apphost is replaced by its command name; the managed
    DLL, runtime configuration and dependencies keep their names. An identical file at the same relative path may be shared; differing
    bytes fail clearly instead of taking one writer silently.
    #>
    param([Parameter(Mandatory)] $Products, [Parameter(Mandatory)][hashtable] $Published, [Parameter(Mandatory)][string] $Directory)
    New-Item -ItemType Directory -Path $Directory | Out-Null
    $owners = @{}
    foreach ($product in $Products) {
        $source = $Published[$product.Key]
        foreach ($file in Get-ChildItem -LiteralPath $source -Recurse -File -Force) {
            $relative = [IO.Path]::GetRelativePath($source, $file.FullName)
            if ($relative -ceq $product.Apphost) { continue }
            $target = Join-Path $Directory $relative
            if (Test-Path -LiteralPath $target -PathType Leaf) {
                $existing = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
                $incoming = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
                if ($existing -ceq $incoming) { continue }
                throw "Products $($owners[$relative]) and $($product.Key) both provide '$relative' with different bytes. Nothing was replaced; resolve the dependency conflict before deploying."
            }
            New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $target
            $owners[$relative] = $product.Key
        }
        Copy-Item -LiteralPath (Join-Path $source $product.Apphost) -Destination (Join-Path $Directory $product.Entrypoint)
    }
}

function Assert-WorkbenchStagedChannel {
    <#
    Verifies the assembled staging directory before any replacement: every product's entrypoint and assemblies are present, and each
    real entrypoint reports the expected tool, deployment identity, source commit and clean state, with one shared version.
    #>
    param([Parameter(Mandatory)][string] $Directory, [Parameter(Mandatory)] $Products, [Parameter(Mandatory)][string] $DeploymentId, [Parameter(Mandatory)][string] $Sha)
    $infos = [ordered]@{}
    foreach ($product in $Products) {
        $required = if ($product.NativeAot) { @($product.Entrypoint) } else { @($product.Entrypoint, "$($product.AssemblyName).dll", "$($product.AssemblyName).runtimeconfig.json", "$($product.AssemblyName).deps.json") }
        foreach ($name in $required) {
            if (-not (Test-Path -LiteralPath (Join-Path $Directory $name) -PathType Leaf)) { throw "The staged $($product.Key) product lacks '$name'. Nothing was replaced." }
        }
        if ($product.NativeAot) {
            foreach ($name in @("$($product.AssemblyName).dll", "$($product.AssemblyName).runtimeconfig.json", "$($product.AssemblyName).deps.json")) {
                if (Test-Path -LiteralPath (Join-Path $Directory $name) -PathType Leaf) { throw "The staged Native AOT AgentTrace unexpectedly contains managed sidecar '$name'. Nothing was replaced." }
            }
            if (-not (Test-WorkbenchNativePe -Path (Join-Path $Directory $product.Entrypoint))) { throw 'The staged AgentTrace is not a native x64 PE without a CLR header. Nothing was replaced.' }
        }
        $info = Get-WorkbenchBuildInfo -Apphost (Join-Path $Directory $product.Entrypoint)
        Assert-WorkbenchBuildInfo -Info $info -Key $product.Key -DeploymentId $DeploymentId -Sha $Sha
        if ($product.NativeAot -and $info.nativeAot -ne $true) { throw 'The staged AgentTrace does not report its local Native AOT build mode. Nothing was replaced.' }
        $infos[$product.Key] = $info
    }
    $versions = @($infos.Values | ForEach-Object { $_.version } | Sort-Object -Unique)
    if ($versions.Count -ne 1) { throw "The staged products report different versions: $($versions -join ', '). Nothing was replaced." }
    $infos
}

function Install-WorkbenchChannelDirectory {
    <#
    Replaces one fixed channel directory. The previous directory (if any) is renamed to an owned temporary sibling, the verified staged
    directory is moved into its place, and the temporary copy is deleted only after success. If the move fails the previous directory is
    restored; if restoration also fails both locations are reported and left in place. Locked files are refused with an instruction.
    #>
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $DirectoryName,
        [Parameter(Mandatory)][string] $Staging,
        [scriptblock] $BeforeReplacement = $null
    )
    $destination = Join-Path $Root $DirectoryName
    $previous = $null
    if (Test-Path -LiteralPath $destination) {
        $previous = Join-Path $Root ('.previous-' + $DirectoryName + '-' + [guid]::NewGuid().ToString('N'))
        try { [IO.Directory]::Move($destination, $previous) }
        catch {
            throw "The '$DirectoryName' directory cannot be moved aside ($($_.Exception.Message)). Close the Workbench tools that run from it, then retry. Nothing was replaced."
        }
    }
    try {
        if ($null -ne $BeforeReplacement) { & $BeforeReplacement }
        [IO.Directory]::Move($Staging, $destination)
    }
    catch {
        $failure = $_
        if ($null -ne $previous) {
            try { [IO.Directory]::Move($previous, $destination) }
            catch {
                $preserved = [InvalidOperationException]::new("Replacing '$DirectoryName' failed and restoring the previous directory also failed. The previous installation is at '$previous' and the staged one at '$Staging'; both are left for inspection. Original error: $($failure.Exception.Message)")
                $preserved.Data['WorkbenchPreserveStaging'] = $true
                throw $preserved
            }
            throw "Replacing '$DirectoryName' failed; the previous directory was restored. $($failure.Exception.Message)"
        }
        throw "Replacing '$DirectoryName' failed. $($failure.Exception.Message)"
    }
    if ($null -ne $previous) {
        try { Remove-Item -LiteralPath $previous -Recurse -Force }
        catch { Write-Warning "The previous '$DirectoryName' directory could not be removed completely and is left at: $previous" }
    }
    [pscustomobject]@{ Replaced = ($null -ne $previous); Previous = $previous }
}

function Invoke-WorkbenchDeploy {
    <#
    Builds one complete deployment pair from this checkout's clean committed source and replaces the selected fixed channel directory.
    Every product is published and verified in an owned staging directory under the root before anything selected is touched.
    #>
    param(
        [Parameter(Mandatory)][string] $SourceRoot,
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][ValidateSet('default', 'development')][string] $Channel,
        [scriptblock] $BeforeReplacement = $null
    )
    $source = Get-WorkbenchSourceIdentity -SourceRoot $SourceRoot
    Assert-WorkbenchRootUsable -Root $Root -SourceRoot $SourceRoot
    $directoryName = Get-WorkbenchChannelDirectoryName -Channel $Channel
    $products = @(Get-WorkbenchProducts -SourceRoot $SourceRoot)
    [void](Assert-WorkbenchChannelReplaceable -Root $Root -DirectoryName $directoryName -Products $products)
    New-Item -ItemType Directory -Path $Root -Force | Out-Null

    $deploymentId = New-WorkbenchDeploymentId -Sha $source.Head
    $work = Join-Path $Root ('.staging-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $work | Out-Null
    $preserve = $false
    try {
        $published = @{}
        foreach ($product in $products) {
            $output = Join-Path $work ('publish-' + $product.Key)
            [void](Publish-WorkbenchProduct -SourceRoot $SourceRoot -Product $product -OutputDirectory $output -DeploymentId $deploymentId -Sha $source.Head)
            $published[$product.Key] = $output
        }
        if ((Get-WorkbenchSourceIdentity -SourceRoot $SourceRoot).Head -cne $source.Head) {
            throw 'The source HEAD changed while publishing; nothing was replaced. Deploy again from a stable checkout.'
        }
        $staging = Join-Path $work 'channel'
        Compose-WorkbenchChannelDirectory -Products $products -Published $published -Directory $staging
        $infos = Assert-WorkbenchStagedChannel -Directory $staging -Products $products -DeploymentId $deploymentId -Sha $source.Head
        try {
            $replacement = Install-WorkbenchChannelDirectory -Root $Root -DirectoryName $directoryName -Staging $staging -BeforeReplacement $BeforeReplacement
        }
        catch {
            if ($_.Exception.Data.Contains('WorkbenchPreserveStaging')) { $preserve = $true }
            throw
        }
    }
    finally {
        if (-not $preserve -and (Test-Path -LiteralPath $work)) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
    }
    [pscustomobject]@{
        Channel      = $Channel
        Directory    = (Join-Path $Root $directoryName)
        DeploymentId = $deploymentId
        SourceRevision = $source.Head
        Version      = @($infos.Values)[0].version
        Replaced     = $replacement.Replaced
        Previous     = $replacement.Previous
    }
}

function Get-WorkbenchChannelReport {
    <# Read-only state of one channel directory: absent, present and verified, or incomplete with the exact problems. Runs each entrypoint's --build-info. #>
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $DirectoryName, [Parameter(Mandatory)] $Products)
    $path = Join-Path $Root $DirectoryName
    if (-not (Test-Path -LiteralPath $path)) { return [pscustomobject]@{ Directory = $path; State = 'absent'; Problems = @(); Builds = @() } }
    $problems = [Collections.Generic.List[string]]::new()
    $builds = [Collections.Generic.List[object]]::new()
    foreach ($product in $Products) {
        $apphost = Join-Path $path $product.Entrypoint
        if (-not (Test-Path -LiteralPath $apphost -PathType Leaf)) { $problems.Add("$($product.Entrypoint) is missing"); continue }
        try { $builds.Add([pscustomobject]@{ Entrypoint = $product.Entrypoint; Info = (Get-WorkbenchBuildInfo -Apphost $apphost) }) }
        catch { $problems.Add("$($product.Entrypoint): $($_.Exception.Message)") }
    }
    [pscustomobject]@{ Directory = $path; State = $(if ($problems.Count -eq 0) { 'present' } else { 'incomplete' }); Problems = @($problems); Builds = @($builds) }
}

Export-ModuleMember -Function Get-WorkbenchEntrypoints, Get-WorkbenchChannelDirectoryName, Get-WorkbenchObsoleteVariables, Get-WorkbenchProducts,
    Get-WorkbenchSettingsPath, Get-WorkbenchValidatedRoot, Assert-WorkbenchRootUsable, Read-WorkbenchSetup, Save-WorkbenchSetup,
    Resolve-WorkbenchRoot, Get-WorkbenchSourceIdentity, Invoke-WorkbenchProcess, Get-WorkbenchBuildInfo, Assert-WorkbenchBuildInfo,
    Test-WorkbenchNativePe, Test-WorkbenchDirectInstall, Assert-WorkbenchChannelReplaceable, Publish-WorkbenchProduct, Compose-WorkbenchChannelDirectory, Assert-WorkbenchStagedChannel,
    Install-WorkbenchChannelDirectory, Invoke-WorkbenchDeploy, Get-WorkbenchChannelReport
