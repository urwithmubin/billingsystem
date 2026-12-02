using Microsoft.EntityFrameworkCore;
using Platform.Modules.Masters.Domain;
using Platform.Modules.People.Domain;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.People.Services;

public sealed record EmployeeCostRow(
    Guid ProjectId, string ProjectCode, Guid EmployeeId, string EmployeeCode, string EmployeeName, CostMethod Method,
    decimal Hours, decimal AllocatedDays, decimal Cost);

/// <summary>
/// Project employee cost (PRD section 21). Timesheet employees cost hours × the hourly rate in force on each day.
/// Allocation employees cost monthly cost × allocation % × the share of each month they were allocated.
/// </summary>
public sealed class EmployeeCostCalculator(PlatformDbContext db)
{
    public async Task<List<EmployeeCostRow>> CalculateAsync(DateOnly from, DateOnly to, Guid? projectId, IReadOnlySet<Guid>? companies, CancellationToken ct)
    {
        var employees = await db.Set<Employee>().AsNoTracking().Include(e => e.CostRates).ToDictionaryAsync(e => e.Id, ct);
        var projects = db.Set<Project>().AsNoTracking().AsQueryable();
        if (companies is not null) projects = projects.Where(p => companies.Contains(p.CompanyId));
        if (projectId is not null) projects = projects.Where(p => p.Id == projectId);
        var projectCodes = await projects.ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var projectIds = projectCodes.Keys.ToList();

        var rows = new Dictionary<(Guid Project, Guid Employee), (decimal Hours, decimal Days, decimal Cost)>();
        void Add(Guid project, Guid employee, decimal hours, decimal days, decimal cost)
        {
            rows.TryGetValue((project, employee), out var r);
            rows[(project, employee)] = (r.Hours + hours, r.Days + days, r.Cost + cost);
        }

        var entries = await db.Set<TimesheetEntry>().AsNoTracking()
            .Where(t => projectIds.Contains(t.ProjectId) && t.WorkDate >= from && t.WorkDate <= to).ToListAsync(ct);
        foreach (var t in entries)
        {
            var employee = employees[t.EmployeeId];
            var cost = employee.CostMethod == CostMethod.Timesheet ? t.Hours * (RateOn(employee, t.WorkDate)?.HourlyCost ?? 0) : 0;
            Add(t.ProjectId, t.EmployeeId, t.Hours, 0, cost);
        }

        var allocations = await db.Set<ProjectAllocation>().AsNoTracking()
            .Where(a => projectIds.Contains(a.ProjectId) && a.FromDate <= to && (a.ToDate == null || a.ToDate >= from)).ToListAsync(ct);
        foreach (var a in allocations)
        {
            var employee = employees[a.EmployeeId];
            if (employee.CostMethod != CostMethod.Allocation) continue;
            var start = Max(a.FromDate, from);
            var end = Min(a.ToDate ?? to, to);
            for (var month = new DateOnly(start.Year, start.Month, 1); month <= end; month = month.AddMonths(1))
            {
                var segmentStart = Max(start, month);
                var segmentEnd = Min(end, month.AddMonths(1).AddDays(-1));
                var days = segmentEnd.DayNumber - segmentStart.DayNumber + 1;
                var monthly = RateOn(employee, segmentStart)?.MonthlyCost ?? 0;
                var cost = monthly * a.AllocationPercent / 100m * days / DateTime.DaysInMonth(month.Year, month.Month);
                Add(a.ProjectId, a.EmployeeId, 0, days * a.AllocationPercent / 100m, cost);
            }
        }

        return rows.Select(r =>
        {
            var e = employees[r.Key.Employee];
            return new EmployeeCostRow(r.Key.Project, projectCodes[r.Key.Project], e.Id, e.Code, e.Name, e.CostMethod,
                r.Value.Hours, Math.Round(r.Value.Days, 2), Math.Round(r.Value.Cost, 2, MidpointRounding.AwayFromZero));
        }).OrderBy(r => r.ProjectCode).ThenBy(r => r.EmployeeCode).ToList();
    }

    public static EmployeeCostRate? RateOn(Employee employee, DateOnly date) =>
        employee.CostRates.Where(r => r.EffectiveFrom <= date).MaxBy(r => r.EffectiveFrom);

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
