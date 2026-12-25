# Operations

How to deploy, watch, back up and restore the platform. The architecture is in [architecture.md](architecture.md).

## What runs

| Piece | Image / build | Notes |
| --- | --- | --- |
| PostgreSQL 16+ | `postgres:17-alpine` in compose | One database (`billing`). The app connects as the `billing` role, which is not a superuser, so row-level security applies. |
| API | `api/Dockerfile` (ASP.NET Core 10) | Stateless apart from attachment files under `Storage:Path`. Applies migrations on startup when `Database:MigrateOnStartup` is true. Runs the background jobs. |
| Web | `web/Dockerfile` (static build behind nginx) | Talks to the API under `/api`. |
| Backup | `postgres:17-alpine` running `deploy/backup/backup-loop.sh` | Nightly dump and file archive. |

`deploy/docker-compose.yml` wires these up for a single server. For anything larger, keep the same pieces and replace
compose with your orchestrator; nothing in the API depends on compose.

## Deploying

For a single server with HTTPS, follow the step-by-step [deployment guide](deployment.md), which uses
`deploy/docker-compose.prod.yml`. The steps below are the general outline.

1. Copy `.env.example` to `.env` and set real values. Never commit `.env`.
2. From `deploy/`: `docker compose --env-file ../.env up -d --build`.
3. Put a TLS-terminating reverse proxy (nginx, Caddy, a cloud load balancer) in front of the web and API ports. Do not
   expose PostgreSQL (5432) outside the host in production; remove that port mapping.
4. Check `GET /health/ready` (see below), then sign in as the platform admin and create the first tenant.

### Settings

Settings are ASP.NET configuration keys; in containers write `:` as `__` (for example `Jwt__SigningKey`).

| Key | Required | What it does |
| --- | --- | --- |
| `ConnectionStrings:Platform` | Yes | Npgsql connection string for the `billing` role. |
| `Jwt:SigningKey` | Yes | 32+ random characters. Rotating it signs everyone out. |
| `Security:DataKey` | Strongly recommended | 32+ random characters; encrypts two-step sign-in secrets. Without it the JWT key is used, so rotating the JWT key would switch off every user's two-step sign-in. Never change it once users have enrolled. |
| `Platform:AdminEmail`, `Platform:AdminPassword` | First start | Creates the platform super-admin in the reserved `PLATFORM` tenant. |
| `Database:MigrateOnStartup` | | `true` applies pending migrations at startup. With several instances, let one instance (or a release step) migrate. |
| `Database:SeedDemoData` | | `true` creates the `DEMO` tenant. **Set to `false` in production.** |
| `Storage:Path` | | Attachment folder (a persistent volume). Default `data/files` next to the app. |
| `Email:Smtp:*`, `Email:From`, `Email:FromName` | For sign-up and for tenants without their own account | The platform's mail account. Without an SMTP host, only tenants that connected their own account can send; the rest is marked *Not sent*. |
| `Email:AllowPrivateHosts` | | `true` lets tenants use a mail server on a private network, on any port and without encryption. Keep it `false` when tenants can sign up themselves. |
| `WhatsApp:ApiUrl` | | Base URL of Meta's Graph API with its version (default `https://graph.facebook.com/v26.0`). |
| `Email:AppUrl` | For e-mail links | Public URL of the web app, used in password-reset and approval links. |
| `Signup:Enabled` | | `false` closes self-service trial sign-up (default open). |
| `Database:ConnectionPerRequest` | | `true` (default) keeps one database connection per API request. Set `false` only if the connection pool runs short at very high concurrency. |
| `Diagnostics:QueryWarningThreshold` | | Requests that run more database commands than this (default 40) are logged as warnings. |
| `Diagnostics:QueryHeaders` | | `true` adds `X-Db-Commands` and `X-Db-Connections` to responses. Development and load testing only. |
| `Cors:Origins` | If web and API are on different origins | List of allowed origins. |
| `RateLimiting:AuthPermitsPerMinute` | | Sign-in attempts per IP per minute. |
| `Email:DispatchEnabled`, `Workflow:EscalationEnabled`, `Sales:RecurringEnabled`, `Reports:SchedulesEnabled` | | Switch a background job off on an instance. |
| `Workflow:EscalationPollMinutes`, `Sales:RecurringPollMinutes`, `Reports:SchedulePollMinutes`, `Email:PollSeconds` | | Job intervals (defaults 5, 30, 30 minutes and 15 seconds). |

### Upgrades

1. Take a backup (`docker compose run --rm --entrypoint sh backup /scripts/backup.sh`).
2. Pull the new version and `docker compose up -d --build`. The API applies migrations on start; `/health/ready`
   reports `Degraded` with the migration names while any are pending.
3. To roll back, restore the backup taken in step 1 and start the previous version. Migrations are not reversed
   automatically.

### Running more than one API instance

The API keeps no session state, so instances can sit behind a load balancer. Background jobs are safe to run on
every instance:

- e-mail dispatch claims messages with `FOR UPDATE SKIP LOCKED`, so all instances share the queue;
- approval escalation, recurring invoices and scheduled reports take a PostgreSQL advisory lock per pass
  (`JobLoop.ExclusiveAsync`), so one instance does each pass and the others skip it.

Attachments must be on storage shared by all instances. Let one instance run migrations.

## Health checks

| Endpoint | Use for | Checks |
| --- | --- | --- |
| `GET /health/live` | Liveness (restart if it fails) | Only that the process answers. |
| `GET /health/ready` | Readiness and monitoring | Database connection and pending migrations; attachment storage writable; background jobs. |
| `GET /health` | Same as ready (kept for older probes) | |

All are anonymous and return JSON:

```json
{
  "status": "Healthy",
  "durationMs": 12,
  "checks": {
    "database": { "status": "Healthy", "description": "Connected; schema up to date." },
    "storage": { "status": "Healthy", "description": "File storage writable." },
    "jobs": { "status": "Healthy", "description": "4 background job(s) running.", "data": { "...": "..." } }
  }
}
```

- **Unhealthy** (HTTP 503): the database is unreachable or storage is not writable. Take the instance out of rotation.
- **Degraded** (HTTP 200): pending migrations, or a job that has failed three passes in a row or not completed a pass
  for three intervals. The instance still serves; alert on it and check the logs (`Background job {Job} pass failed`).

The API container has a Docker `HEALTHCHECK` on `/health/ready`. Failures in its first 5 minutes do not count, because
a small server needs that long for a cold start with migrations. The web container does not wait for the API: until the
API is ready the pages load and API calls answer 502.

### After a server restart

Every service has `restart: unless-stopped`, so the whole stack comes back by itself, in any order: the API restarts
until the database accepts connections. A container you stopped with `docker compose stop` stays stopped; start it
again with `docker compose up -d`.

## Logs

The API logs to stdout with Serilog (one line per request plus warnings and errors). Collect container stdout with
your platform's log driver. Useful searches: `pass failed` (background jobs), `Tenant isolation` (a blocked
cross-tenant access, which should never happen), `status code 500`, `database commands on` (a request that ran
unusually many queries: the route is in the message).

## Backups

The compose `backup` service runs `deploy/backup/backup.sh` every night at `BACKUP_AT` (UTC hour, default 20,
01:30 IST) and keeps `BACKUP_KEEP_DAYS` days (default 14) in `deploy/backups/`:

- `billing-<UTC time>.dump`: `pg_dump` custom format, checked with `pg_restore --list` before it is kept;
- `files-<UTC time>.tar.gz`: the attachment volume;
- `backup-<UTC time>.sha256`: checksums of both.

Backups connect as the PostgreSQL **superuser**: tenant tables force row-level security, so a dump made as the app
role would contain no tenant rows.

Copy `deploy/backups/` off the server every day (object storage with versioning, or another host). A backup on the
same disk as the database does not protect against losing the disk. For point-in-time recovery, add WAL archiving
(for example with pgBackRest or a managed PostgreSQL service); the nightly dump is then a second line of defence.

Run a backup now: `docker compose run --rm --entrypoint sh backup /scripts/backup.sh`.

## Restore

1. Stop the API and web: `docker compose stop api web backup`.
2. Restore the database:

   ```sh
   docker compose run --rm --entrypoint sh backup /scripts/restore.sh --yes /backups/billing-20261203T200000Z.dump
   ```

   The script checks the checksums, drops and recreates the database owned by `billing`, and restores it as the
   superuser, so ownership, policies and row-level security come back as they were.
3. Restore the attachment files (the backup service mounts them read-only, so use a one-off container):

   ```sh
   docker run --rm -v billing_files:/data/files -v "$PWD/backups:/backups" alpine \
     sh -c 'find /data/files -mindepth 1 -delete && tar -xzf /backups/files-20261203T200000Z.tar.gz -C /data/files'
   ```

   Outside compose, `restore.sh --yes <dump> <files.tar.gz>` restores both in one go (set `FILES_DIR`).
4. Start everything again: `docker compose up -d`. The API applies any migrations newer than the backup.
5. Check `/health/ready`, sign in, and open a recent invoice and one of its attachments.

Practise this every quarter on a spare server: a backup you have never restored is a hope, not a backup.

## Performance checks

Run these against a staging copy before go-live and after large releases. Never against production: the seed creates
posted documents.

```bash
# 1. Load volume (defaults: 200 customers, 300 materials, 40 projects, 600 stock documents, 2,000 invoices).
BASE_URL=https://staging.example.com TENANT=PERF EMAIL=admin@perf.example PASSWORD=... INVOICES=20000 node deploy/perf/seed.mjs

# 2. Read-heavy load: virtual users on the dashboard, lists, detail pages and reports. Exits 1 if a target is missed.
BASE_URL=https://staging.example.com TENANT=PERF EMAIL=admin@perf.example PASSWORD=... USERS=50 SECONDS=120 node deploy/perf/load.mjs
```

Targets: p95 under 500 ms for lists and detail pages, under 1.5 s for the dashboard and reports, no errors. Start the
API with `Diagnostics__QueryHeaders=true` to see the database commands per route in the results.

Measured in December 2026 on one 4-core machine running the API, PostgreSQL and the load generator together, 20
users. With 2,000 invoices, the query fixes and one connection per request took the dashboard from 50 commands on 50
connections to 30 commands on one, and throughput from 283 to 343 requests/s. At 44,000 invoices in one tenant:

| Route | Before | After |
| --- | ---: | ---: |
| Dashboard, p95 | 1,089 ms | 436 ms |
| Notifications, p95 | 909 ms | 319 ms |
| Receivables ageing, p95 | 693 ms | 165 ms |
| Invoice register, full year of 20,000 invoices, single request | 1.0 s | 0.26 s |
| Throughput | 64 requests/s, 3 targets missed | 191 requests/s, all targets met |

## Routine checks

| When | Check |
| --- | --- |
| Daily | `/health/ready` is Healthy; a new dump appeared in `deploy/backups/` and was copied off the server. |
| Weekly | Failed and unsent messages in each tenant's Message log; paused recurring invoices and scheduled reports. |
| Monthly | Disk space for the database, files and backups; tenants near their plan limits (Platform → Tenants). |
| Quarterly | Restore drill; rotate the database password and `Jwt:SigningKey` if your policy requires it. |
