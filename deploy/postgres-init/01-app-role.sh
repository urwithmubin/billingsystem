#!/bin/sh
# Creates the application role and database. The role is not a superuser, so row-level security applies to it.
set -e
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" -v pw="$APP_DB_PASSWORD" <<'SQL'
CREATE ROLE billing LOGIN PASSWORD :'pw' CREATEDB;
CREATE DATABASE billing OWNER billing;
SQL
