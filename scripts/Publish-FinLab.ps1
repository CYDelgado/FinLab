# Build a portable, framework-dependent FinLab folder. Run with PowerShell 7 or Windows PowerShell.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$destinationPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $destinationPath) { throw 'Choose a new destination folder. Existing files are never overwritten.' }
if ($destinationPath.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Choose a destination outside the repository.' }
function Invoke-Checked([scriptblock]$Command) { & $Command; if ($LASTEXITCODE -ne 0) { throw "Build command failed ($LASTEXITCODE)." } }
$stage = $destinationPath + '.incomplete-' + [guid]::NewGuid().ToString('N')
try {
    Push-Location $root
    try {
        Invoke-Checked { dotnet restore FinLab.sln --locked-mode }
        Push-Location 'src/finlab-web'
        try { Invoke-Checked { npm ci }; Invoke-Checked { npm run build } } finally { Pop-Location }
        Invoke-Checked { dotnet publish src/FinLab.Api/FinLab.Api.csproj -c Release --no-restore -o $stage }
    } finally { Pop-Location }
    if (!(Test-Path (Join-Path $stage 'wwwroot/index.html'))) { throw 'Published application is missing the frontend bundle.' }
    Copy-Item (Join-Path $root 'scripts/Start-FinLab.ps1') $stage
    Copy-Item (Join-Path $root 'LICENSE') $stage
    Copy-Item (Join-Path $root 'docs/BACKUP_RESTORE.md') $stage
    [IO.Directory]::Move($stage, $destinationPath)
    Write-Host 'FinLab package built. Start with Start-FinLab.ps1 and choose your private data directory.'
} finally { if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force } }
