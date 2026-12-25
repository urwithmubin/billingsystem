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

# A slow server can take minutes to start the API and apply migrations.
WAIT_SECONDS="${API_WAIT_SECONDS:-600}"
echo "[update] waiting for the API to be ready (up to $((WAIT_SECONDS / 60)) min)"
deadline=$(($(date +%s) + WAIT_SECONDS))
until $DC exec -T api curl -fsS -m 15 -o /dev/null http://localhost:8080/health/ready 2>/dev/null; do
  if [ "$(date +%s)" -ge "$deadline" ]; then
    $DC ps -a
    echo "[update] the API is not ready after $WAIT_SECONDS s. Its last log lines:" >&2
    $DC logs --tail 40 api >&2
    exit 1
  fi
  sleep 5
done
$DC ps
echo "[update] done, the API is ready"
