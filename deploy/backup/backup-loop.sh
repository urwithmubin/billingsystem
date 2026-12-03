#!/bin/sh
# Runs backup.sh every BACKUP_INTERVAL_HOURS (default 24), first at BACKUP_AT (UTC hour, default 20 = 01:30 IST).
set -u
INTERVAL_HOURS="${BACKUP_INTERVAL_HOURS:-24}"
AT="${BACKUP_AT:-20}"
now=$(date -u +%s)
first=$(date -u -d "@$now" +%Y-%m-%d 2>/dev/null || date -u +%Y-%m-%d)
target=$(date -u -d "$first $AT:00:00" +%s 2>/dev/null || echo "$now")
[ "$target" -le "$now" ] && target=$((target + 86400))
echo "[backup] first run at $(date -u -d "@$target" +%FT%TZ 2>/dev/null || echo soon), then every $INTERVAL_HOURS h"
sleep $((target - now))
while true; do
  /scripts/backup.sh || echo "[backup] FAILED at $(date -u +%FT%TZ)" >&2
  sleep $((INTERVAL_HOURS * 3600))
done
