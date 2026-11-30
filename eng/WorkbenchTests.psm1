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
    $filter = Get-WorkbenchTreeNodeFilter -Class $Class -Method $Method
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
    Write-Output '-Class     exact class name, or a namespace-qualified class name (no wildcards)'
    Write-Output '-Method    exact method name; requires -Class and selects all of its cases'
    Write-Output 'Exit status is nonzero for build failure, test failure, invalid selection, or a selection that runs zero tests.'
    Write-Output ''
    Write-Output 'Examples:'
    Write-Output "  .\$Script"
    if ($aliases.Count -gt 1) { Write-Output "  .\$Script -Project $($aliases[0]) -Class <ClassName>" }
    else { Write-Output "  .\$Script -Class <ClassName>" }
    Write-Output "  .\$Script -Class <ClassName> -Method <MethodName>"
}

Export-ModuleMember -Function Get-WorkbenchTestProjectAlias, Get-WorkbenchTreeNodeFilter, Invoke-WorkbenchTestProject, Invoke-WorkbenchToolValidation, Write-WorkbenchValidationHelp
