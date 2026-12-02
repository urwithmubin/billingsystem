# Architecture notes

## Tenancy (decision: shared database, shared schema)

All tenants share one PostgreSQL database. Isolation is enforced in three layers:

1. **Token**: the access token carries `tid` (tenant id). `HttpTenantContext` reads it; request bodies never
   choose a tenant.
2. **EF Core**: `PlatformDbContext` adds a query filter `tenant_id = current tenant` to every `ITenantOwned`
   entity, stamps `tenant_id` on insert, and throws `TenantIsolationException` on cross-tenant writes.
3. **PostgreSQL row-level security**: `TenantConnectionInterceptor` sets `app.tenant_id` on every connection
   open. Each tenant table has a `FORCE`d policy, so even raw SQL from the application role sees only that
   tenant. The application must not connect as a superuser.

Sign-in and token refresh run before a token exists, so they open a `TenantScope` after resolving the tenant
(by code at sign-in, by the id prefix of the refresh token on refresh).

Enterprise customers can later move to a dedicated database by pointing their tenant at another connection
string; the schema is the same.

## Modules

The API is a modular monolith. Each module implements `IModule` (services + endpoints) and keeps its EF
configurations in its own assembly; `PlatformDbContext` applies them all. Schemas follow PRD section 33
(`core`, `auth`, later `master`, `project`, `store`, `sales`, `expense`, `workflow`, `audit`, `file`, `system`).

## Authentication

- Passwords: PBKDF2-HMAC-SHA512 (ASP.NET Core Identity hasher), minimum length 10.
- Access token: JWT (HS256), 15 minutes.
- Refresh token: random 256-bit value, stored as SHA-256 hash, 14 days, rotated on every use. Presenting an
  already-rotated token revokes all of that user's sessions.
- Lockout: 5 failed attempts lock the account for 15 minutes. Sign-in and refresh are rate limited per IP.
- Every sign-in attempt is written to `auth.login_history`.

## Permissions

Permission codes live in `Platform.SharedKernel.Security.Permissions`. Roles are per tenant and store their
codes in a `text[]` column. Endpoints declare `.RequirePermission(...)`; `AccessControl` loads the caller's
roles and company access once per request. Tenant admins hold every permission. A user with
`AllCompanies = false` only sees the companies in `auth.user_company_access`.

## Audit trail

`PlatformDbContext` records an `audit.audit_events` row for every insert, update and delete of a tenant-owned
entity, with old and new values as JSON (including owned values such as addresses). Secrets are masked.
Business actions (submit, approve, post, cancel) are recorded with `IAuditLog.Record`. A trigger rejects
UPDATE and DELETE on the table, for every role.

## Numbering

`INumberGenerator.NextAsync(documentType, context)` renders the rule's pattern and atomically increments
`system.numbering_sequences` with `INSERT ... ON CONFLICT DO UPDATE ... RETURNING`. The row lock lasts until
the caller's transaction commits, so numbers are unique under concurrency and a rolled-back save does not
consume one. The sequence scope is the pattern rendered without `{SEQ}`, so `INV/{FY}/{BRANCH}/{SEQ}` counts
per financial year and branch.
