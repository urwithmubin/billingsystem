#!/bin/sh
# Update a production server after new code is in place. Run from anywhere:  sh deploy/update.sh
# Takes a backup first (if the stack is running), then rebuilds and restarts with the production overrides.
# Keeps .env, .env.production, the database and uploaded files: they live outside the code or in Docker volumes.
set -eu
cd "$(dirname "$0")"
DC="docker compose -f docker-compose.yml -f docker-compose.prod.yml"
if $DC ps --status running --services 2>/dev/null | grep -qx backup; then
  echo "[update] backing up before the update"
  $DC exec -T backup sh /scripts/backup.sh
else
  echo "[update] stack not running, skipping the pre-update backup"
fi
echo "[update] building and restarting"
$DC up -d --build
$DC ps
