using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Core.Services;

/// <summary>
/// Resolves the company, branch and financial year a transaction belongs to, for document numbers and
/// period checks. Posting into a closed financial year is refused (PRD section 39).
/// </summary>
public sealed class DocumentPeriods(PlatformDbContext db)
{
    public async Task<NumberingContext> ContextAsync(
        Guid companyId, Guid? branchId, DateOnly date, string? projectCode = null, string? customerCode = null, CancellationToken ct = default)
    {
        var companyCode = await db.Set<Company>().Where(c => c.Id == companyId).Select(c => c.Code).SingleOrDefaultAsync(ct)
            ?? throw new BusinessRuleException("Unknown company.", "companyId");
        var branchCode = branchId is null ? null
            : await db.Set<Branch>().Where(b => b.Id == branchId && b.CompanyId == companyId).Select(b => b.Code).SingleOrDefaultAsync(ct);
        var year = await FinancialYearAsync(companyId, date, ct);
        if (year is { IsClosed: true })
        {
            throw new BusinessRuleException($"Financial year {year.Code} is closed.", "documentDate");
        }

        return new NumberingContext(date, companyId, companyCode, branchCode, year?.Code, projectCode, customerCode);
    }

    public async Task EnsureOpenAsync(Guid companyId, DateOnly date, CancellationToken ct = default)
    {
        if (await FinancialYearAsync(companyId, date, ct) is { IsClosed: true } year)
        {
            throw new BusinessRuleException($"Financial year {year.Code} is closed.", "documentDate");
        }
    }

    private Task<FinancialYear?> FinancialYearAsync(Guid companyId, DateOnly date, CancellationToken ct) =>
        db.Set<FinancialYear>().AsNoTracking()
            .Where(y => y.CompanyId == companyId && y.StartDate <= date && y.EndDate >= date)
            .FirstOrDefaultAsync(ct);
}
