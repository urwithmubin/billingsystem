# Build plan

Six milestones take the platform from foundation to a sellable product. The MVP in PRD Appendix C is complete
at the end of milestone 3.

| Milestone | PRD phases | Scope |
| --- | --- | --- |
| M1 Foundation and masters | 3 to 5 | Tenancy, sign-in, roles and permissions, audit, numbering engine, all core masters |
| M2 Store and sales | 6 to 9 | Stock movements, customer PO/WO, invoices with tax lines, receipts, approval engine |
| M3 Expenses and people cost | 10 to 12 | Expenses, employee project cost, travel, advances, reimbursement |
| M4 Project finance and insight | 13 to 15 | Budget vs actual, profitability, dashboards, reports, notifications |
| M5 Hardening and go-live | 16 to 18 | Accounting integration, security and load tests, UAT, production |
| M6 Productization | 19 | Subscription plans, feature flags, self-service onboarding |

## Milestone 1 sprints (2 weeks each)

| Sprint | Builds | Status |
| --- | --- | --- |
| 1. Foundation | Repo, Docker, CI; tenants, companies, branches, financial years, currencies; sign-in, refresh, sign-out; app shell | Done |
| 2. Access and platform services | Users, roles, permissions, company access; audit events with old/new values; numbering engine | Done (attachments move to M2) |
| 3. Core masters | Customers, vendors; material type/subtype/material; brands; UOM and conversions; service category/subcategory/service; tax additions and deductions; tax categories; projects and cost centers | Done |

## Milestone 2 sprints

| Sprint | Builds | Status |
| --- | --- | --- |
| 4. Store | Stores and locations; opening, receipt (GRN), issue to project, transfer, returns, adjustment and physical count; moving-average valuation; immutable stock ledger; stock on hand, low stock, project consumption | Done |
| 5. Sales | Customer POs and work orders; invoices with stored tax lines; receipts with allocation; approval workflow; attachments | Done |

## Milestone 3 sprints

| Sprint | Builds | Status |
| --- | --- | --- |
| 6. People cost | Employees with effective-dated cost rates; project allocations (capped at 100%); timesheets; project employee cost by timesheet hours or allocation share | Done |
| 7. Expenses and travel | Expense categories; employee and vendor expenses with GST and TDS; travel requests; advances with settlement (refund or extra reimbursement); reimbursement claims; approve, return, reject, cancel, pay | Done |

## Milestone 4 sprints

| Sprint | Builds | Status |
| --- | --- | --- |
| 8. Project finance and insight | Project budget vs actual and profitability (revenue, material, people, expenses); revenue/cost trend; management dashboard; vendor summary; CSV export; in-app notifications | Done |

## Milestone 5: gaps closed after review

| Sprint | Builds | Status |
| --- | --- | --- |
| 9. Gaps | Credit notes against posted invoices; vendor bills paid in instalments; department/project-based approval routing; approval e-mails (outbox, SMTP, retries, e-mail log); super-admin tenant onboarding (create, suspend, activate) | Done |

## Milestone 6: registers, statements and dashboards

| Sprint | Builds | Status |
| --- | --- | --- |
| 10. Reports | Invoice, receipt and expense registers; customer and vendor statements with running balance; GST/TDS tax summary; travel, advance and claims report per employee; Excel (.xlsx) and CSV export on every report, print-to-PDF; finance and store dashboards; PO/WO expiry and value-exhaustion alert | Done |

## Milestone 7: security and approval cover

| Sprint | Builds | Status |
| --- | --- | --- |
| 11. Security | Optional two-step sign-in (authenticator app, recovery codes, admin reset); forgot/reset password by e-mail; My account page (password, two-step, hand-over); approval delegation with "on behalf of" history; time-based approval escalation | Done |

## Milestone 8: automation

| Sprint | Builds | Status |
| --- | --- | --- |
| 12. Automation | Recurring invoices (monthly to yearly drafts from an existing invoice, pause on failure); scheduled report e-mails with Excel/CSV attachments; shared per-tenant background job runner | Done |

## Milestone 9: SaaS and accounting readiness

| Sprint | Builds | Status |
| --- | --- | --- |
| 13. SaaS and accounting | Subscription plans (Trial, Basic, Professional, Enterprise) with module switches and limits on users, companies, projects, storage and invoices a month; grace period then read-only; plan editor and per-tenant plan for platform admins; Subscription & usage page and expiry banner; ledger mapping and double-entry voucher export with a trace to the accounting system's reference; saved dashboard and report views | Done |

## Milestone 10: operations

| Sprint | Builds | Status |
| --- | --- | --- |
| 14. Operations | Liveness and readiness health checks (database, migrations, storage, background jobs); one shared job loop with job status and an advisory lock so several API instances can run safely; nightly database and file backups with checksums and retention; tested restore script; container health checks; operations guide | Done |

## Milestone 11: go-live readiness

| Sprint | Builds | Status |
| --- | --- | --- |
| 15. Self-service onboarding | Trial sign-up with e-mail confirmation; plan comparison and upgrade requests; platform approval with e-mail to the customer | Done |
| 16. Bulk import | Excel/CSV templates and upload for customers, vendors, materials, services, projects and employees; check-first preview with row-level errors; create-only, existing codes skipped | Done |
| 17. Performance | Per-request query counter and N+1 warnings; query-budget tests; one connection per request; reports aggregated in SQL; partial index for open invoices; volume seed and load-test scripts | Done |
| 18. Opening stock import | Excel/CSV upload of opening balances per store, location and batch, checked first, creating draft Opening documents for review and posting | Done |

## Milestone 12: finance

| Sprint | Builds | Status |
| --- | --- | --- |
| 19. Finance module | Chart of accounts with posting rules; general ledger derived from every posted document; journal, payment, receipt, contra and opening vouchers with print; day book, account and party ledgers, trial balance, profit and loss, balance sheet, cash flow; employee statement of account; bank reconciliation; year closing | Done |

Definition of done: code reviewed, unit and API tests passing, migration included, OpenAPI updated, and a
tenant-isolation test for every new endpoint.

## Decisions

- Stack as recommended by the PRD: ASP.NET Core 10, React + TypeScript, PostgreSQL.
- Shared database and schema with `tenant_id` and row-level security (see [architecture.md](architecture.md)).
- India GST/TDS (CGST, SGST, IGST, TDS, HSN/SAC) is the first tax setup; tax masters stay jurisdiction-neutral.
