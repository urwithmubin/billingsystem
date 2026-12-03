#!/bin/sh
# One backup: a PostgreSQL custom-format dump plus a tarball of the attachment files, with SHA-256 checksums.
# Runs as the PostgreSQL superuser: tenant tables force row-level security, so the app role would dump no rows.
#
# Environment: PGHOST, PGPORT, PGUSER, PGPASSWORD, PGDATABASE (standard libpq variables),
#   BACKUP_DIR (default /backups), FILES_DIR (default /data/files; skipped if missing), BACKUP_KEEP_DAYS (default 14).
set -eu

BACKUP_DIR="${BACKUP_DIR:-/backups}"
FILES_DIR="${FILES_DIR:-/data/files}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-14}"
DB="${PGDATABASE:-billing}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
DUMP="$BACKUP_DIR/$DB-$STAMP.dump"
FILES="$BACKUP_DIR/files-$STAMP.tar.gz"

mkdir -p "$BACKUP_DIR"
echo "[backup] $(date -u +%FT%TZ) dumping database $DB"
pg_dump --format=custom --compress=6 --dbname="$DB" --file="$DUMP.partial"
# A dump that pg_restore cannot list is not a backup.
pg_restore --list "$DUMP.partial" > /dev/null
mv "$DUMP.partial" "$DUMP"

if [ -d "$FILES_DIR" ]; then
  echo "[backup] archiving files from $FILES_DIR"
  tar -czf "$FILES.partial" -C "$FILES_DIR" .
  mv "$FILES.partial" "$FILES"
fi

( cd "$BACKUP_DIR" && sha256sum "$(basename "$DUMP")" $( [ -f "$FILES" ] && basename "$FILES" ) > "backup-$STAMP.sha256" )

echo "[backup] pruning backups older than $KEEP_DAYS days"
find "$BACKUP_DIR" -maxdepth 1 -type f \( -name '*.dump' -o -name 'files-*.tar.gz' -o -name 'backup-*.sha256' \) -mtime +"$KEEP_DAYS" -print -delete

echo "[backup] done: $(du -h "$DUMP" | cut -f1) database$( [ -f "$FILES" ] && echo ", $(du -h "$FILES" | cut -f1) files")"
