$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
Set-Location $root
dotnet build .\src\DotNetAiWorkbench.AgentTrace.Cli\DotNetAiWorkbench.AgentTrace.Cli.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "AgentTrace build failed ($LASTEXITCODE)." }
dotnet test .\tests\DotNetAiWorkbench.AgentTrace.Tests\DotNetAiWorkbench.AgentTrace.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "AgentTrace tests failed ($LASTEXITCODE)." }
# Ordinary development feedback only: packaging and installed qualification belong to eng/release.ps1.
