# Profit: Every Project. Every Rupee. Controlled.

A business management and project cost platform (multi-tenant SaaS) for service providers, material suppliers, contractors and project-based
businesses: masters, store, invoicing, receipts, expenses, approvals and project profitability.
The product requirements live in the master PRD; the delivery plan is in
[docs/build-plan.md](docs/build-plan.md).

| Layer | Stack |
| --- | --- |
| Web | React 19, TypeScript, Vite, Tailwind CSS 4, TanStack Query, React Router |
| API | ASP.NET Core 10 (modular monolith), EF Core 10, Npgsql |
| Database | PostgreSQL 17, row-level security per tenant |
| Delivery | Docker Compose, GitHub Actions |

## Repository layout

```
api/
  src/Platform.Api/            host: auth, errors, OpenAPI, migrations, seeding
  src/Platform.SharedKernel/   tenant context, base entities, DbContext, paging, validation
  src/Modules/Core/            tenants, currencies, companies, branches, financial years
  src/Modules/Auth/            users, roles, permissions, sign-in, tenant provisioning
  src/Modules/Masters/         customers, vendors, materials, services, UOM, brands, taxes, projects
  src/Modules/Finance/         chart of accounts, general ledger, vouchers, financial statements, bank reconciliation
  tests/Platform.Tests/        API tests against a real PostgreSQL database
web/                           React app
deploy/                        docker compose for the full stack, backup and restore scripts
docs/                          plan, architecture notes and the operations guide
```

## Run locally

Prerequisites: .NET 10 SDK, Node 22, and PostgreSQL 16+ (or Docker).

1. Start PostgreSQL with a normal (non-superuser) role named `billing`, password `billing`, and a
   database `billing` it owns. With Docker: `cd deploy && cp ../.env.example ../.env && docker compose --env-file ../.env up postgres`.
2. API: `cd api && dotnet run --project src/Platform.Api --launch-profile http`.
   It migrates the database and seeds a demo tenant on start (Development only). API on http://localhost:5080,
   OpenAPI document at `/openapi/v1.json`.
3. Web: `cd web && npm install && npm run dev`, then open http://localhost:5173.
4. Sign in with organization `DEMO`, email `admin@demo.local`, password `Demo@12345`.
   Platform operators sign in with organization `PLATFORM`, `superadmin@platform.local`, `Super@12345` to onboard tenants. Approval e-mails are written to the API log unless `Email:Smtp:Host` is set.

The demo data is only seeded into an empty database. After pulling changes that add seed data (roles, numbering
rules, sample masters), drop and recreate the local `billing` database.

Full stack in containers: `cd deploy && docker compose --env-file ../.env up --build`, then open http://localhost:8080.
For production settings, health checks, backups and restore, see [docs/operations.md](docs/operations.md).

## Tests

```
cd api && dotnet test
```

Tests create and drop a throw-away database per run. Set `TEST_DATABASE_URL` if your server differs from
`Host=localhost;Port=5432;Database=postgres;Username=billing;Password=billing`. The role must not be a
superuser, because superusers bypass row-level security and the isolation tests would be meaningless.

## Migrations

```
cd api
dotnet tool restore
dotnet ef migrations add <Name> -p src/Platform.Api -s src/Platform.Api -o Migrations
```

Every new tenant-owned table needs row-level security in its migration: run
`python3 tools/add-rls.py src/Platform.Api/Migrations/<timestamp>_<Name>.cs` right after generating it.

## Conventions

- Every tenant-owned table has `tenant_id`, an EF Core query filter, and a PostgreSQL row-level security policy.
  The tenant always comes from the access token, never from the request body.
- Internal ids are UUIDv7. Business codes and document numbers are separate columns.
- All endpoints require a signed-in user unless they opt out with `AllowAnonymous`.
- Errors are RFC 7807 problem responses; validation errors list fields.
- Updates send the `rowVersion` they read; a stale save returns 409.
- Secrets come from environment variables. `appsettings.Development.json` holds development-only values.
