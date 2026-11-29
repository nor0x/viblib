# Runs the ingest pipeline on this machine against the live site, like the GitHub "Ingest" workflow:
#   pull the live database -> run the pipeline -> upload new images/covers and swap the database in.
#
# Usage: ./scripts/ingest-live.ps1 [pipeline options]
#   ./scripts/ingest-live.ps1                                   # same as the daily run (last 30 days)
#   ./scripts/ingest-live.ps1 --after 2025-01-01 --min-comments 50 --time-limit 240
#
# Settings come from the environment or a .env file in the repo root (see .env.example).
# A shared lock on the server keeps this and the GitHub workflow from overwriting each other.
$ErrorActionPreference = 'Stop'
$pipelineArgs = $args
Set-Location (Join-Path $PSScriptRoot '..')

if (Test-Path .env) {
    foreach ($line in Get-Content .env) {
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$') {
            [Environment]::SetEnvironmentVariable($Matches[1], $Matches[2].Trim('"', "'"))
        }
    }
}
if (-not $env:MONSTERASP_HOST) { throw 'Set MONSTERASP_HOST, MONSTERASP_USERNAME and MONSTERASP_PASSWORD (see .env.example)' }
if (-not $env:VIBESHELF_LOCK_OWNER) { $env:VIBESHELF_LOCK_OWNER = "local:$([Environment]::MachineName)" }
$data = if ($env:VIBESHELF_LIVE_DATA) { $env:VIBESHELF_LIVE_DATA } else { 'data-live' }

function Invoke-Ingest {
    dotnet run -c Release --no-build --project backend/src/VibeShelf.Ingest -- @args
    if ($LASTEXITCODE -ne 0) { throw "ingest $($args[0]) failed with exit code $LASTEXITCODE" }
}

dotnet build backend/src/VibeShelf.Ingest -c Release -v q -nologo
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

# Exit code 3: another run holds the lock (or published in between); nothing was changed.
Invoke-Ingest pull --data $data
$pushed = $false
try {
    Invoke-Ingest run --data $data @pipelineArgs
    Invoke-Ingest push --data $data
    $pushed = $true
    Write-Host 'Done: the live site has the new data.'
}
finally {
    # Give the lock back if anything failed or was interrupted (Ctrl+C included).
    if (-not $pushed) { dotnet run -c Release --no-build --project backend/src/VibeShelf.Ingest -- unlock --data $data }
}
