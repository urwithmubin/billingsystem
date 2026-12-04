using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Masters.Services;

/// <summary>Standard units, India GST taxes and TDS deductions for a new tenant. Tenants can edit or deactivate all of them.</summary>
public sealed class MastersTenantSeed(PlatformDbContext db) : ITenantSeed
{
    private static readonly DateOnly Since = new(2017, 7, 1);

    public Task SeedAsync(CancellationToken ct)
    {
        var units = new Dictionary<string, Uom>();
        foreach (var (code, name, decimals) in new (string, string, short)[]
                 {
                     ("PCS", "Piece", 0), ("NOS", "Number", 0), ("BOX", "Box", 0), ("SET", "Set", 0), ("KG", "Kilogram", 3), ("GRAM", "Gram", 3),
                     ("MTR", "Meter", 3), ("SQM", "Square meter", 3), ("LTR", "Litre", 3), ("HRS", "Hour", 2), ("DAY", "Day", 2), ("MONTH", "Month", 2), ("LS", "Lump sum", 0),
                 })
        {
            var uom = new Uom { Code = code, Name = name, DecimalPlaces = decimals };
            units[code] = uom;
            db.Add(uom);
        }

        db.Add(new UomConversion { FromUomId = units["KG"].Id, ToUomId = units["GRAM"].Id, Factor = 1000 });

        var exempt = new TaxCategory { Code = "GST0", Name = "GST exempt / nil rated" };
        db.Add(exempt);
        foreach (var rate in new[] { 5m, 12m, 18m, 28m })
        {
            var half = rate / 2;
            var cgst = new TaxAddition { Code = $"CGST{half:0.##}", Name = $"CGST {half:0.##}%", Rate = half, EffectiveFrom = Since, Sequence = 10 };
            var sgst = new TaxAddition { Code = $"SGST{half:0.##}", Name = $"SGST {half:0.##}%", Rate = half, EffectiveFrom = Since, Sequence = 20 };
            var igst = new TaxAddition { Code = $"IGST{rate:0.##}", Name = $"IGST {rate:0.##}%", Rate = rate, EffectiveFrom = Since, Sequence = 10 };
            db.AddRange(cgst, sgst, igst);

            var category = new TaxCategory { Code = $"GST{rate:0.##}", Name = $"GST {rate:0.##}%" };
            db.Add(category);
            db.AddRange(
                new TaxCategoryComponent { TaxCategoryId = category.Id, TaxAdditionId = cgst.Id, SupplyType = SupplyType.IntraState },
                new TaxCategoryComponent { TaxCategoryId = category.Id, TaxAdditionId = sgst.Id, SupplyType = SupplyType.IntraState },
                new TaxCategoryComponent { TaxCategoryId = category.Id, TaxAdditionId = igst.Id, SupplyType = SupplyType.InterState });
        }

        foreach (var (code, name, section, rate) in new[]
                 {
                     ("TDS194C1", "TDS contractor (individual/HUF) 1%", "194C", 1m),
                     ("TDS194C2", "TDS contractor (others) 2%", "194C", 2m),
                     ("TDS194J2", "TDS technical services 2%", "194J", 2m),
                     ("TDS194J10", "TDS professional services 10%", "194J", 10m),
                     ("TDS194I2", "TDS rent of plant and machinery 2%", "194I", 2m),
                     ("TDS194I10", "TDS rent of land and building 10%", "194I", 10m),
                 })
        {
            db.Add(new TaxDeduction { Code = code, Name = name, Section = section, Rate = rate, EffectiveFrom = new DateOnly(2020, 4, 1) });
        }

        return Task.CompletedTask;
    }
}
