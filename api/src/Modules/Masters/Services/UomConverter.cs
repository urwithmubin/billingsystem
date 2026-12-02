using Microsoft.EntityFrameworkCore;
using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Masters.Services;

public sealed class UomConversionException(string message) : BusinessRuleException(message, "uomId");

/// <summary>Converts a material quantity to its base unit (PRD section 12) using material-specific, then global, conversions.</summary>
public sealed class UomConverter(PlatformDbContext db)
{
    public async Task<decimal> ToBaseAsync(Guid materialId, Guid uomId, decimal quantity, CancellationToken ct)
    {
        var baseUomId = await db.Set<Material>().Where(m => m.Id == materialId).Select(m => (Guid?)m.BaseUomId).SingleOrDefaultAsync(ct)
            ?? throw new UomConversionException("Unknown material.");
        if (uomId == baseUomId)
        {
            return quantity;
        }

        var candidates = await db.Set<UomConversion>().AsNoTracking()
            .Where(c => (c.MaterialId == materialId || c.MaterialId == null) &&
                        ((c.FromUomId == uomId && c.ToUomId == baseUomId) || (c.FromUomId == baseUomId && c.ToUomId == uomId)))
            .ToListAsync(ct);

        var best = candidates.OrderByDescending(c => c.MaterialId.HasValue).ThenByDescending(c => c.FromUomId == uomId).FirstOrDefault()
            ?? throw new UomConversionException("No conversion from this unit to the material's base unit.");

        return best.FromUomId == uomId ? quantity * best.Factor : Math.Round(quantity / best.Factor, 6);
    }
}
