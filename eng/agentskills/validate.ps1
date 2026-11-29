$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
Set-Location $root
# The AgentSkills suite builds and runs the three workbench CLIs it references (ReferenceOutputAssembly=false).
dotnet test .\tests\DotNetAiWorkbench.AgentSkills.Tests\DotNetAiWorkbench.AgentSkills.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "AgentSkills tests failed ($LASTEXITCODE)." }
# Ordinary development feedback only: packaging and installed qualification belong to eng/release.ps1.
