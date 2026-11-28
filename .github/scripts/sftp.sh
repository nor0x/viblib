#!/usr/bin/env bash
# Runs lftp commands against the MonsterASP site over SFTP.
# Usage: bash .github/scripts/sftp.sh 'put local -o /wwwroot/remote'
# Needs MONSTERASP_HOST, MONSTERASP_USERNAME and LFTP_PASSWORD in the environment.
set -euo pipefail

lftp --norc -c "
  set cmd:fail-exit true
  set sftp:auto-confirm true
  set net:max-retries 3
  set net:reconnect-interval-base 5
  open --user \"$MONSTERASP_USERNAME\" --env-password --port 22 \"sftp://$MONSTERASP_HOST\"
  $1
  bye
"
