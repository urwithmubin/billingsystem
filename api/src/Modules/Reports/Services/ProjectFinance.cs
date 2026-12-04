using Microsoft.EntityFrameworkCore;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.People.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Store.Domain;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Reports.Services;

public sealed record ProjectFinanceRow(
    Guid ProjectId, string ProjectCode, string ProjectName, string? CustomerName, ProjectStatus Stage, decimal? Budget,
    decimal Revenue, decimal Received, decimal Outstanding, decimal MaterialCost, decimal EmployeeCost, decimal ExpenseCost,
    decimal TotalCost, decimal Profit, decimal? MarginPercent, decimal? BudgetUsedPercent);

public sealed record MonthPoint(string Month, decimal Revenue, decimal MaterialCost, decimal EmployeeCost, decimal ExpenseCost)
{
    public decimal TotalCost => MaterialCost + EmployeeCost + ExpenseCost;
}

/// <summary>
/// Project profitability (PRD sections 23 and 24). Revenue is the pre-tax value of posted invoices less posted credit notes. Cost is
/// material issued to the project (net of returns, at moving-average cost), employee cost from timesheets or
/// allocations, and approved expenses: vendor bills before GST (input credit is recoverable), employee claims
/// in full. Cancelled and unapproved documents are left out.
/// </summary>
public sealed class ProjectFinance(PlatformDbContext db, EmployeeCostCalculator employeeCost)
{
    private static readonly InvoiceStatus[] Posted = [InvoiceStatus.Posted, InvoiceStatus.PartiallyPaid, InvoiceStatus.Paid];
    private static readonly ClaimStatus[] Spent = [ClaimStatus.Approved, ClaimStatus.PartiallyPaid, ClaimStatus.Paid, ClaimStatus.Settled];

    public static readonly DateOnly Beginning = new(2000, 1, 1);

    public async Task<List<ProjectFinanceRow>> ProjectsAsync(DateOnly? from, DateOnly to, Guid? projectId, IReadOnlySet<Guid>? companies, CancellationToken ct)
    {
        var projects = Projects(projectId, companies);
        var list = await projects.Select(p => new { p.Id, p.Code, p.Name, Customer = p.Customer == null ? null : p.Customer.LegalName, p.ProjectStatus, p.BudgetAmount })
            .ToListAsync(ct);
        var ids = list.Select(p => p.Id).ToList();
        var start = from ?? Beginning;

        var revenue = await db.Set<Invoice>().AsNoTracking()
            .Where(i => i.ProjectId != null && ids.Contains(i.ProjectId.Value) && Posted.Contains(i.Status) && i.InvoiceDate >= start && i.InvoiceDate <= to)
            .GroupBy(i => i.ProjectId!.Value)
            .Select(g => new { g.Key, Revenue = g.Sum(i => i.TaxableTotal), Received = g.Sum(i => i.ReceivedAmount), Outstanding = g.Sum(i => i.NetTotal - i.ReceivedAmount - i.CreditedAmount) })
            .ToDictionaryAsync(x => x.Key, ct);
        var credits = await db.Set<CreditNote>().AsNoTracking()
            .Where(n => n.ProjectId != null && ids.Contains(n.ProjectId.Value) && n.Status == CreditNoteStatus.Posted && n.CreditNoteDate >= start && n.CreditNoteDate <= to)
            .GroupBy(n => n.ProjectId!.Value)
            .Select(g => new { g.Key, Value = g.Sum(n => n.TaxableTotal) })
            .ToDictionaryAsync(x => x.Key, x => x.Value, ct);
        var material = await MaterialAsync(ids, start, to).GroupBy(m => m.ProjectId).Select(g => new { g.Key, Value = g.Sum(m => m.Value) }).ToDictionaryAsync(x => x.Key, x => x.Value, ct);
        var expenses = await ExpensesAsync(ids, start, to).GroupBy(e => e.ProjectId).Select(g => new { g.Key, Value = g.Sum(e => e.Cost) }).ToDictionaryAsync(x => x.Key, x => x.Value, ct);
        var employees = (await employeeCost.CalculateAsync(from ?? await EarliestAsync(ct), to, projectId, companies, ct))
            .GroupBy(r => r.ProjectId).ToDictionary(g => g.Key, g => g.Sum(r => r.Cost));

        return list.Select(p =>
        {
            revenue.TryGetValue(p.Id, out var r);
            var mat = material.GetValueOrDefault(p.Id);
            var emp = employees.GetValueOrDefault(p.Id);
            var exp = expenses.GetValueOrDefault(p.Id);
            var cost = mat + emp + exp;
            var rev = (r?.Revenue ?? 0) - credits.GetValueOrDefault(p.Id);
            return new ProjectFinanceRow(p.Id, p.Code, p.Name, p.Customer, p.ProjectStatus, p.BudgetAmount, rev, r?.Received ?? 0, r?.Outstanding ?? 0,
                mat, emp, exp, cost, rev - cost, rev == 0 ? null : Math.Round((rev - cost) * 100 / rev, 1),
                p.BudgetAmount is > 0 ? Math.Round(cost * 100 / p.BudgetAmount.Value, 1) : null);
        }).OrderBy(p => p.ProjectCode).ToList();
    }

    /// <summary>Revenue and cost per calendar month, for the last <paramref name="months"/> months up to <paramref name="to"/>.</summary>
    public async Task<List<MonthPoint>> TrendAsync(int months, DateOnly to, IReadOnlySet<Guid>? companies, CancellationToken ct)
    {
        var first = new DateOnly(to.Year, to.Month, 1).AddMonths(1 - months);
        var ids = await Projects(null, companies).Select(p => p.Id).ToListAsync(ct);
        var invoices = db.Set<Invoice>().AsNoTracking().Where(i => Posted.Contains(i.Status) && i.InvoiceDate >= first && i.InvoiceDate <= to);
        if (companies is not null) invoices = invoices.Where(i => companies.Contains(i.CompanyId));
        var revenue = await invoices.GroupBy(i => new { i.InvoiceDate.Year, i.InvoiceDate.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Value = g.Sum(i => i.TaxableTotal) }).ToListAsync(ct);
        var notes = db.Set<CreditNote>().AsNoTracking().Where(n => n.Status == CreditNoteStatus.Posted && n.CreditNoteDate >= first && n.CreditNoteDate <= to);
        if (companies is not null) notes = notes.Where(n => companies.Contains(n.CompanyId));
        var credits = await notes.GroupBy(n => new { n.CreditNoteDate.Year, n.CreditNoteDate.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Value = g.Sum(n => n.TaxableTotal) }).ToListAsync(ct);
        var material = await MaterialAsync(ids, first, to).GroupBy(m => new { m.Date.Year, m.Date.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Value = g.Sum(m => m.Value) }).ToListAsync(ct);
        var expenses = await ExpensesAsync(ids, first, to).GroupBy(e => new { e.Date.Year, e.Date.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Value = g.Sum(e => e.Cost) }).ToListAsync(ct);

        var points = new List<MonthPoint>();
        for (var month = first; month <= to; month = month.AddMonths(1))
        {
            var end = month.AddMonths(1).AddDays(-1);
            var people = (await employeeCost.CalculateAsync(month, end < to ? end : to, null, companies, ct)).Sum(r => r.Cost);
            points.Add(new MonthPoint($"{month:yyyy-MM}",
                revenue.Where(x => x.Year == month.Year && x.Month == month.Month).Sum(x => x.Value)
                    - credits.Where(x => x.Year == month.Year && x.Month == month.Month).Sum(x => x.Value),
                material.Where(x => x.Year == month.Year && x.Month == month.Month).Sum(x => x.Value),
                people,
                expenses.Where(x => x.Year == month.Year && x.Month == month.Month).Sum(x => x.Value)));
        }

        return points;
    }

    private IQueryable<Project> Projects(Guid? projectId, IReadOnlySet<Guid>? companies)
    {
        var q = db.Set<Project>().AsNoTracking();
        if (companies is not null) q = q.Where(p => companies.Contains(p.CompanyId));
        if (projectId is not null) q = q.Where(p => p.Id == projectId);
        return q;
    }

    private sealed class Amount
    {
        public Guid ProjectId { get; init; }
        public DateOnly Date { get; init; }
        public decimal Value { get; init; }
    }

    private sealed class ExpenseAmount
    {
        public Guid ProjectId { get; init; }
        public DateOnly Date { get; init; }
        public decimal Cost { get; init; }
    }

    /// <summary>Material consumed: issues less returns from project, including reversals of either.</summary>
    private IQueryable<Amount> MaterialAsync(List<Guid> projectIds, DateOnly from, DateOnly to) =>
        db.Set<StockMovement>().AsNoTracking()
            .Where(m => m.ProjectId != null && projectIds.Contains(m.ProjectId.Value) && m.MovementDate >= from && m.MovementDate <= to
                && (m.MovementType == MovementType.Issue || m.MovementType == MovementType.ReturnFromProject
                    || (m.MovementType == MovementType.Reversal && (m.SourceDocumentType == "ISS" || m.SourceDocumentType == "RTN"))))
            .Select(m => new Amount { ProjectId = m.ProjectId!.Value, Date = m.MovementDate, Value = -m.Value });

    private IQueryable<ExpenseAmount> ExpensesAsync(List<Guid> projectIds, DateOnly from, DateOnly to) =>
        db.Set<Expense>().AsNoTracking()
            .Where(e => e.ProjectId != null && projectIds.Contains(e.ProjectId.Value) && Spent.Contains(e.Status) && e.DocumentDate >= from && e.DocumentDate <= to)
            .Select(e => new ExpenseAmount { ProjectId = e.ProjectId!.Value, Date = e.DocumentDate, Cost = e.PayeeType == PayeeType.Vendor ? e.TaxableTotal : e.GrossTotal });

    private async Task<DateOnly> EarliestAsync(CancellationToken ct)
    {
        var allocation = await db.Set<Platform.Modules.People.Domain.ProjectAllocation>().MinAsync(a => (DateOnly?)a.FromDate, ct);
        var timesheet = await db.Set<Platform.Modules.People.Domain.TimesheetEntry>().MinAsync(t => (DateOnly?)t.WorkDate, ct);
        return new[] { allocation, timesheet }.Where(d => d != null).Select(d => d!.Value).DefaultIfEmpty(DateOnly.FromDateTime(DateTime.UtcNow)).Min();
    }
}
