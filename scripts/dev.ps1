# Runs the API (http://localhost:5087) and the frontend dev server (http://localhost:5173) together.
# Ctrl+C stops both.
#
# Usage: ./scripts/dev.ps1 [-Data <dir>]
#   ./scripts/dev.ps1                  # uses ./data (what a plain local ingest fills)
#   ./scripts/dev.ps1 -Data data-live  # browse the copy that scripts/ingest-live.ps1 pulled
param(
    [string]$Data
)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

if ($Data) { $env:VIBESHELF_DATA = (Resolve-Path $Data).Path }
$dataDir = if ($env:VIBESHELF_DATA) { $env:VIBESHELF_DATA } else { Join-Path (Get-Location) 'data' }
if (-not (Test-Path (Join-Path $dataDir 'vibeshelf.db'))) {
    Write-Warning "No database in $dataDir yet; the API will create an empty one. Fill it with:"
    Write-Warning '  dotnet run --project backend/src/VibeShelf.Ingest -- run --after 2026-11-01 --max-posts 50'
}

if (-not (Test-Path frontend/node_modules)) {
    npm --prefix frontend install
    if ($LASTEXITCODE -ne 0) { throw 'npm install failed' }
}

dotnet build backend/src/VibeShelf.Api -v q -nologo
if ($LASTEXITCODE -ne 0) { throw 'API build failed' }

$api = Start-Process dotnet -PassThru -NoNewWindow -ArgumentList @(
    'run', '--no-build', '--project', 'backend/src/VibeShelf.Api', '--launch-profile', 'http')
try {
    Write-Host 'Waiting for the API on http://localhost:5087 ...'
    $deadline = (Get-Date).AddSeconds(60)
    while (-not (Test-Connection localhost -TcpPort 5087 -Quiet)) {
        if ($api.HasExited) { throw "API exited with code $($api.ExitCode)" }
        if ((Get-Date) -gt $deadline) { throw 'API did not start within 60 s' }
        Start-Sleep -Milliseconds 500
    }
    Write-Host 'API is up. Frontend: http://localhost:5173'
    npm --prefix frontend run dev
}
finally {
    # dotnet run starts the API as a child process, so stop the whole tree.
    if (-not $api.HasExited) { $api.Kill($true) }
}
