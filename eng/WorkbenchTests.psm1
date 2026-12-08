# Shared test execution for the authoritative validation entrypoints and release preparation.
# Agents select tests through eng/<tool>/validate.ps1 -Project/-Class/-Method. Runner-specific arguments
# (Microsoft.Testing.Platform tree-node filters) are constructed only here.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Import-Module (Join-Path $PSScriptRoot 'release/ReleaseCommon.psm1')

$script:ClassSelectorPattern = '^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$'
$script:IdentifierPattern = '^[A-Za-z_][A-Za-z0-9_]*$'
# Routine ownership categories (native [Category] values on Hygiene test classes). Stress remains explicit-only and is
# selected by class/method, never by category.
$script:RoutineCategories = @('Unit', 'Interop', 'Gate')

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
    param([string] $Class, [string] $Method, [string] $Category)
    if (-not [string]::IsNullOrEmpty($Category)) {
        if (-not [string]::IsNullOrEmpty($Class) -or -not [string]::IsNullOrEmpty($Method)) {
            throw '-Category is mutually exclusive with -Class and -Method.'
        }
        if ($script:RoutineCategories -cnotcontains $Category) {
            throw "Category '$Category' is not a routine category. Choose one of: $($script:RoutineCategories -join ', ')."
        }
        return "/*/*/*/*[Category=$Category]"
    }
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

function Get-WorkbenchTestAssemblyPath {
    <#
    Returns the test assembly the SDK built for this project's evaluated configuration (MSBuild TargetPath). Does not
    build; the caller has built the same project with the same global arguments.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $ProjectPath, [string[]] $GlobalArguments = @())
    $arguments = @('msbuild', $ProjectPath, '-nologo', '-getProperty:TargetPath', '-p:Configuration=Release') + @($GlobalArguments)
    $output = @(& dotnet @arguments 2>&1 | ForEach-Object { "$_" })
    if ($LASTEXITCODE -ne 0) { throw "Could not evaluate TargetPath for $ProjectPath (exit code $LASTEXITCODE)." }
    $path = ($output | Where-Object { $_.Trim() -ne '' } | Select-Object -Last 1).Trim()
    if (-not $path -or -not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "The evaluated TargetPath '$path' for $ProjectPath is not a built assembly; build the project before discovery."
    }
    $path
}

function Get-WorkbenchDiscoveredTests {
    <#
    Asks the pinned runner which tests a built test project contains (dotnet test --list-tests json). Nothing is executed.
    Returns namespace, class and method identity from the runner's own discovery; no source scanning or custom catalog.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $Project, [string[]] $GlobalArguments = @())
    # Discovery reads the test assembly that the caller has already built. The assembly path is the project's evaluated
    # TargetPath for the same configuration and properties, not the newest matching file on disk.
    $projectPath = Join-Path $Root $Project
    $assemblyPath = Get-WorkbenchTestAssemblyPath -ProjectPath $projectPath -GlobalArguments $GlobalArguments
    $lines = @(& dotnet $assemblyPath --list-tests json 2>&1 | ForEach-Object { "$_" })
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
        [string[]] $GlobalArguments = @()
    )
    $syntax = Get-WorkbenchTreeNodeFilter -Class $Class -Method $Method
    $tests = Get-WorkbenchDiscoveredTests -Root $Root -Project $Project -GlobalArguments $GlobalArguments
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
        [string] $Category,
        [switch] $NoBuild,
        [switch] $AllowNoMatch,
        [string[]] $GlobalArguments = @()
    )
    # One build per invocation: discovery and execution both use this build (--no-build), never a second compile.
    $projectPath = Join-Path $Root $Project
    if (-not $NoBuild) {
        $buildOutput = @(& dotnet build $projectPath -c Release @GlobalArguments 2>&1 | ForEach-Object { "$_" })
        if ($LASTEXITCODE -ne 0) { $buildOutput | ForEach-Object { Write-Host $_ }; throw "Build of $Project failed with exit code $LASTEXITCODE; tests are not evidence." }
    }
    $filter = if (-not [string]::IsNullOrEmpty($Class)) {
        Resolve-WorkbenchTreeNodeFilter -Root $Root -Project $Project -Class $Class -Method $Method -GlobalArguments $GlobalArguments
    }
    else { Get-WorkbenchTreeNodeFilter -Class $Class -Method $Method -Category $Category }
    $arguments = @('test', $projectPath, '-c', 'Release', '--no-build')
    $arguments += @($GlobalArguments)
    if ($filter) { $arguments += @('--treenode-filter', $filter) }
    $scope = if ($filter) { "selection $filter" } else { 'complete project' }
    Write-Host "Starting $Project ($scope)"
    # Stream runner output as it is produced; the captured copy is only for the summary checks below.
    $captured = [Collections.Generic.List[string]]::new()
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & dotnet @arguments 2>&1 | ForEach-Object { $line = "$_"; $captured.Add($line); Write-Host $line }
    $exit = $LASTEXITCODE
    $timer.Stop()
    Write-Host ("Finished $Project ($scope) in {0:N1}s with exit code {1}" -f $timer.Elapsed.TotalSeconds, $exit)
    $lines = $captured
    # Runner exit 8 means the selection matched no tests. A category may legitimately be absent from one project; the
    # caller decides whether the overall selection is empty. Any other selection reports that as failure.
    if ($exit -eq 8) {
        if ($AllowNoMatch) { return [pscustomobject]@{ Project = $Project; Scope = $scope; Executed = 0 } }
        throw "No tests matched '$(if ($filter) { $filter } else { 'complete project' })' in $Project; the selection is not evidence."
    }
    if ($exit -ne 0) { throw "Tests for $Project failed with exit code $exit." }
    $text = $lines -join "`n"
    $totals = [regex]::Matches($text, '(?m)^\s*total:\s*(\d+)\s*$')
    if ($totals.Count -eq 0) { throw "Tests for $Project reported no execution summary; the result is not evidence." }
    $executed = [int] $totals[$totals.Count - 1].Groups[1].Value
    if ($executed -eq 0 -and -not $AllowNoMatch) { throw "No tests were executed in $Project for selection '$(if ($filter) { $filter } else { 'complete project' })'." }
    [pscustomobject]@{ Project = $Project; Scope = $scope; Executed = $executed }
}

function Get-WorkbenchToolSelection {
    <#
    Resolves the test projects for a tool key (or the shared AgentSkills suite) and the optional project alias. A -Definition
    is an explicit tool outside the active release registry (dormant Hygiene development); it replaces the registry lookup.
    #>
    [CmdletBinding()]
    param([AllowNull()] $Registry, [Parameter(Mandatory)][string] $Key, [string] $Project, [string] $Class, [string] $Method, [AllowNull()] $Definition = $null)
    if ($null -ne $Definition) {
        if ($Definition.Key -cne $Key) { throw "Explicit definition key '$($Definition.Key)' does not match '$Key'." }
        $entry = $Definition
        $tests = @($Definition.TestProjects)
    }
    elseif ($Key -ceq 'agentskills') {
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
        [string] $Method,
        [string] $Category,
        [AllowNull()] $Definition = $null
    )
    Get-WorkbenchTreeNodeFilter -Class $Class -Method $Method -Category $Category | Out-Null
    $registry = if ($null -eq $Definition) { Get-RegistryDefinition -Root $Root } else { $null }
    $selection = Get-WorkbenchToolSelection -Registry $registry -Key $Key -Project $Project -Class $Class -Method $Method -Definition $Definition
    if ($selection.Build) {
        Write-Output "Building $($selection.Build)"
        $output = @(& dotnet build (Join-Path $Root $selection.Build) -c Release 2>&1)
        $exit = $LASTEXITCODE
        if ($exit -ne 0) { $output | ForEach-Object { Write-Output "$_" }; throw "$Key build failed with exit code $exit." }
    }
    # A category spans the selected projects: a project without that category is not a failure, but the selection as a
    # whole must run at least one test. An explicitly named project must itself run tests.
    $allowNoMatch = (-not [string]::IsNullOrEmpty($Category)) -and [string]::IsNullOrEmpty($Project)
    $results = @(foreach ($testProject in $selection.TestProjects) {
        Invoke-WorkbenchTestProject -Root $Root -Project $testProject -Class $Class -Method $Method -Category $Category -AllowNoMatch:$allowNoMatch
    })
    if (-not [string]::IsNullOrEmpty($Category)) {
        $executed = ($results | Measure-Object -Property Executed -Sum).Sum
        if ($executed -eq 0) { throw "No $Category tests ran in $Key; the selection is not evidence." }
    }
}

function Write-WorkbenchValidationHelp {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string] $Key, [Parameter(Mandatory)][string] $Script, [AllowNull()] $Definition = $null)
    $registry = if ($null -eq $Definition) { Get-RegistryDefinition -Root $Root } else { $null }
    $selection = Get-WorkbenchToolSelection -Registry $registry -Key $Key -Definition $Definition
    $aliases = @($selection.TestProjects | ForEach-Object { Get-WorkbenchTestProjectAlias $_ })
    Write-Output "Usage: .\$Script [-Project <alias>] [-Class <name>] [-Method <name>]"
    Write-Output ''
    Write-Output 'With no selection, builds the tool and runs every registered test project for it.'
    Write-Output ('Projects: ' + ($aliases -join ', ') + $(if ($aliases.Count -gt 1) { ' (-Class and -Method require -Project)' } else { ' (implicit)' }))
    Write-Output '-Class     exact class name, or a namespace-qualified class name (no wildcards). A short name must be unique in the project; if two classes share it, use the namespace-qualified name the error lists.'
    Write-Output '-Method    exact method name; requires -Class and selects all of its cases'
    if ($Key -ceq 'hygiene') {
        Write-Output '-Category  Unit, Interop or Gate: runs every routine test of that ownership category (across the selected projects). Mutually exclusive with -Class and -Method. Explicit Stress tests are never selected by a category.'
    }
    Write-Output 'Exit status is nonzero for build failure, test failure, invalid or ambiguous selection, or a selection that runs zero tests.'
    Write-Output ''
    Write-Output 'Examples:'
    Write-Output "  .\$Script"
    if ($Key -ceq 'hygiene') { Write-Output "  .\$Script -Category Unit" }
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
