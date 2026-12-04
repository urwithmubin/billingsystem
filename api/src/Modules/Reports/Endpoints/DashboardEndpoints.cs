using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Store.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Reports.Endpoints;

public sealed record StatusTile(string Key, string Label, int Count, decimal Amount, string Link);

public sealed record FinanceDashboardDto(
    List<StatusTile> Invoices, decimal NotDue, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90,
    decimal BilledThisMonth, decimal CollectedThisMonth, decimal CreditedThisMonth, List<StatusTile> Payables,
    decimal OutputTax, decimal InputTax, decimal TdsReceivable, decimal TdsPayable);

public sealed record MovementTile(string Key, string Label, int Count, decimal Value);

public sealed record LowStockRow(Guid MaterialId, string Code, string Name, decimal OnHand, decimal ReorderLevel);

public sealed record WarehouseValueRow(Guid WarehouseId, string Code, string Name, decimal Value, int Items);

public sealed record ConsumptionRow(string ProjectCode, string MaterialCode, string MaterialName, decimal Quantity, decimal Value);

public sealed record StoreDashboardDto(
    decimal StockValue, int ItemsInStock, int LowStockCount, List<MovementTile> ThisMonth, List<LowStockRow> LowStock,
    List<WarehouseValueRow> Warehouses, List<ConsumptionRow> TopConsumption);

/// <summary>Finance and store dashboards (PRD section 24). Every tile carries a link to the filtered transaction list.</summary>
internal static class DashboardEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/dashboard/finance", async (PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var invoices = db.Set<Invoice>().AsNoTracking();
            var receipts = db.Set<Receipt>().AsNoTracking().Where(r => r.Status == ReceiptStatus.Posted);
            var notes = db.Set<CreditNote>().AsNoTracking().Where(n => n.Status == CreditNoteStatus.Posted);
            var expenses = db.Set<Expense>().AsNoTracking();
            var advances = db.Set<Advance>().AsNoTracking();
            var claims = db.Set<Reimbursement>().AsNoTracking();
            if (allowed is not null)
            {
                invoices = invoices.Where(i => allowed.Contains(i.CompanyId));
                receipts = receipts.Where(r => allowed.Contains(r.CompanyId));
                notes = notes.Where(n => allowed.Contains(n.CompanyId));
                expenses = expenses.Where(e => allowed.Contains(e.CompanyId));
                advances = advances.Where(a => allowed.Contains(a.CompanyId));
                claims = claims.Where(r => allowed.Contains(r.CompanyId));
            }

            var byStatus = await invoices.Where(i => i.Status != InvoiceStatus.Cancelled).GroupBy(i => i.Status)
                .Select(g => new { g.Key, Count = g.Count(), Net = g.Sum(i => i.NetTotal), Due = g.Sum(i => i.NetTotal - i.ReceivedAmount - i.CreditedAmount) })
                .ToListAsync(ct);
            StatusTile Tile(string key, string label, InvoiceStatus[] statuses, bool due, string link)
            {
                var rows = byStatus.Where(s => statuses.Contains(s.Key)).ToList();
                return new StatusTile(key, label, rows.Sum(r => r.Count), rows.Sum(r => due ? r.Due : r.Net), link);
            }

            var open = await invoices.Where(i => i.Status == InvoiceStatus.Posted || i.Status == InvoiceStatus.PartiallyPaid)
                .GroupBy(i => i.DueDate)
                .Select(g => new { DueDate = g.Key, Count = g.Count(), Due = g.Sum(i => i.NetTotal - i.ReceivedAmount - i.CreditedAmount) }).ToListAsync(ct);
            decimal Bucket(Func<int, bool> match) => open.Where(o => match(today.DayNumber - o.DueDate.DayNumber)).Sum(o => o.Due);
            var overdue = open.Where(o => o.DueDate < today).ToList();

            var invoiceTiles = new List<StatusTile>
            {
                Tile("draft", "Drafts", [InvoiceStatus.Draft], false, "/sales/invoices?status=1"),
                Tile("approval", "Awaiting approval", [InvoiceStatus.Submitted], false, "/sales/invoices?status=2"),
                Tile("approved", "Approved, not posted", [InvoiceStatus.Approved], false, "/sales/invoices?status=3"),
                Tile("open", "Open (unpaid)", [InvoiceStatus.Posted, InvoiceStatus.PartiallyPaid], true, "/sales/receivables"),
                new("overdue", "Overdue", overdue.Sum(o => o.Count), overdue.Sum(o => o.Due), "/sales/invoices?overdue=true"),
            };

            var vendorDue = await expenses.Where(e => e.PayeeType == PayeeType.Vendor && (e.Status == ClaimStatus.Approved || e.Status == ClaimStatus.PartiallyPaid))
                .GroupBy(e => 1).Select(g => new { Count = g.Count(), Amount = g.Sum(e => e.NetTotal - e.PaidAmount) }).FirstOrDefaultAsync(ct);
            var pending = await expenses.Where(e => e.Status == ClaimStatus.Submitted)
                .GroupBy(e => 1).Select(g => new { Count = g.Count(), Amount = g.Sum(e => e.NetTotal) }).FirstOrDefaultAsync(ct);
            var toReimburse = await claims.Where(r => r.Status == ClaimStatus.Approved)
                .GroupBy(r => 1).Select(g => new { Count = g.Count(), Amount = g.Sum(r => r.Amount) }).FirstOrDefaultAsync(ct);
            var openAdvances = await advances.Where(a => a.Status == ClaimStatus.Paid)
                .GroupBy(a => 1).Select(g => new { Count = g.Count(), Amount = g.Sum(a => a.Amount) }).FirstOrDefaultAsync(ct);
            var payables = new List<StatusTile>
            {
                new("expenses-pending", "Expenses awaiting approval", pending?.Count ?? 0, pending?.Amount ?? 0, "/expenses?status=2"),
                new("vendor-due", "Vendor bills to pay", vendorDue?.Count ?? 0, vendorDue?.Amount ?? 0, "/expenses?status=3"),
                new("reimburse", "Reimbursements to pay", toReimburse?.Count ?? 0, toReimburse?.Amount ?? 0, "/reimbursements?status=3"),
                new("advances", "Advances not settled", openAdvances?.Count ?? 0, openAdvances?.Amount ?? 0, "/advances?status=5"),
            };

            var posted = new[] { InvoiceStatus.Posted, InvoiceStatus.PartiallyPaid, InvoiceStatus.Paid };
            var monthInvoices = invoices.Where(i => posted.Contains(i.Status) && i.InvoiceDate >= monthStart && i.InvoiceDate <= today);
            var monthNotes = notes.Where(n => n.CreditNoteDate >= monthStart && n.CreditNoteDate <= today);
            var spent = new[] { ClaimStatus.Approved, ClaimStatus.PartiallyPaid, ClaimStatus.Paid, ClaimStatus.Settled };
            var monthBills = expenses.Where(e => spent.Contains(e.Status) && e.DocumentDate >= monthStart && e.DocumentDate <= today);

            var outputTax = await monthInvoices.SumAsync(i => i.AdditionTotal, ct) - await monthNotes.SumAsync(n => n.AdditionTotal, ct);
            var tdsReceivable = await monthInvoices.SumAsync(i => i.DeductionTotal, ct) - await monthNotes.SumAsync(n => n.DeductionTotal, ct);
            return new FinanceDashboardDto(
                invoiceTiles, Bucket(d => d <= 0), Bucket(d => d is >= 1 and <= 30), Bucket(d => d is >= 31 and <= 60), Bucket(d => d is >= 61 and <= 90), Bucket(d => d > 90),
                await monthInvoices.SumAsync(i => i.TaxableTotal, ct), await receipts.Where(r => r.ReceiptDate >= monthStart && r.ReceiptDate <= today).SumAsync(r => r.Amount, ct),
                await monthNotes.SumAsync(n => n.TaxableTotal, ct), payables,
                outputTax, await monthBills.SumAsync(e => e.TaxTotal, ct), tdsReceivable, await monthBills.SumAsync(e => e.DeductionTotal, ct));
        }).WithTags("Reports").RequirePermission(Permissions.Reports.View);

        api.MapGet("/dashboard/store", async (PlatformDbContext db, IAccessControl access, TimeProvider clock, CancellationToken ct) =>
        {
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var monthStart = new DateOnly(today.Year, today.Month, 1);
            var warehouses = db.Set<Warehouse>().AsNoTracking();
            if (allowed is not null) warehouses = warehouses.Where(w => allowed.Contains(w.CompanyId));
            var warehouseIds = warehouses.Select(w => w.Id);
            var balances = db.Set<StockBalance>().AsNoTracking().Where(b => warehouseIds.Contains(b.WarehouseId));
            var movements = db.Set<StockMovement>().AsNoTracking().Where(m => warehouseIds.Contains(m.WarehouseId) && m.MovementDate >= monthStart && m.MovementDate <= today);

            var byWarehouse = await balances.Where(b => b.Quantity != 0).GroupBy(b => new { b.WarehouseId, b.Warehouse!.Code, b.Warehouse.Name })
                .Select(g => new WarehouseValueRow(g.Key.WarehouseId, g.Key.Code, g.Key.Name, g.Sum(b => b.Value), g.Select(b => b.MaterialId).Distinct().Count()))
                .ToListAsync(ct);
            var itemsInStock = await balances.Where(b => b.Quantity > 0).Select(b => b.MaterialId).Distinct().CountAsync(ct);

            var low = await db.Set<Material>().AsNoTracking()
                .Where(m => m.ReorderLevel != null && m.IsStockable && m.Status == RecordStatus.Active)
                .Select(m => new { m.Id, m.Code, m.Name, Level = m.ReorderLevel!.Value, OnHand = balances.Where(b => b.MaterialId == m.Id).Sum(b => (decimal?)b.Quantity) ?? 0 })
                .Where(x => x.OnHand < x.Level).OrderBy(x => x.OnHand / x.Level).ToListAsync(ct);

            var month = await movements.GroupBy(m => m.MovementType).Select(g => new { g.Key, Count = g.Select(m => m.SourceDocumentId).Distinct().Count(), Value = g.Sum(m => m.Value) })
                .ToListAsync(ct);
            MovementTile Move(string key, string label, params MovementType[] types)
            {
                var rows = month.Where(m => types.Contains(m.Key)).ToList();
                return new MovementTile(key, label, rows.Sum(r => r.Count), Math.Abs(rows.Sum(r => r.Value)));
            }

            var consumption = await movements.Where(m => m.ProjectId != null && (m.MovementType == MovementType.Issue || m.MovementType == MovementType.ReturnFromProject))
                .GroupBy(m => new { m.ProjectId, m.MaterialId })
                .Select(g => new { g.Key.ProjectId, g.Key.MaterialId, Quantity = -g.Sum(m => m.Quantity), Value = -g.Sum(m => m.Value) })
                .OrderByDescending(x => x.Value).Take(8).ToListAsync(ct);
            var projectIds = consumption.Select(c => c.ProjectId!.Value).Distinct().ToList();
            var materialIds = consumption.Select(c => c.MaterialId).Distinct().ToList();
            var projects = await db.Set<Project>().AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
            var materials = await db.Set<Material>().AsNoTracking().Where(m => materialIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => new { m.Code, m.Name }, ct);

            return new StoreDashboardDto(
                byWarehouse.Sum(w => w.Value), itemsInStock, low.Count,
                [
                    Move("receipts", "Received from vendors", MovementType.Receipt),
                    Move("issues", "Issued to projects", MovementType.Issue),
                    Move("returns", "Returned from projects", MovementType.ReturnFromProject),
                    Move("transfers", "Transferred", MovementType.TransferOut),
                    Move("vendor-returns", "Returned to vendors", MovementType.ReturnToVendor),
                    Move("adjustments", "Adjustments", MovementType.Adjustment),
                ],
                low.Take(10).Select(x => new LowStockRow(x.Id, x.Code, x.Name, x.OnHand, x.Level)).ToList(),
                byWarehouse.OrderByDescending(w => w.Value).ToList(),
                consumption.Select(c => new ConsumptionRow(projects.GetValueOrDefault(c.ProjectId!.Value) ?? "", materials[c.MaterialId].Code, materials[c.MaterialId].Name, c.Quantity, c.Value))
                    .ToList());
        }).WithTags("Reports").RequirePermission(Permissions.Store.View, Permissions.Reports.View);
    }
}
