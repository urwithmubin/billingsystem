using Microsoft.EntityFrameworkCore;
using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Masters.Services;

public sealed record TaxLineInput(int LineNo, decimal TaxableAmount, Guid? TaxCategoryId);

public sealed record AppliedTax(int LineNo, Guid TaxId, string Code, string Name, decimal Rate, decimal BaseAmount, decimal Amount);

public sealed record TaxResult(IReadOnlyList<AppliedTax> Additions, IReadOnlyList<AppliedTax> Deductions)
{
    public decimal TotalAdditions => Additions.Sum(a => a.Amount);
    public decimal TotalDeductions => Deductions.Sum(d => d.Amount);
}

public sealed class TaxCalculationException(string field, string message) : BusinessRuleException(message, field);

/// <summary>
/// Server-side tax engine (PRD section 15). Addition taxes come from each line's tax category, filtered by supply
/// type and applied in sequence. Deductions apply to the document's total taxable amount (line 0). Rates are read
/// once and copied into the result, so documents keep the rate in force when they were posted.
/// </summary>
public sealed class TaxCalculator(PlatformDbContext db)
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>Intra-state when both states are known and equal (case-insensitive); otherwise inter-state.</summary>
    public static SupplyType DetermineSupplyType(string? supplierState, string? placeOfSupplyState) =>
        !string.IsNullOrWhiteSpace(supplierState) && string.Equals(supplierState.Trim(), placeOfSupplyState?.Trim(), StringComparison.OrdinalIgnoreCase)
            ? SupplyType.IntraState
            : SupplyType.InterState;

    public async Task<TaxResult> CalculateAsync(
        DateOnly date, SupplyType supplyType, TaxApplicability usage, IReadOnlyList<TaxLineInput> lines, IReadOnlyList<Guid> deductionIds, CancellationToken ct)
    {
        var categoryIds = lines.Where(l => l.TaxCategoryId is not null).Select(l => l.TaxCategoryId!.Value).Distinct().ToList();
        var categories = await db.Set<TaxCategory>().AsNoTracking()
            .Include(c => c.Components).ThenInclude(c => c.TaxAddition)
            .Where(c => categoryIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var additions = new List<AppliedTax>();
        foreach (var line in lines)
        {
            if (line.TaxCategoryId is not { } categoryId)
            {
                continue;
            }

            if (!categories.TryGetValue(categoryId, out var category))
            {
                throw new TaxCalculationException("taxCategoryId", $"Line {line.LineNo}: unknown tax category.");
            }

            var running = line.TaxableAmount;
            foreach (var tax in category.Components
                         .Where(c => c.SupplyType == SupplyType.Any || c.SupplyType == supplyType)
                         .Select(c => c.TaxAddition!)
                         .Where(t => t.AppliesTo.HasFlag(usage))
                         .OrderBy(t => t.Sequence).ThenBy(t => t.Code))
            {
                EnsureEffective(tax.Code, tax.Status, tax.EffectiveFrom, tax.EffectiveTo, date);
                var basis = tax.OnPreviousTaxes ? running : line.TaxableAmount;
                var amount = Round(basis * tax.Rate / 100m);
                additions.Add(new AppliedTax(line.LineNo, tax.Id, tax.Code, tax.Name, tax.Rate, basis, amount));
                running += amount;
            }
        }

        var deductions = new List<AppliedTax>();
        if (deductionIds.Count > 0)
        {
            var taxable = lines.Sum(l => l.TaxableAmount);
            var rows = await db.Set<TaxDeduction>().AsNoTracking().Where(d => deductionIds.Contains(d.Id)).ToListAsync(ct);
            if (rows.Count != deductionIds.Distinct().Count())
            {
                throw new TaxCalculationException("deductionIds", "Unknown tax deduction.");
            }

            foreach (var d in rows.OrderBy(d => d.Sequence).ThenBy(d => d.Code))
            {
                EnsureEffective(d.Code, d.Status, d.EffectiveFrom, d.EffectiveTo, date);
                if (!d.AppliesTo.HasFlag(usage))
                {
                    throw new TaxCalculationException("deductionIds", $"{d.Code} does not apply to this kind of document.");
                }

                deductions.Add(new AppliedTax(0, d.Id, d.Code, d.Name, d.Rate, taxable, Round(taxable * d.Rate / 100m)));
            }
        }

        return new TaxResult(additions, deductions);
    }

    private static void EnsureEffective(string code, Platform.SharedKernel.Domain.RecordStatus status, DateOnly from, DateOnly? to, DateOnly date)
    {
        if (status != Platform.SharedKernel.Domain.RecordStatus.Active || date < from || (to is { } end && date > end))
        {
            throw new TaxCalculationException("documentDate", $"Tax {code} is not in effect on {date:yyyy-MM-dd}.");
        }
    }
}
