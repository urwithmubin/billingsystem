using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Finance.Services;
using Platform.Modules.Sales.Domain;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Finance.Endpoints;

/// <param name="Unposted">Documents dated in the year that are not in the books yet, by kind.</param>
public sealed record YearDto(Guid Id, Guid CompanyId, string CompanyName, string Code, DateOnly StartDate, DateOnly EndDate, bool IsClosed, decimal NetProfit,
    int DraftVouchers, int UnpostedInvoices, int UnapprovedExpenses);

public sealed record YearActionRequest(string? Remarks);

/// <summary>
/// Closing a financial year stops every module from posting to it or cancelling in it (<see cref="Core.Services.DocumentPeriods"/>).
/// Balances carry forward by themselves, so closing posts nothing and can be undone.
/// </summary>
internal static class YearEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/finance/years").WithTags("Finance");

        group.MapGet("/", async (PlatformDbContext db, IAccessControl access, FinancialStatements statements, CancellationToken ct) =>
        {
            var q = db.Set<FinancialYear>().AsNoTracking().Include(y => y.Company).AsQueryable();
            if (await access.AllowedCompanyIdsAsync(ct) is { } allowed) q = q.Where(y => allowed.Contains(y.CompanyId));
            var result = new List<YearDto>();
            foreach (var y in await q.OrderBy(y => y.Company!.LegalName).ThenByDescending(y => y.StartDate).Take(50).ToListAsync(ct)) result.Add(await ToDtoAsync(db, statements, y, ct));
            return result;
        }).RequirePermission(Permissions.Finance.View, Permissions.Finance.AccountsManage);

        group.MapPost("/{id:guid}/close", (Guid id, YearActionRequest r, PlatformDbContext db, IAccessControl access, IAuditLog audit, TimeProvider clock, FinancialStatements statements, CancellationToken ct) =>
            SetAsync(id, true, r, db, access, audit, clock, statements, ct)).RequirePermission(Permissions.Finance.AccountsManage);

        group.MapPost("/{id:guid}/reopen", (Guid id, YearActionRequest r, PlatformDbContext db, IAccessControl access, IAuditLog audit, TimeProvider clock, FinancialStatements statements, CancellationToken ct) =>
            SetAsync(id, false, r, db, access, audit, clock, statements, ct)).RequirePermission(Permissions.Finance.AccountsManage);
    }

    private static async Task<IResult> SetAsync(Guid id, bool closed, YearActionRequest r, PlatformDbContext db, IAccessControl access, IAuditLog audit, TimeProvider clock,
        FinancialStatements statements, CancellationToken ct)
    {
        var year = await db.Set<FinancialYear>().Include(y => y.Company).SingleOrDefaultAsync(y => y.Id == id, ct);
        if (year is null || !await access.CanAccessCompanyAsync(year.CompanyId, ct)) return Results.NotFound();
        if (year.IsClosed == closed) throw new BusinessRuleException($"Financial year {year.Code} is already {(closed ? "closed" : "open")}.");
        if (closed)
        {
            if (year.EndDate >= DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)) throw new BusinessRuleException($"Financial year {year.Code} has not ended yet.");
            if (await db.Set<JournalVoucher>().AnyAsync(v => v.CompanyId == year.CompanyId && v.Status == VoucherStatus.Draft && v.VoucherDate >= year.StartDate && v.VoucherDate <= year.EndDate, ct))
                throw new BusinessRuleException("Post or delete the draft vouchers of this year first.");
            if (await db.Set<FinancialYear>().AnyAsync(y => y.CompanyId == year.CompanyId && y.EndDate < year.StartDate && !y.IsClosed, ct))
                throw new BusinessRuleException("Close the earlier years first.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(r.Remarks)) throw new BusinessRuleException("Give a reason for reopening the year.", "remarks");
            if (await db.Set<FinancialYear>().AnyAsync(y => y.CompanyId == year.CompanyId && y.StartDate > year.EndDate && y.IsClosed, ct))
                throw new BusinessRuleException("Reopen the later years first.");
        }

        year.IsClosed = closed;
        audit.Record("FinancialYear", year.Id, closed ? "CLOSE" : "REOPEN", string.IsNullOrWhiteSpace(r.Remarks) ? null : r.Remarks.Trim());
        await db.SaveChangesAsync(ct);
        return Results.Ok(await ToDtoAsync(db, statements, year, ct));
    }

    private static async Task<YearDto> ToDtoAsync(PlatformDbContext db, FinancialStatements statements, FinancialYear y, CancellationToken ct) => new(
        y.Id, y.CompanyId, y.Company!.LegalName, y.Code, y.StartDate, y.EndDate, y.IsClosed, await statements.NetProfitAsync(y.CompanyId, y.StartDate, y.EndDate, ct),
        await db.Set<JournalVoucher>().CountAsync(v => v.CompanyId == y.CompanyId && v.Status == VoucherStatus.Draft && v.VoucherDate >= y.StartDate && v.VoucherDate <= y.EndDate, ct),
        await db.Set<Invoice>().CountAsync(i => i.CompanyId == y.CompanyId && (i.Status == InvoiceStatus.Draft || i.Status == InvoiceStatus.Submitted || i.Status == InvoiceStatus.Approved)
            && i.InvoiceDate >= y.StartDate && i.InvoiceDate <= y.EndDate, ct),
        await db.Set<Expense>().CountAsync(e => e.CompanyId == y.CompanyId && (e.Status == ClaimStatus.Draft || e.Status == ClaimStatus.Submitted)
            && e.DocumentDate >= y.StartDate && e.DocumentDate <= y.EndDate, ct));
}
