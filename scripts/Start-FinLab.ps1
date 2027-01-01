# Start a published FinLab folder; requires the .NET 10 ASP.NET Core runtime.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$DataDirectory)
$ErrorActionPreference = 'Stop'
$env:FINLAB_DATA_DIRECTORY = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataDirectory)
Push-Location $PSScriptRoot
try {
    if (!(Test-Path 'FinLab.Api.dll')) { throw 'Run this script from the published FinLab folder.' }
    Write-Host 'FinLab will listen on http://localhost:5074. Stop with Ctrl+C.'
    dotnet FinLab.Api.dll
    if ($LASTEXITCODE -ne 0) { throw 'FinLab exited with an error.' }
} finally { Pop-Location }
