#!/usr/bin/env bash
# Runs the ingest pipeline on this machine against the live site, like the GitHub "Ingest" workflow:
#   pull the live database -> run the pipeline -> upload new images/covers and swap the database in.
#
# Usage: scripts/ingest-live.sh [pipeline options]
#   scripts/ingest-live.sh                                   # same as the daily run (last 30 days)
#   scripts/ingest-live.sh --after 2025-01-01 --min-comments 50 --time-limit 240
#
# Settings come from the environment or a .env file in the repo root (see .env.example).
# A shared lock on the server keeps this and the GitHub workflow from overwriting each other.
set -euo pipefail
cd "$(dirname "$0")/.."

if [ -f .env ]; then
  set -a
  # shellcheck disable=SC1091
  . ./.env
  set +a
fi
: "${MONSTERASP_HOST:?Set MONSTERASP_HOST, MONSTERASP_USERNAME and MONSTERASP_PASSWORD (see .env.example)}"
export VIBESHELF_LOCK_OWNER="${VIBESHELF_LOCK_OWNER:-local:$(hostname)}"
data="${VIBESHELF_LIVE_DATA:-data-live}"

ingest() { dotnet run -c Release --no-build --project backend/src/VibeShelf.Ingest -- "$@"; }

dotnet build backend/src/VibeShelf.Ingest -c Release -v q -nologo

# Exit code 3: another run holds the lock (or published in between); nothing was changed.
ingest pull --data "$data"
# From here on we hold the lock; give it back however the script ends, unless the push released it.
pushed=0
trap '[ "$pushed" = 1 ] || ingest unlock --data "$data"' EXIT
ingest run --data "$data" "$@"
ingest push --data "$data"
pushed=1
echo "Done: the live site has the new data."
