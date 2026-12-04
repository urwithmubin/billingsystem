#!/bin/sh
# Restores a backup made by backup.sh. Replaces the database contents and, if given, the attachment files.
# Stop the API first so nothing writes while restoring, and start it again afterwards.
#
#   restore.sh --yes /backups/billing-20261203T020000Z.dump [/backups/files-20261203T020000Z.tar.gz]
#
# Environment: as backup.sh (superuser connection); APP_ROLE (default billing) owns the recreated database.
set -eu

if [ "${1:-}" != "--yes" ] || [ -z "${2:-}" ]; then
  echo "usage: restore.sh --yes <database.dump> [files.tar.gz]" >&2
  echo "This overwrites the database${3:+ and the files}. Pass --yes to confirm." >&2
  exit 2
fi
DUMP="$2"
FILES="${3:-}"
DB="${PGDATABASE:-billing}"
APP_ROLE="${APP_ROLE:-billing}"
FILES_DIR="${FILES_DIR:-/data/files}"

BASE="$(basename "$DUMP" .dump)"
SUMS="$(dirname "$DUMP")/backup-${BASE##*-}.sha256"
if [ -f "$SUMS" ]; then
  echo "[restore] verifying checksums"
  ( cd "$(dirname "$DUMP")" && sha256sum -c "$(basename "$SUMS")" )
fi

echo "[restore] recreating database $DB"
psql --dbname=postgres -v ON_ERROR_STOP=1 -v db="$DB" -v owner="$APP_ROLE" <<'SQL'
SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = :'db' AND pid <> pg_backend_pid();
DROP DATABASE IF EXISTS :"db";
CREATE DATABASE :"db" OWNER :"owner";
SQL
# As the superuser: tenant tables force row-level security, which would reject the app role's COPY.
# The dump keeps ownership, so the restored objects belong to the app role again.
pg_restore --dbname="$DB" --exit-on-error "$DUMP"

if [ -n "$FILES" ]; then
  echo "[restore] restoring files into $FILES_DIR"
  mkdir -p "$FILES_DIR"
  find "$FILES_DIR" -mindepth 1 -delete
  tar -xzf "$FILES" -C "$FILES_DIR"
fi
echo "[restore] done. Start the API; it applies any newer migrations on startup."
