using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Reports.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Store.Domain;
using Platform.Modules.Workflow.Domain;
using Platform.Modules.Workflow.Services;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Reports.Endpoints;

public sealed record DashboardDto(
    decimal Outstanding, decimal Overdue, int OverdueCount, decimal BilledThisMonth, decimal ReceivedThisMonth, decimal SpentThisMonth,
    decimal AwaitingPayment, int AwaitingPaymentCount, int LowStockCount, List<MonthPoint> Trend, List<ProjectFinanceRow> Projects);

public sealed record VendorSummaryRow(
    Guid VendorId, string VendorCode, string VendorName, int Bills, decimal Taxable, decimal Tax, decimal Deducted, decimal Net, decimal Paid,
    decimal AwaitingPayment, decimal AwaitingApproval, decimal MaterialReceived);

public sealed record NotificationDto(string Kind, string Severity, string Title, string Detail, string Link);

internal static class ReportEndpoints
{
    private static readonly InvoiceStatus[] Open = [InvoiceStatus.Posted, InvoiceStatus.PartiallyPaid];

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public static void Map(IEndpointRouteBuilder api)
    {
        var reports = api.MapGroup("/reports").WithTags("Reports");
        RegisterEndpoints.Map(reports);

        reports.MapGet("/project-finance", async (DateOnly? from, DateOnly? to, Guid? projectId, string? format, ProjectFinance finance,
            IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var rows = await finance.ProjectsAsync(from, to ?? Today(clock), projectId, await access.AllowedCompanyIdsAsync(ct), ct);
            return Export.File(rows, format, "project-finance") ?? Results.Ok(rows);
        }).RequirePermission(Permissions.Reports.View);

        reports.MapGet("/project-finance/trend", async (int? months, ProjectFinance finance, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
            await finance.TrendAsync(Math.Clamp(months ?? 6, 1, 24), Today(clock), await access.AllowedCompanyIdsAsync(ct), ct))
            .RequirePermission(Permissions.Reports.View);

        reports.MapGet("/vendor-summary", async (DateOnly? from, DateOnly? to, Guid? projectId, string? format, PlatformDbContext db, IAccessControl access,
            CancellationToken ct) =>
        {
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            var expenses = db.Set<Expense>().AsNoTracking().Where(e => e.VendorId != null && e.Status != ClaimStatus.Draft && e.Status != ClaimStatus.Cancelled && e.Status != ClaimStatus.Rejected);
            var receipts = db.Set<StockMovement>().AsNoTracking().Where(m => m.VendorId != null && (m.MovementType == MovementType.Receipt || m.MovementType == MovementType.ReturnToVendor));
            if (allowed is not null)
            {
                expenses = expenses.Where(e => allowed.Contains(e.CompanyId));
                receipts = receipts.Where(m => db.Set<Warehouse>().Any(w => w.Id == m.WarehouseId && allowed.Contains(w.CompanyId)));
            }

            if (from is not null) { expenses = expenses.Where(e => e.DocumentDate >= from); receipts = receipts.Where(m => m.MovementDate >= from); }
            if (to is not null) { expenses = expenses.Where(e => e.DocumentDate <= to); receipts = receipts.Where(m => m.MovementDate <= to); }
            if (projectId is not null) { expenses = expenses.Where(e => e.ProjectId == projectId); receipts = receipts.Where(m => m.ProjectId == projectId); }

            var bills = await expenses.GroupBy(e => e.VendorId!.Value).Select(g => new
            {
                g.Key,
                Bills = g.Count(),
                Taxable = g.Where(e => e.Status != ClaimStatus.Submitted).Sum(e => e.TaxableTotal),
                Tax = g.Where(e => e.Status != ClaimStatus.Submitted).Sum(e => e.TaxTotal),
                Deducted = g.Where(e => e.Status != ClaimStatus.Submitted).Sum(e => e.DeductionTotal),
                Net = g.Where(e => e.Status != ClaimStatus.Submitted).Sum(e => e.NetTotal),
                Paid = g.Sum(e => e.PaidAmount),
                AwaitingPayment = g.Where(e => e.Status == ClaimStatus.Approved || e.Status == ClaimStatus.PartiallyPaid).Sum(e => e.NetTotal - e.PaidAmount),
                AwaitingApproval = g.Where(e => e.Status == ClaimStatus.Submitted).Sum(e => e.NetTotal),
            }).ToDictionaryAsync(x => x.Key, ct);
            var material = await receipts.GroupBy(m => m.VendorId!.Value).Select(g => new { g.Key, Value = g.Sum(m => m.Value) }).ToDictionaryAsync(x => x.Key, x => x.Value, ct);
            var ids = bills.Keys.Union(material.Keys).ToList();
            var vendors = await db.Set<Vendor>().AsNoTracking().Where(v => ids.Contains(v.Id)).ToListAsync(ct);
            var rows = vendors.Select(v =>
            {
                bills.TryGetValue(v.Id, out var b);
                return new VendorSummaryRow(v.Id, v.Code, v.LegalName, b?.Bills ?? 0, b?.Taxable ?? 0, b?.Tax ?? 0, b?.Deducted ?? 0, b?.Net ?? 0, b?.Paid ?? 0,
                    b?.AwaitingPayment ?? 0, b?.AwaitingApproval ?? 0, material.GetValueOrDefault(v.Id));
            }).OrderByDescending(r => r.Taxable + r.MaterialReceived).ToList();
            return Export.File(rows, format, "vendor-summary") ?? Results.Ok(rows);
        }).RequirePermission(Permissions.Reports.View);

        api.MapGet("/dashboard", async (PlatformDbContext db, ProjectFinance finance, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            var today = Today(clock);
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var invoices = db.Set<Invoice>().AsNoTracking();
            var receipts = db.Set<Receipt>().AsNoTracking().Where(r => r.Status == ReceiptStatus.Posted);
            var expenses = db.Set<Expense>().AsNoTracking();
            if (allowed is not null)
            {
                invoices = invoices.Where(i => allowed.Contains(i.CompanyId));
                receipts = receipts.Where(r => allowed.Contains(r.CompanyId));
                expenses = expenses.Where(e => allowed.Contains(e.CompanyId));
            }

            var open = invoices.Where(i => Open.Contains(i.Status));
            var outstanding = await open.SumAsync(i => i.NetTotal - i.ReceivedAmount - i.CreditedAmount, ct);
            var overdue = await open.Where(i => i.DueDate < today).GroupBy(_ => 1)
                .Select(g => new { Count = g.Count(), Amount = g.Sum(i => i.NetTotal - i.ReceivedAmount - i.CreditedAmount) }).SingleOrDefaultAsync(ct);
            var billed = await invoices.Where(i => (i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.PartiallyPaid || i.Status == InvoiceStatus.Paid) && i.InvoiceDate >= monthStart)
                .SumAsync(i => i.TaxableTotal, ct);
            var received = await receipts.Where(r => r.ReceiptDate >= monthStart).SumAsync(r => r.Amount, ct);
            var spent = await expenses.Where(e => (e.Status == ClaimStatus.Approved || e.Status == ClaimStatus.PartiallyPaid || e.Status == ClaimStatus.Paid || e.Status == ClaimStatus.Settled) && e.DocumentDate >= monthStart)
                .SumAsync(e => e.NetTotal, ct);

            var awaiting = new List<decimal>();
            awaiting.AddRange(await expenses.Where(e => (e.Status == ClaimStatus.Approved || e.Status == ClaimStatus.PartiallyPaid) && e.PayeeType == PayeeType.Vendor).Select(e => e.NetTotal - e.PaidAmount).ToListAsync(ct));
            awaiting.AddRange(await Scope(db.Set<Reimbursement>(), allowed).Where(r => r.Status == ClaimStatus.Approved).Select(r => r.Amount).ToListAsync(ct));
            awaiting.AddRange(await Scope(db.Set<Advance>(), allowed).Where(a => a.Status == ClaimStatus.Approved).Select(a => a.Amount).ToListAsync(ct));

            var lowStock = await LowStockCountAsync(db, ct);
            var projects = (await finance.ProjectsAsync(null, today, null, allowed, ct))
                .Where(p => p.Revenue != 0 || p.TotalCost != 0).OrderByDescending(p => p.Revenue).Take(8).ToList();
            var trend = await finance.TrendAsync(6, today, allowed, ct);
            return new DashboardDto(outstanding, overdue?.Amount ?? 0, overdue?.Count ?? 0, billed, received, spent, awaiting.Sum(), awaiting.Count, lowStock, trend, projects);
        }).WithTags("Reports").RequirePermission(Permissions.Reports.View);

        api.MapGet("/notifications", NotificationsAsync).WithTags("Reports");
    }

    private static string EndText(DateOnly end, DateOnly today) =>
        end < today ? $"Expired on {end:dd MMM yyyy}." : end == today ? "Expires today." : $"Expires on {end:dd MMM yyyy}.";

    private static IQueryable<T> Scope<T>(IQueryable<T> q, IReadOnlySet<Guid>? allowed) where T : ClaimDocument =>
        allowed is null ? q.AsNoTracking() : q.AsNoTracking().Where(d => allowed.Contains(d.CompanyId));

    private static Task<int> LowStockCountAsync(PlatformDbContext db, CancellationToken ct) =>
        db.Set<Material>().AsNoTracking()
            .Where(m => m.ReorderLevel != null && m.IsStockable && m.Status == RecordStatus.Active)
            .CountAsync(m => (db.Set<StockBalance>().Where(b => b.MaterialId == m.Id).Sum(b => (decimal?)b.Quantity) ?? 0) < m.ReorderLevel, ct);

    /// <summary>
    /// Reminders worked out when asked (PRD section 30): what waits for the user's approval, overdue invoices,
    /// vendor documents about to expire, advances not settled, items below reorder level, projects over budget.
    /// Each appears only to people with the permission to act on it.
    /// </summary>
    private static async Task<List<NotificationDto>> NotificationsAsync(PlatformDbContext db, IAccessControl access, ApprovalEngine engine, ITenantContext context,
        ProjectFinance finance, TimeProvider clock, CancellationToken ct)
    {
        var list = new List<NotificationDto>();
        var today = Today(clock);
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        string Money(decimal v) => v.ToString("#,##0", System.Globalization.CultureInfo.GetCultureInfo("en-IN"));

        var tasks = db.Set<ApprovalTask>().AsNoTracking().Where(t => t.Status == ApprovalTaskStatus.Open);
        if (allowed is not null) tasks = tasks.Where(t => t.CompanyId == null || allowed.Contains(t.CompanyId.Value));
        var waiting = 0;
        foreach (var t in await tasks.Take(500).ToListAsync(ct))
        {
            if (await engine.CanApproveAsync(t.Kind, t, t.SubmittedBy, ct)) waiting++;
        }

        if (waiting > 0) list.Add(new("approvals", "action", $"{waiting} waiting for your approval", "Invoices, expenses and claims you can approve.", "/approvals"));

        if (await access.HasPermissionAsync(Permissions.Sales.View, ct) || await access.HasPermissionAsync(Permissions.Sales.ReceiptsManage, ct))
        {
            var overdue = db.Set<Invoice>().AsNoTracking().Where(i => Open.Contains(i.Status) && i.DueDate < today);
            if (allowed is not null) overdue = overdue.Where(i => allowed.Contains(i.CompanyId));
            var due = await overdue.GroupBy(_ => 1).Select(g => new { Count = g.Count(), Amount = g.Sum(i => i.NetTotal - i.ReceivedAmount - i.CreditedAmount) }).SingleOrDefaultAsync(ct);
            if (due is { Count: > 0 }) list.Add(new("overdue-invoices", "warning", $"{due.Count} overdue {(due.Count == 1 ? "invoice" : "invoices")}", $"₹{Money(due.Amount)} past due.", "/sales/invoices?overdue=true"));
        }

        if (await access.HasPermissionAsync(Permissions.Sales.View, ct) || await access.HasPermissionAsync(Permissions.Sales.OrdersManage, ct)
            || await access.HasPermissionAsync(Permissions.Sales.InvoicesManage, ct))
        {
            // PO/WO expiry (PRD section 30): active orders ending within 15 days, or with less than 10% of their value left.
            var soon = today.AddDays(15);
            var orders = db.Set<CustomerOrder>().AsNoTracking().Where(o => o.Status == CustomerOrderStatus.Active
                && ((o.ValidTo != null && o.ValidTo <= soon) || (o.EnforceValue && o.ApprovedValue > 0 && o.ApprovedValue - o.BilledAmount < o.ApprovedValue * 0.1m)));
            if (allowed is not null) orders = orders.Where(o => allowed.Contains(o.CompanyId));
            foreach (var o in await orders.OrderBy(o => o.ValidTo).Take(20)
                         .Select(o => new { o.Id, No = o.OrderNo ?? o.CustomerReference, Customer = o.Customer!.Code, o.ValidTo, o.ApprovedValue, o.BilledAmount }).ToListAsync(ct))
            {
                var left = o.ApprovedValue - o.BilledAmount;
                var ending = o.ValidTo is { } end && end <= soon;
                var detail = ending
                    ? EndText(o.ValidTo!.Value, today) + $" ₹{Money(left)} of ₹{Money(o.ApprovedValue)} not yet billed."
                    : $"Only ₹{Money(left)} of ₹{Money(o.ApprovedValue)} left to bill.";
                list.Add(new("order-expiry", ending && o.ValidTo < today ? "warning" : "info", $"{o.No} ({o.Customer}) {(ending ? "is ending" : "is nearly used up")}", detail,
                    "/sales/orders"));
            }
        }

        if (await access.HasPermissionAsync(Permissions.Masters.View, ct))
        {
            var horizon = today.AddDays(30);
            var docs = await db.Set<VendorDocument>().AsNoTracking().Where(d => d.ExpiryDate != null && d.ExpiryDate <= horizon)
                .Join(db.Set<Vendor>().Where(v => v.Status == RecordStatus.Active), d => d.VendorId, v => v.Id, (d, v) => new { v.Code, d.DocumentType, d.ExpiryDate })
                .OrderBy(x => x.ExpiryDate).Take(20).ToListAsync(ct);
            foreach (var d in docs)
            {
                var expired = d.ExpiryDate < today;
                list.Add(new("vendor-document", expired ? "warning" : "info", $"{d.Code}: {d.DocumentType} {(expired ? "expired" : "expires")} {d.ExpiryDate:dd MMM yyyy}",
                    "Ask the vendor for a renewed copy.", "/masters/vendors"));
            }
        }

        if (await access.HasPermissionAsync(Permissions.Expenses.Pay, ct))
        {
            var stale = await Scope(db.Set<Advance>(), allowed).Where(a => a.Status == ClaimStatus.Paid && a.PaidOn != null && a.PaidOn < today.AddDays(-30)).CountAsync(ct);
            if (stale > 0) list.Add(new("advances", "warning", $"{stale} {(stale == 1 ? "advance" : "advances")} unsettled for over 30 days", "Ask the employees to submit their expenses.", "/advances?status=5"));
            var toPay = await Scope(db.Set<Reimbursement>(), allowed).CountAsync(r => r.Status == ClaimStatus.Approved, ct)
                        + await Scope(db.Set<Expense>(), allowed).CountAsync(e => (e.Status == ClaimStatus.Approved || e.Status == ClaimStatus.PartiallyPaid) && e.PayeeType == PayeeType.Vendor, ct)
                        + await Scope(db.Set<Advance>(), allowed).CountAsync(a => a.Status == ClaimStatus.Approved, ct);
            if (toPay > 0) list.Add(new("to-pay", "action", $"{toPay} approved payments to make", "Vendor bills, advances and reimbursements.", "/expenses?status=3"));
        }

        var me = await db.Set<Platform.Modules.People.Domain.Employee>().AsNoTracking().Where(e => e.UserId == context.UserId).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        if (me is not null)
        {
            var returned = await db.Set<Expense>().AsNoTracking().CountAsync(e => e.EmployeeId == me && e.Status == ClaimStatus.Draft && e.DocumentNo != null, ct);
            if (returned > 0) list.Add(new("my-returned", "action", $"{returned} of your expenses returned for correction", "Fix and resubmit them.", "/expenses?mine=true&status=1"));
        }

        if (await access.HasPermissionAsync(Permissions.Store.View, ct) || await access.HasPermissionAsync(Permissions.Store.Manage, ct))
        {
            var low = await LowStockCountAsync(db, ct);
            if (low > 0) list.Add(new("low-stock", "info", $"{low} {(low == 1 ? "material" : "materials")} below reorder level", "Raise purchase or transfer stock.", "/store/stock?low=true"));
        }

        if (await access.HasPermissionAsync(Permissions.Reports.View, ct))
        {
            foreach (var p in (await finance.ProjectsAsync(null, today, null, allowed, ct)).Where(p => p.BudgetUsedPercent > 100))
            {
                list.Add(new("over-budget", "warning", $"{p.ProjectCode} is over budget", $"Cost ₹{Money(p.TotalCost)} against a budget of ₹{Money(p.Budget ?? 0)}.", $"/reports/projects?projectId={p.ProjectId}"));
            }
        }

        return list;
    }
}
