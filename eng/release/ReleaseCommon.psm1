# Shared release-infrastructure helpers for the workbench (M0035).
# Used by eng/release.ps1 (candidate preparation), eng/publish.ps1 (explicit publication) and the
# per-tool installed-consumer qualification scripts. Keep semantic release rules here, not in shell launchers.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:StableVersionPattern = '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$'
$script:PreviewVersionPattern = '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-preview\.(0|[1-9][0-9]*)$'
$script:PackageFileNamePattern = '^[A-Za-z0-9][A-Za-z0-9._-]*\.nupkg$'

function Get-WorkbenchRoot {
    <# The repository root that contains this eng/release module. #>
    [CmdletBinding()] param()
    (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
}

function Invoke-ReleaseProcess {
    <#
    Runs a native command with exact argument passing and returns its exit code and combined output.
    Does not throw on nonzero exit; callers decide whether the outcome is a failure or a classified result.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $FilePath,
        [string[]] $Arguments = @(),
        [string] $WorkingDirectory
    )
    $startInfo = [Diagnostics.ProcessStartInfo]::new($FilePath)
    foreach ($argument in $Arguments) { $startInfo.ArgumentList.Add($argument) }
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    if ($WorkingDirectory) { $startInfo.WorkingDirectory = $WorkingDirectory }
    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        [pscustomobject]@{ ExitCode = $process.ExitCode; Output = (($stdoutTask.Result, $stderrTask.Result) | Where-Object { $_ }) -join "`n" }
    }
    finally { $process.Dispose() }
}

function Invoke-ReleaseCommand {
    <# Runs a native command and throws, with the description, when it exits nonzero. Returns trimmed stdout+stderr. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Description,
        [Parameter(Mandatory)][string] $FilePath,
        [string[]] $Arguments = @(),
        [string] $WorkingDirectory
    )
    $result = Invoke-ReleaseProcess -FilePath $FilePath -Arguments $Arguments -WorkingDirectory $WorkingDirectory
    if ($result.ExitCode -ne 0) {
        # Report the most recent output so a failed stage is diagnosable without rerunning it.
        $tail = (@($result.Output -split "`r?`n") | Where-Object { $_.Trim() -ne '' } | Select-Object -Last 40) -join "`n"
        throw "$Description failed with exit code $($result.ExitCode).`n$tail"
    }
    $result.Output.Trim()
}

function Invoke-ReleaseProcessBytes {
    <# Runs a native command and returns stdout as exact bytes, for byte-identical comparisons. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $FilePath,
        [string[]] $Arguments = @(),
        [string] $WorkingDirectory
    )
    $startInfo = [Diagnostics.ProcessStartInfo]::new($FilePath)
    foreach ($argument in $Arguments) { $startInfo.ArgumentList.Add($argument) }
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    if ($WorkingDirectory) { $startInfo.WorkingDirectory = $WorkingDirectory }
    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $memory = [IO.MemoryStream]::new()
        $process.StandardOutput.BaseStream.CopyTo($memory)
        $process.WaitForExit()
        [pscustomobject]@{ ExitCode = $process.ExitCode; Stdout = $memory.ToArray(); Stderr = $stderrTask.Result }
    }
    finally { $process.Dispose() }
}

function Get-FileSha256Hex {
    [CmdletBinding()] param([Parameter(Mandatory)][string] $Path)
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-TextSha256Hex {
    [CmdletBinding()] param([Parameter(Mandatory)][string] $Text)
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Text))).ToLowerInvariant()
}

function Write-AtomicJson {
    <# Writes UTF-8 JSON without a byte-order mark through a temporary file, so a reader never sees a partial record. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Path, [Parameter(Mandatory)] $Value)
    $directory = Split-Path -Parent $Path
    New-Item -ItemType Directory -Force -Path $directory | Out-Null
    $temporary = $Path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    $json = $Value | ConvertTo-Json -Depth 32
    [IO.File]::WriteAllText($temporary, $json + "`n", [Text.UTF8Encoding]::new($false))
    Move-Item -LiteralPath $temporary -Destination $Path -Force
}

function Read-JsonFile {
    [CmdletBinding()] param([Parameter(Mandatory)][string] $Path)
    Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json -Depth 32
}

function Test-StableVersionText {
    [CmdletBinding()] param([string] $Version)
    [bool]($Version -match $script:StableVersionPattern)
}

function Test-PreviewVersionText {
    [CmdletBinding()] param([string] $Version)
    [bool]($Version -match $script:PreviewVersionPattern)
}

function Test-PrereleaseSequenceText {
    <# A prerelease sequence is one SemVer numeric identifier: 0 or a number without leading zeros. #>
    [CmdletBinding()] param([string] $Sequence)
    [bool]($Sequence -match '^(0|[1-9][0-9]*)$')
}

function New-PrereleaseSequence {
    <# The default fresh identifier for a candidate: UTC yyyyMMddHHmmss, generated once per candidate. #>
    [CmdletBinding()] param()
    (Get-Date).ToUniversalTime().ToString('yyyyMMddHHmmss', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-EffectiveVersionFromChannel {
    <# Independent expectation used to cross-check the MSBuild-evaluated effective version. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $BaseVersion, [Parameter(Mandatory)][bool] $Stable, [string] $Sequence)
    if ($Stable) { return $BaseVersion }
    "$BaseVersion-preview.$Sequence"
}

function Get-MSBuildGlobalArguments {
    <# The release global properties; every build, pack and evaluation in one candidate must use the same set. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][bool] $Stable, [Parameter(Mandatory)][string] $Sequence)
    $channel = if ($Stable) { 'true' } else { 'false' }
    @("-p:WorkbenchStable=$channel", "-p:WorkbenchPrereleaseSequence=$Sequence")
}

function Get-MSBuildProperties {
    <#
    Evaluates named MSBuild properties for one project with the supplied global arguments.
    Returns a hashtable keyed by property name. Missing or empty values are errors.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Project,
        [Parameter(Mandatory)][string[]] $Names,
        [string[]] $GlobalArguments = @()
    )
    $arguments = @('msbuild', (Join-Path $Root $Project), '-nologo') + @($Names | ForEach-Object { "-getProperty:$_" }) + $GlobalArguments
    $output = Invoke-ReleaseCommand -Description "MSBuild property evaluation for $Project" -FilePath 'dotnet' -Arguments $arguments -WorkingDirectory $Root
    $trimmed = $output.Trim()
    # A single requested property is printed as a bare value; several are printed as a JSON document.
    if ($trimmed -notmatch '^\{') {
        if ($Names.Count -ne 1) { throw "MSBuild evaluation of $Project returned an unexpected format for $($Names.Count) properties." }
        $Names = @($Names)
        $document = [pscustomobject]@{ Properties = [pscustomobject]@{ ($Names[0]) = $trimmed } }
    }
    else { $document = $trimmed | ConvertFrom-Json -Depth 8 }
    $values = @{}
    foreach ($name in $Names) {
        $value = $document.Properties.$name
        if ($null -eq $value -or [string]::IsNullOrWhiteSpace([string] $value)) { throw "MSBuild evaluation of $Project did not produce property '$name'." }
        $values[$name] = [string] $value
    }
    $values
}

function Get-RegistryDefinition {
    <#
    Loads and validates eng/release/registry.psd1. Validates shape, uniqueness, and file existence; the
    discovery scan (Assert-PackableToolDiscovery) is performed separately so it can be tested on a fixture.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root)
    $path = Join-Path $Root 'eng/release/registry.psd1'
    $data = Import-PowerShellDataFile -LiteralPath $path
    if ($data.SchemaVersion -ne 1) { throw "Unsupported release registry schema '$($data.SchemaVersion)'." }
    $tools = @($data.Tools)
    if ($tools.Count -eq 0) { throw 'The release registry defines no tools.' }
    $keys = @($tools | ForEach-Object { $_.Key })
    $projects = @($tools | ForEach-Object { $_.Project })
    if (@($keys | Sort-Object -Unique).Count -ne $keys.Count) { throw 'The release registry contains a duplicate tool key.' }
    if (@($projects | Sort-Object -Unique).Count -ne $projects.Count) { throw 'The release registry registers a project more than once.' }
    foreach ($tool in $tools) {
        if ($tool.Key -notmatch '^[a-z][a-z0-9-]*$') { throw "Invalid registry key '$($tool.Key)'." }
        foreach ($relative in @($tool.Project) + @($tool.TestProjects) + @($tool.Qualification)) {
            if (-not (Test-Path -LiteralPath (Join-Path $Root $relative) -PathType Leaf)) { throw "Registry entry '$($tool.Key)' names a missing file '$relative'." }
        }
        if (@($tool.TestProjects).Count -eq 0) { throw "Registry entry '$($tool.Key)' has no focused test project." }
    }
    foreach ($relative in @($data.SharedTestProjects)) {
        if (-not (Test-Path -LiteralPath (Join-Path $Root $relative) -PathType Leaf)) { throw "Shared test project '$relative' is missing." }
    }
    $data
}

function Get-PackableToolProjects {
    <# Finds every source or test project in the repository that declares PackAsTool=true, excluding build output. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root)
    $directories = Get-ChildItem -LiteralPath $Root -Recurse -File -Filter '*.csproj' -Force |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj|artifacts|TestResults|\.git)[\\/]' }
    $found = foreach ($file in $directories) {
        if (Select-String -LiteralPath $file.FullName -Pattern '<PackAsTool>\s*true\s*</PackAsTool>' -Quiet) {
            [IO.Path]::GetRelativePath($Root, $file.FullName).Replace('\', '/')
        }
    }
    @($found | Sort-Object)
}

function Assert-PackableToolDiscovery {
    <# Every project that declares PackAsTool must be registered exactly once, and every registered project must declare it. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)] $Registry)
    $registered = @($Registry.Tools | ForEach-Object { $_.Project } | Sort-Object)
    $discovered = @(Get-PackableToolProjects -Root $Root)
    $unregistered = @($discovered | Where-Object { $_ -notin $registered })
    if ($unregistered.Count -gt 0) { throw "Packable tool project(s) are not registered in eng/release/registry.psd1: $($unregistered -join ', ')." }
    $notPackable = @($registered | Where-Object { $_ -notin $discovered })
    if ($notPackable.Count -gt 0) { throw "Registered project(s) do not declare PackAsTool=true: $($notPackable -join ', ')." }
}

function Get-RegisteredToolPlan {
    <#
    Resolves each registered tool's package identity from evaluated MSBuild metadata for one channel.
    Returns objects with Key, Project, PackageId, Version, Command, TestProjects, Qualification.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)] $Registry,
        [Parameter(Mandatory)][string[]] $GlobalArguments
    )
    foreach ($tool in @($Registry.Tools)) {
        $values = Get-MSBuildProperties -Root $Root -Project $tool.Project -Names @('PackageId', 'Version', 'ToolCommandName', 'PackAsTool', 'IsPackable') -GlobalArguments $GlobalArguments
        if ($values['PackAsTool'] -ne 'true') { throw "Registered project '$($tool.Project)' does not evaluate PackAsTool=true." }
        if ($values['IsPackable'] -ne 'true') { throw "Registered project '$($tool.Project)' is not packable." }
        [pscustomobject]@{
            Key = $tool.Key
            Project = $tool.Project
            PackageId = $values['PackageId']
            Version = $values['Version']
            Command = $values['ToolCommandName']
            TestProjects = @($tool.TestProjects)
            Qualification = $tool.Qualification
        }
    }
}

function Get-NupkgMetadata {
    <# Reads the package identity and tool commands from the .nupkg itself, not from file names or source. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Path)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $nuspecEntries = @($archive.Entries | Where-Object { $_.FullName -match '^[^/]+\.nuspec$' })
        if ($nuspecEntries.Count -ne 1) { throw "Package '$([IO.Path]::GetFileName($Path))' must contain exactly one root nuspec." }
        $reader = [IO.StreamReader]::new($nuspecEntries[0].Open())
        try { [xml] $nuspec = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $packageId = [string] $nuspec.package.metadata.id
        $version = [string] $nuspec.package.metadata.version
        $commands = @()
        $settings = @($archive.Entries | Where-Object { $_.FullName -match '^tools/[^/]+/[^/]+/DotnetToolSettings\.xml$' })
        if ($settings.Count -gt 0) {
            $settingsReader = [IO.StreamReader]::new($settings[0].Open())
            try { [xml] $toolSettings = $settingsReader.ReadToEnd() } finally { $settingsReader.Dispose() }
            $commands = @($toolSettings.DotNetCliTool.Commands.Command | ForEach-Object { [string] $_.Name })
        }
        [pscustomobject]@{ FileName = [IO.Path]::GetFileName($Path); PackageId = $packageId; Version = $version; Commands = $commands }
    }
    finally { $archive.Dispose() }
}

function Get-OfficialStageNames {
    <# The fixed, ordered stages every official candidate passes before its manifest is written. #>
    [CmdletBinding()] param()
    @('clean-checkpoint', 'solution-build', 'tests', 'pack', 'package-set', 'package-identity', 'installed-qualification', 'source-recheck')
}

function Assert-QualificationBinding {
    <#
    Verifies one installed-package qualification result against the exact package bytes and the source commit of
    the candidate. A result that names other bytes, another identity or another revision cannot qualify a package.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] $Result,
        [Parameter(Mandatory)] $Entry,
        [Parameter(Mandatory)][string] $PackagePath,
        [Parameter(Mandatory)][string] $Version,
        [Parameter(Mandatory)][string] $SourceCommit
    )
    $key = [string] $Entry.Key
    if ($key -eq '') { $key = [string] $Entry.key }
    $packageId = [string] $Entry.PackageId
    if ($packageId -eq '') { $packageId = [string] $Entry.packageId }
    $command = [string] $Entry.Command
    if ($command -eq '') { $command = [string] $Entry.command }
    $fileName = Split-Path -Leaf $PackagePath
    if ($Result.qualificationSchemaVersion -ne 2) { throw "Qualification result for '$key' does not use the current binding schema." }
    if ($Result.status -cne 'passed') { throw "Qualification of '$key' did not pass." }
    if ($Result.key -cne $key -or $Result.packageId -cne $packageId -or $Result.version -cne $Version -or $Result.command -cne $command) {
        throw "Qualification result for '$key' names a different package identity."
    }
    if ($Result.packageFileName -cne $fileName) { throw "Qualification result for '$key' names '$($Result.packageFileName)', not '$fileName'." }
    if ($Result.packageSha256 -cne (Get-FileSha256Hex -Path $PackagePath)) { throw "Qualification result for '$key' is bound to different package bytes; it does not qualify this candidate." }
    if ($Result.sourceCommit -cne $SourceCommit) { throw "Qualification result for '$key' was produced for source '$($Result.sourceCommit)', not the candidate source '$SourceCommit'." }
    if (@($Result.scenarios).Count -eq 0) { throw "Qualification result for '$key' records no scenarios." }
}

function Get-GitCheckpoint {
    <# Returns the HEAD commit and whether the working tree, including untracked non-ignored files, is clean. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root)
    $commit = Invoke-ReleaseCommand -Description 'Git HEAD identification' -FilePath 'git' -Arguments @('rev-parse', '--verify', 'HEAD') -WorkingDirectory $Root
    $status = Invoke-ReleaseCommand -Description 'Git working-tree status' -FilePath 'git' -Arguments @('status', '--porcelain', '--untracked-files=all') -WorkingDirectory $Root
    [pscustomobject]@{ Commit = $commit; Clean = [string]::IsNullOrWhiteSpace($status); Status = $status }
}

function Get-ToolchainIdentity {
    [CmdletBinding()] param([Parameter(Mandatory)][string] $Root)
    [pscustomobject]@{
        dotnet = Invoke-ReleaseCommand -Description 'dotnet version' -FilePath 'dotnet' -Arguments @('--version') -WorkingDirectory $Root
        git = Invoke-ReleaseCommand -Description 'git version' -FilePath 'git' -Arguments @('--version') -WorkingDirectory $Root
        powershell = $PSVersionTable.PSVersion.ToString()
        os = [Runtime.InteropServices.RuntimeInformation]::OSDescription
    }
}

Export-ModuleMember -Function Get-OfficialStageNames, Assert-QualificationBinding, Get-WorkbenchRoot, Invoke-ReleaseProcess, Invoke-ReleaseCommand, Invoke-ReleaseProcessBytes, Get-FileSha256Hex, Get-TextSha256Hex, Write-AtomicJson, Read-JsonFile, Test-StableVersionText, Test-PreviewVersionText, Test-PrereleaseSequenceText, New-PrereleaseSequence, Get-EffectiveVersionFromChannel, Get-MSBuildGlobalArguments, Get-MSBuildProperties, Get-RegistryDefinition, Get-PackableToolProjects, Assert-PackableToolDiscovery, Get-RegisteredToolPlan, Get-NupkgMetadata, Get-GitCheckpoint, Get-ToolchainIdentity
