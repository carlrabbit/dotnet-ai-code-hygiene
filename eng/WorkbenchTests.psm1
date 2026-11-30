# Shared test execution for the authoritative validation entrypoints and release preparation.
# Agents select tests through eng/<tool>/validate.ps1 -Project/-Class/-Method. Runner-specific arguments
# (Microsoft.Testing.Platform tree-node filters) are constructed only here.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'release/ReleaseCommon.psm1')

$script:ClassSelectorPattern = '^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$'
$script:IdentifierPattern = '^[A-Za-z_][A-Za-z0-9_]*$'

function Get-WorkbenchTestProjectAlias {
    [CmdletBinding()] param([Parameter(Mandatory)][string] $Project)
    $parts = [IO.Path]::GetFileNameWithoutExtension($Project) -split '\.'
    if ($parts.Count -ge 2 -and $parts[-1] -ceq 'Tests') { return $parts[-2] }
    $parts[-1]
}

function Get-WorkbenchTreeNodeFilter {
    <#
    Maps exact selectors to the runner's tree-node path /<assembly>/<namespace>/<class>/<method>. A short class name
    matches any namespace; a namespace-qualified name pins the namespace. Wildcards and expressions are rejected.
    #>
    [CmdletBinding()]
    param([string] $Class, [string] $Method)
    if ([string]::IsNullOrEmpty($Class)) {
        if (-not [string]::IsNullOrEmpty($Method)) { throw '-Method requires -Class.' }
        return $null
    }
    if ($Class -notmatch $script:ClassSelectorPattern) {
        throw "Class selector '$Class' must be a C# class name or namespace-qualified class name; wildcards and filter expressions are not accepted."
    }
    if (-not [string]::IsNullOrEmpty($Method) -and $Method -notmatch $script:IdentifierPattern) {
        throw "Method selector '$Method' must be a simple C# method name; wildcards and filter expressions are not accepted."
    }
    $segments = @($Class.Split('.'))
    $namespace = if ($segments.Count -eq 1) { '*' } else { ($segments[0..($segments.Count - 2)]) -join '.' }
    $leaf = if ([string]::IsNullOrEmpty($Method)) { '*' } else { $Method }
    "/*/$namespace/$($segments[-1])/$leaf"
}

function Get-WorkbenchDiscoveredTests {
    <#
    Asks the pinned runner which tests a built test project contains (dotnet test --list-tests json). Nothing is executed.
    Returns namespace, class and method identity from the runner's own discovery; no source scanning or custom catalog.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $Project, [string[]] $GlobalArguments = @(), [switch] $NoBuild)
    # Discovery reads the built test assembly. The SDK's aggregated listing omits class identity, so the assembly is queried
    # directly; it is built first unless the caller guarantees the existing build (release, -NoBuild).
    $projectPath = Join-Path $Root $Project
    if (-not $NoBuild) {
        $buildOutput = @(& dotnet build $projectPath -c Release @GlobalArguments 2>&1 | ForEach-Object { "$_" })
        if ($LASTEXITCODE -ne 0) { $buildOutput | ForEach-Object { Write-Output $_ }; throw "Build of $Project failed with exit code $LASTEXITCODE; discovery is not evidence." }
    }
    $projectDirectory = Split-Path -Parent $projectPath
    $assemblyName = [IO.Path]::GetFileNameWithoutExtension($projectPath)
    $assembly = Get-ChildItem -LiteralPath (Join-Path $projectDirectory 'bin/Release') -Filter "$assemblyName.dll" -Recurse -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if (-not $assembly) { throw "No built test assembly for $Project was found for discovery." }
    $lines = @(& dotnet $assembly.FullName --list-tests json 2>&1 | ForEach-Object { "$_" })
    $exit = $LASTEXITCODE
    if ($exit -ne 0) { throw "Test discovery for $Project failed with exit code $exit." }
    # The JSON document is the block delimited by a line holding only '{' and the last line holding only '}'.
    $start = [Array]::FindIndex($lines, [Predicate[string]] { param($l) $l.Trim() -ceq '{' })
    $end = [Array]::FindLastIndex($lines, [Predicate[string]] { param($l) $l.Trim() -ceq '}' })
    if ($start -lt 0 -or $end -lt $start) { throw "Test discovery for $Project produced no JSON listing." }
    $document = ($lines[$start..$end] -join "`n") | ConvertFrom-Json
    $tests = @($document.tests | ForEach-Object {
        [pscustomobject]@{ Namespace = [string] $_.type.namespace; ClassName = [string] $_.type.typeName; MethodName = [string] $_.type.methodName }
    })
    if ($tests.Count -eq 0) { throw "Test discovery for $Project found no tests." }
    $tests
}

function Resolve-WorkbenchTreeNodeFilter {
    <#
    Resolves a class (and optional method) selector against runner discovery into an exact tree-node filter.
    A short class name must identify exactly one class in the project; an ambiguous short name is refused even when a
    method is given, and the error lists the namespace-qualified choices. A namespace-qualified class selects exactly that class.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Project,
        [Parameter(Mandatory)][string] $Class,
        [string] $Method,
        [string[]] $GlobalArguments = @(),
        [switch] $NoBuild
    )
    $syntax = Get-WorkbenchTreeNodeFilter -Class $Class -Method $Method
    $tests = Get-WorkbenchDiscoveredTests -Root $Root -Project $Project -GlobalArguments $GlobalArguments -NoBuild:$NoBuild
    $segments = @($Class.Split('.'))
    $typeName = $segments[-1]
    if ($segments.Count -eq 1) {
        $classes = @($tests | Where-Object { $_.ClassName -ceq $typeName } | Sort-Object Namespace, ClassName -Unique)
        if ($classes.Count -eq 0) { throw "No class named '$Class' exists in $Project." }
        if ($classes.Count -gt 1) {
            $choices = ($classes | ForEach-Object { "$($_.Namespace).$($_.ClassName)" }) -join ', '
            throw "Class name '$Class' is ambiguous in ${Project}: $choices. Select one with its namespace-qualified name, for example -Class $($classes[0].Namespace).$Class."
        }
        $namespace = $classes[0].Namespace
    }
    else {
        $namespace = ($segments[0..($segments.Count - 2)]) -join '.'
        $classes = @($tests | Where-Object { $_.Namespace -ceq $namespace -and $_.ClassName -ceq $typeName } | Sort-Object Namespace, ClassName -Unique)
        if ($classes.Count -eq 0) { throw "No class '$namespace.$typeName' exists in $Project." }
    }
    if (-not [string]::IsNullOrEmpty($Method)) {
        if (@($tests | Where-Object { $_.Namespace -ceq $namespace -and $_.ClassName -ceq $typeName -and $_.MethodName -ceq $Method }).Count -eq 0) {
            throw "No test method '$Method' exists in class '$namespace.$typeName' of $Project."
        }
    }
    $leaf = if ([string]::IsNullOrEmpty($Method)) { '*' } else { $Method }
    "/*/$namespace/$typeName/$leaf"
}

function Invoke-WorkbenchTestProject {
    <#
    Runs one registered test project with a fresh build (development) or against the existing release build
    (-NoBuild). Fails on a nonzero runner exit, on zero executed tests, and on a selection that matches nothing.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Project,
        [string] $Class,
        [string] $Method,
        [switch] $NoBuild,
        [string[]] $GlobalArguments = @()
    )
    $filter = if (-not [string]::IsNullOrEmpty($Class)) {
        Resolve-WorkbenchTreeNodeFilter -Root $Root -Project $Project -Class $Class -Method $Method -GlobalArguments $GlobalArguments -NoBuild:$NoBuild
    }
    else { Get-WorkbenchTreeNodeFilter -Class $Class -Method $Method }
    $arguments = @('test', (Join-Path $Root $Project), '-c', 'Release')
    if ($NoBuild) { $arguments += '--no-build' }
    $arguments += @($GlobalArguments)
    if ($filter) { $arguments += @('--treenode-filter', $filter) }
    $scope = if ($filter) { "selection $filter" } else { 'complete project' }
    Write-Output "Starting $Project ($scope)"
    # Stream runner output as it is produced; the captured copy is only for the summary checks below.
    $captured = [Collections.Generic.List[string]]::new()
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & dotnet @arguments 2>&1 | ForEach-Object { $line = "$_"; $captured.Add($line); Write-Output $line }
    $exit = $LASTEXITCODE
    $timer.Stop()
    Write-Output ("Finished $Project ($scope) in {0:N1}s with exit code {1}" -f $timer.Elapsed.TotalSeconds, $exit)
    $lines = $captured
    # Runner exit 8 means the selection matched no tests; report that instead of a generic failure.
    if ($exit -eq 8) { throw "No tests matched '$(if ($filter) { $filter } else { 'complete project' })' in $Project; the selection is not evidence." }
    if ($exit -ne 0) { throw "Tests for $Project failed with exit code $exit." }
    $text = $lines -join "`n"
    $totals = [regex]::Matches($text, '(?m)^\s*total:\s*(\d+)\s*$')
    if ($totals.Count -eq 0) { throw "Tests for $Project reported no execution summary; the result is not evidence." }
    $executed = [int] $totals[$totals.Count - 1].Groups[1].Value
    if ($executed -eq 0) { throw "No tests were executed in $Project for selection '$(if ($filter) { $filter } else { 'complete project' })'." }
}

function Get-WorkbenchToolSelection {
    <# Resolves the registered test projects for a tool key (or the shared AgentSkills suite) and the optional project alias. #>
    [CmdletBinding()]
    param([Parameter(Mandatory)] $Registry, [Parameter(Mandatory)][string] $Key, [string] $Project, [string] $Class, [string] $Method)
    if ($Key -ceq 'agentskills') {
        $entry = $null
        $tests = @($Registry.SharedTestProjects)
    }
    else {
        $entry = @($Registry.Tools | Where-Object { $_.Key -ceq $Key })
        if ($entry.Count -ne 1) { throw "Unknown validation key '$Key'." }
        $entry = $entry[0]
        $tests = @($entry.TestProjects)
    }
    $known = (@($tests | ForEach-Object { Get-WorkbenchTestProjectAlias $_ })) -join ', '
    if (-not [string]::IsNullOrEmpty($Project)) {
        $matches = @($tests | Where-Object { (Get-WorkbenchTestProjectAlias $_) -ieq $Project })
        if ($matches.Count -ne 1) { throw "Unknown project '$Project' for '$Key'. Known projects: $known." }
        $selected = $matches
    }
    else {
        if (($Class -or $Method) -and $tests.Count -gt 1) {
            throw "-Class and -Method require -Project when '$Key' has several test projects. Known projects: $known."
        }
        $selected = $tests
    }
    [pscustomobject]@{ Build = if ($entry) { $entry.Project } else { $null }; TestProjects = @($selected) }
}

function Invoke-WorkbenchToolValidation {
    <# Development validation for one tool or the shared suite: build the tool CLI, then run the selected test projects. #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Root,
        [Parameter(Mandatory)][string] $Key,
        [string] $Project,
        [string] $Class,
        [string] $Method
    )
    Get-WorkbenchTreeNodeFilter -Class $Class -Method $Method | Out-Null
    $registry = Get-RegistryDefinition -Root $Root
    $selection = Get-WorkbenchToolSelection -Registry $registry -Key $Key -Project $Project -Class $Class -Method $Method
    if ($selection.Build) {
        Write-Output "Building $($selection.Build)"
        $output = @(& dotnet build (Join-Path $Root $selection.Build) -c Release 2>&1)
        $exit = $LASTEXITCODE
        if ($exit -ne 0) { $output | ForEach-Object { Write-Output "$_" }; throw "$Key build failed with exit code $exit." }
    }
    foreach ($testProject in $selection.TestProjects) {
        Invoke-WorkbenchTestProject -Root $Root -Project $testProject -Class $Class -Method $Method
    }
}

function Write-WorkbenchValidationHelp {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $Key, [Parameter(Mandatory)][string] $Script)
    $registry = Get-RegistryDefinition -Root $Root
    $selection = Get-WorkbenchToolSelection -Registry $registry -Key $Key
    $aliases = @($selection.TestProjects | ForEach-Object { Get-WorkbenchTestProjectAlias $_ })
    Write-Output "Usage: .\$Script [-Project <alias>] [-Class <name>] [-Method <name>]"
    Write-Output ''
    Write-Output 'With no selection, builds the tool and runs every registered test project for it.'
    Write-Output ('Projects: ' + ($aliases -join ', ') + $(if ($aliases.Count -gt 1) { ' (-Class and -Method require -Project)' } else { ' (implicit)' }))
    Write-Output '-Class     exact class name, or a namespace-qualified class name (no wildcards). A short name must be unique in the project; if two classes share it, use the namespace-qualified name the error lists.'
    Write-Output '-Method    exact method name; requires -Class and selects all of its cases'
    Write-Output 'Exit status is nonzero for build failure, test failure, invalid or ambiguous selection, or a selection that runs zero tests.'
    Write-Output ''
    Write-Output 'Examples:'
    Write-Output "  .\$Script"
    if ($aliases.Count -gt 1) {
        Write-Output "  .\$Script -Project $($aliases[0]) -Class <ClassName>"
        Write-Output "  .\$Script -Project $($aliases[0]) -Class <ClassName> -Method <MethodName>"
    }
    else {
        Write-Output "  .\$Script -Class <ClassName>"
        Write-Output "  .\$Script -Class <ClassName> -Method <MethodName>"
    }
}

Export-ModuleMember -Function Get-WorkbenchTestProjectAlias, Get-WorkbenchTreeNodeFilter, Invoke-WorkbenchTestProject, Invoke-WorkbenchToolValidation, Write-WorkbenchValidationHelp
