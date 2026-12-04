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
| 5. Sales | Customer POs and work orders; invoices with stored tax lines; receipts with allocation; approval workflow; attachments | Next |

Definition of done: code reviewed, unit and API tests passing, migration included, OpenAPI updated, and a
tenant-isolation test for every new endpoint.

## Decisions

- Stack as recommended by the PRD: ASP.NET Core 10, React + TypeScript, PostgreSQL.
- Shared database and schema with `tenant_id` and row-level security (see [architecture.md](architecture.md)).
- India GST/TDS (CGST, SGST, IGST, TDS, HSN/SAC) is the first tax setup; tax masters stay jurisdiction-neutral.
