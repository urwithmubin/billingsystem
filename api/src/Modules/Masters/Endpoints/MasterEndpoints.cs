using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Masters.Endpoints;

internal static class MasterEndpoints
{
    private const string View = Permissions.Masters.View, Manage = Permissions.Masters.Manage;

    public static void Map(IEndpointRouteBuilder api)
    {
        MapUoms(api);
        MapTaxes(api);
        MapParties(api);
        MapMaterials(api);
        MapServices(api);
        MapProjects(api);
    }

    private static Guid? QueryGuid(HttpRequest http, string name) => Guid.TryParse(http.Query[name], out var id) ? id : null;

    private static void ApplyAddress(Address target, AddressModel? source)
    {
        target.Line1 = source?.Line1?.Trim();
        target.Line2 = source?.Line2?.Trim();
        target.City = source?.City?.Trim();
        target.State = source?.State?.Trim();
        target.PostalCode = source?.PostalCode?.Trim();
        target.Country = source?.Country?.Trim().ToUpperInvariant();
    }

    private static async Task<bool> Exists<T>(PlatformDbContext db, Guid? id, CancellationToken ct) where T : Entity =>
        id is null || await db.Set<T>().AnyAsync(e => e.Id == id, ct);

    // ---------- UOM ----------

    private static void MapUoms(IEndpointRouteBuilder api)
    {
        api.MapCrud("/uoms", "UOM", new CrudSpec<Uom, UomDto, UomRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = u => new UomDto(u.Id, u.Code, u.Name, u.DecimalPlaces, u.Status, u.RowVersion),
            Create = r => new Uom { Name = r.Name },
            Apply = (u, r) => { u.Name = r.Name.Trim(); u.DecimalPlaces = r.DecimalPlaces; u.Status = r.Status ?? u.Status; },
            Validate = (r, _, _, _) => Task.FromResult(new Validator().Required("name", r.Name, 100)
                .Must(r.DecimalPlaces is >= 0 and <= 6, "decimalPlaces", "Must be between 0 and 6.")),
            SearchOn = [u => u.Code, u => u.Name],
        });

        var conversions = api.MapGroup("/uom-conversions").WithTags("UOM");
        conversions.MapGet("/", async (Guid? materialId, PlatformDbContext db, CancellationToken ct) =>
            await db.Set<UomConversion>().AsNoTracking()
                .Where(c => materialId == null ? c.MaterialId == null : c.MaterialId == materialId)
                .OrderBy(c => c.FromUom!.Code)
                .Select(c => new ConversionDto(c.Id, c.MaterialId, c.FromUomId, c.FromUom!.Code, c.ToUomId, c.ToUom!.Code, c.Factor))
                .ToListAsync(ct)).RequirePermission(View, Manage);

        conversions.MapPost("/", async (ConversionRequest r, PlatformDbContext db, CancellationToken ct) =>
        {
            var v = new Validator()
                .Must(r.Factor > 0, "factor", "Must be greater than zero.")
                .Must(r.FromUomId != r.ToUomId, "toUomId", "Pick two different units.");
            if (!await Exists<Uom>(db, r.FromUomId, ct)) v.Add("fromUomId", "Unknown unit.");
            if (!await Exists<Uom>(db, r.ToUomId, ct)) v.Add("toUomId", "Unknown unit.");
            if (r.MaterialId is { } materialId)
            {
                var material = await db.Set<Material>().AsNoTracking().SingleOrDefaultAsync(m => m.Id == materialId, ct);
                if (material is null) v.Add("materialId", "Unknown material.");
                else if (material.BaseUomId != r.ToUomId) v.Add("toUomId", "A material conversion must convert to the material's base unit.");
            }

            if (await db.Set<UomConversion>().AnyAsync(c => c.MaterialId == r.MaterialId && c.FromUomId == r.FromUomId && c.ToUomId == r.ToUomId, ct))
            {
                v.Add("fromUomId", "This conversion already exists.");
            }

            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            var conversion = new UomConversion { MaterialId = r.MaterialId, FromUomId = r.FromUomId, ToUomId = r.ToUomId, Factor = r.Factor };
            db.Add(conversion);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/uom-conversions/{conversion.Id}", conversion.Id);
        }).RequirePermission(Manage);

        conversions.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, CancellationToken ct) =>
        {
            var conversion = await db.Set<UomConversion>().SingleOrDefaultAsync(c => c.Id == id, ct);
            if (conversion is null) return Results.NotFound();
            db.Remove(conversion);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Manage);
    }

    // ---------- Taxes ----------

    private static Validator ValidateRate(Validator v, decimal rate, DateOnly from, DateOnly? to) => v
        .Must(rate is >= 0 and <= 100, "rate", "Must be between 0 and 100.")
        .Must(to is null || to >= from, "effectiveTo", "Must be on or after the effective-from date.");

    private static void MapTaxes(IEndpointRouteBuilder api)
    {
        api.MapCrud("/tax-additions", "Taxes", new CrudSpec<TaxAddition, TaxAdditionDto, TaxAdditionRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = t => new TaxAdditionDto(t.Id, t.Code, t.Name, t.Rate, t.EffectiveFrom, t.EffectiveTo, t.AppliesTo, t.Sequence, t.OnPreviousTaxes, t.Status, t.RowVersion),
            Create = r => new TaxAddition { Name = r.Name },
            Apply = (t, r) =>
            {
                t.Name = r.Name.Trim(); t.Rate = r.Rate; t.EffectiveFrom = r.EffectiveFrom; t.EffectiveTo = r.EffectiveTo;
                t.AppliesTo = r.AppliesTo ?? t.AppliesTo; t.Sequence = r.Sequence ?? t.Sequence; t.OnPreviousTaxes = r.OnPreviousTaxes; t.Status = r.Status ?? t.Status;
            },
            Validate = (r, _, _, _) => Task.FromResult(ValidateRate(new Validator().Required("name", r.Name, 100), r.Rate, r.EffectiveFrom, r.EffectiveTo)),
            SearchOn = [t => t.Code, t => t.Name],
        });

        api.MapCrud("/tax-deductions", "Taxes", new CrudSpec<TaxDeduction, TaxDeductionDto, TaxDeductionRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = t => new TaxDeductionDto(t.Id, t.Code, t.Name, t.Rate, t.EffectiveFrom, t.EffectiveTo, t.AppliesTo, t.Section, t.Sequence, t.Status, t.RowVersion),
            Create = r => new TaxDeduction { Name = r.Name },
            Apply = (t, r) =>
            {
                t.Name = r.Name.Trim(); t.Rate = r.Rate; t.EffectiveFrom = r.EffectiveFrom; t.EffectiveTo = r.EffectiveTo;
                t.AppliesTo = r.AppliesTo ?? t.AppliesTo; t.Section = r.Section?.Trim(); t.Sequence = r.Sequence ?? t.Sequence; t.Status = r.Status ?? t.Status;
            },
            Validate = (r, _, _, _) => Task.FromResult(ValidateRate(new Validator().Required("name", r.Name, 100), r.Rate, r.EffectiveFrom, r.EffectiveTo)),
            SearchOn = [t => t.Code, t => t.Name, t => t.Section],
        });

        api.MapCrud("/tax-categories", "Taxes", new CrudSpec<TaxCategory, TaxCategoryDto, TaxCategoryRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = t => new TaxCategoryDto(t.Id, t.Code, t.Name,
                t.Components.Select(c => new TaxComponentModel(c.TaxAdditionId, c.SupplyType, c.TaxAddition!.Code, c.TaxAddition.Rate)).ToList(), t.Status, t.RowVersion),
            Create = r => new TaxCategory { Name = r.Name },
            Apply = (t, r) => { t.Name = r.Name.Trim(); t.Status = r.Status ?? t.Status; },
            Include = q => q.Include(t => t.Components),
            Validate = async (r, _, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name, 100);
                var ids = (r.Components ?? []).Select(c => c.TaxAdditionId).Distinct().ToList();
                if (await db.Set<TaxAddition>().CountAsync(t => ids.Contains(t.Id), ct) != ids.Count) v.Add("components", "Unknown tax.");
                return v;
            },
            AfterApply = (t, r, db, _) =>
            {
                db.RemoveRange(t.Components);
                t.Components.Clear();
                foreach (var c in (r.Components ?? []).DistinctBy(c => (c.TaxAdditionId, c.SupplyType)))
                {
                    var component = new TaxCategoryComponent { TaxCategoryId = t.Id, TaxAdditionId = c.TaxAdditionId, SupplyType = c.SupplyType };
                    db.Add(component);
                }

                return Task.CompletedTask;
            },
            SearchOn = [t => t.Code, t => t.Name],
        });
    }

    // ---------- Customers and vendors ----------

    private static async Task<Validator> ValidateParty(string? legalName, string? email, Guid? deductionId, PlatformDbContext db, CancellationToken ct)
    {
        var v = new Validator().Required("legalName", legalName).MaxLength("email", email, 254)
            .Must(email is null or "" || email.Contains('@'), "email", "Enter a valid email.");
        if (!await Exists<TaxDeduction>(db, deductionId, ct)) v.Add("defaultTaxDeductionId", "Unknown deduction.");
        return v;
    }

    private static void MapParties(IEndpointRouteBuilder api)
    {
        api.MapCrud("/customers", "Customers", new CrudSpec<Customer, CustomerDto, CustomerRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Import = MasterImports.Customers,
            Project = c => new CustomerDto(c.Id, c.Code, c.LegalName, c.TradeName, c.Category, c.TaxRegistrationNo, c.Pan,
                new AddressModel(c.BillingAddress.Line1, c.BillingAddress.Line2, c.BillingAddress.City, c.BillingAddress.State, c.BillingAddress.PostalCode, c.BillingAddress.Country),
                new AddressModel(c.ShippingAddress.Line1, c.ShippingAddress.Line2, c.ShippingAddress.City, c.ShippingAddress.State, c.ShippingAddress.PostalCode, c.ShippingAddress.Country),
                c.ContactName, c.Email, c.Phone, c.PaymentTermsDays, c.CreditLimit, c.CurrencyId, c.DefaultTaxDeductionId, c.Status, c.RowVersion, c.RequiresPurchaseOrder),
            Create = r => new Customer { LegalName = r.LegalName },
            Apply = (c, r) =>
            {
                c.LegalName = r.LegalName.Trim(); c.TradeName = r.TradeName?.Trim(); c.Category = r.Category?.Trim();
                c.TaxRegistrationNo = r.TaxRegistrationNo?.Trim().ToUpperInvariant(); c.Pan = r.Pan?.Trim().ToUpperInvariant();
                ApplyAddress(c.BillingAddress, r.BillingAddress); ApplyAddress(c.ShippingAddress, r.ShippingAddress ?? r.BillingAddress);
                c.ContactName = r.ContactName?.Trim(); c.Email = r.Email?.Trim(); c.Phone = r.Phone?.Trim();
                c.PaymentTermsDays = r.PaymentTermsDays ?? c.PaymentTermsDays; c.CreditLimit = r.CreditLimit; c.CurrencyId = r.CurrencyId;
                c.RequiresPurchaseOrder = r.RequiresPurchaseOrder ?? c.RequiresPurchaseOrder;
                c.DefaultTaxDeductionId = r.DefaultTaxDeductionId; c.Status = r.Status ?? c.Status;
            },
            Validate = async (r, _, db, ct) =>
            {
                var v = await ValidateParty(r.LegalName, r.Email, r.DefaultTaxDeductionId, db, ct);
                v.Must(r.PaymentTermsDays is null or >= 0 and <= 365, "paymentTermsDays", "Must be between 0 and 365.")
                    .Must(r.CreditLimit is null or >= 0, "creditLimit", "Cannot be negative.");
                if (!await Exists<Currency>(db, r.CurrencyId, ct)) v.Add("currencyId", "Unknown currency.");
                return v;
            },
            SearchOn = [c => c.Code, c => c.LegalName, c => c.TradeName, c => c.TaxRegistrationNo],
        });

        api.MapCrud("/vendors", "Vendors", new CrudSpec<Vendor, VendorDto, VendorRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Import = MasterImports.Vendors,
            Project = c => new VendorDto(c.Id, c.Code, c.LegalName, c.TradeName, c.VendorType, c.TaxRegistrationNo, c.Pan,
                new AddressModel(c.Address.Line1, c.Address.Line2, c.Address.City, c.Address.State, c.Address.PostalCode, c.Address.Country),
                c.ContactName, c.Email, c.Phone, c.PaymentTermsDays, c.BankAccountName, c.BankAccountNo, c.BankIfsc, c.BankName, c.DefaultTaxDeductionId,
                c.Documents.OrderBy(d => d.ExpiryDate).Select(d => new VendorDocumentModel(d.DocumentType, d.DocumentNo, d.ExpiryDate)).ToList(), c.Status, c.RowVersion),
            Create = r => new Vendor { LegalName = r.LegalName },
            Apply = (c, r) =>
            {
                c.LegalName = r.LegalName.Trim(); c.TradeName = r.TradeName?.Trim(); c.VendorType = r.VendorType ?? c.VendorType;
                c.TaxRegistrationNo = r.TaxRegistrationNo?.Trim().ToUpperInvariant(); c.Pan = r.Pan?.Trim().ToUpperInvariant();
                ApplyAddress(c.Address, r.Address);
                c.ContactName = r.ContactName?.Trim(); c.Email = r.Email?.Trim(); c.Phone = r.Phone?.Trim();
                c.PaymentTermsDays = r.PaymentTermsDays ?? c.PaymentTermsDays;
                c.BankAccountName = r.BankAccountName?.Trim(); c.BankAccountNo = r.BankAccountNo?.Trim(); c.BankIfsc = r.BankIfsc?.Trim().ToUpperInvariant(); c.BankName = r.BankName?.Trim();
                c.DefaultTaxDeductionId = r.DefaultTaxDeductionId; c.Status = r.Status ?? c.Status;
            },
            Include = q => q.Include(v => v.Documents),
            Validate = async (r, _, db, ct) =>
            {
                var v = await ValidateParty(r.LegalName, r.Email, r.DefaultTaxDeductionId, db, ct);
                foreach (var d in r.Documents ?? []) v.Required("documents", d.DocumentType, 50);
                return v;
            },
            AfterApply = (vendor, r, db, _) =>
            {
                db.RemoveRange(vendor.Documents);
                vendor.Documents.Clear();
                foreach (var d in r.Documents ?? [])
                {
                    db.Add(new VendorDocument { VendorId = vendor.Id, DocumentType = d.DocumentType.Trim(), DocumentNo = d.DocumentNo?.Trim(), ExpiryDate = d.ExpiryDate });
                }

                return Task.CompletedTask;
            },
            SearchOn = [c => c.Code, c => c.LegalName, c => c.TradeName, c => c.TaxRegistrationNo],
        });

        api.MapGet("/vendor-documents/expiring", async (int? days, PlatformDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var until = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(days ?? 30);
            return await db.Set<VendorDocument>().AsNoTracking()
                .Where(d => d.ExpiryDate != null && d.ExpiryDate <= until)
                .Join(db.Set<Vendor>(), d => d.VendorId, v => v.Id, (d, v) => new { v.Id, v.Code, v.LegalName, d.DocumentType, d.DocumentNo, d.ExpiryDate })
                .OrderBy(x => x.ExpiryDate)
                .ToListAsync(ct);
        }).WithTags("Vendors").RequirePermission(View, Manage);
    }

    // ---------- Materials ----------

    private static void MapMaterials(IEndpointRouteBuilder api)
    {
        api.MapCrud("/material-types", "Materials", new CrudSpec<MaterialType, NamedDto, NamedRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = t => new NamedDto(t.Id, t.Code, t.Name, null, null, t.Status, t.RowVersion),
            Create = r => new MaterialType { Name = r.Name },
            Apply = (t, r) => { t.Name = r.Name.Trim(); t.Status = r.Status ?? t.Status; },
            Validate = (r, _, _, _) => Task.FromResult(new Validator().Required("name", r.Name, 100)),
            SearchOn = [t => t.Code, t => t.Name],
        });

        api.MapCrud("/material-subtypes", "Materials", new CrudSpec<MaterialSubtype, NamedDto, NamedRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = t => new NamedDto(t.Id, t.Code, t.Name, t.MaterialTypeId, t.MaterialType!.Name, t.Status, t.RowVersion),
            Create = r => new MaterialSubtype { Name = r.Name },
            Apply = (t, r) => { t.Name = r.Name.Trim(); t.MaterialTypeId = r.ParentId!.Value; t.Status = r.Status ?? t.Status; },
            Validate = async (r, _, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name, 100);
                if (r.ParentId is null || !await Exists<MaterialType>(db, r.ParentId, ct)) v.Add("parentId", "Pick a material type.");
                return v;
            },
            Filter = (q, http) => QueryGuid(http, "parentId") is { } id ? q.Where(t => t.MaterialTypeId == id) : q,
            SearchOn = [t => t.Code, t => t.Name],
        });

        api.MapCrud("/brands", "Materials", new CrudSpec<Brand, BrandDto, BrandRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = b => new BrandDto(b.Id, b.Code, b.Name, b.Manufacturer, b.Country, b.Status, b.RowVersion),
            Create = r => new Brand { Name = r.Name },
            Apply = (b, r) => { b.Name = r.Name.Trim(); b.Manufacturer = r.Manufacturer?.Trim(); b.Country = r.Country?.Trim().ToUpperInvariant(); b.Status = r.Status ?? b.Status; },
            Validate = (r, _, _, _) => Task.FromResult(new Validator().Required("name", r.Name, 100)
                .Must(r.Country is null or "" || r.Country.Trim().Length == 2, "country", "Use a 2-letter ISO country code.")),
            SearchOn = [b => b.Code, b => b.Name, b => b.Manufacturer],
        });

        api.MapCrud("/materials", "Materials", new CrudSpec<Material, MaterialDto, MaterialRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Import = MasterImports.Materials,
            Project = m => new MaterialDto(m.Id, m.Code, m.Name, m.Description, m.MaterialSubtype!.MaterialTypeId, m.MaterialSubtype.MaterialType!.Name,
                m.MaterialSubtypeId, m.MaterialSubtype.Name, m.BaseUomId, m.BaseUom!.Code, m.HsnCode, m.TaxCategoryId, m.TaxCategory!.Name,
                m.IsStockable, m.CanPurchase, m.CanSell, m.CanIssue, m.ReorderLevel, m.StandardRate,
                m.Brands.Select(b => new MaterialBrandModel(b.BrandId, b.IsPreferred, b.Brand!.Name)).ToList(), m.Status, m.RowVersion),
            Create = r => new Material { Name = r.Name },
            Apply = (m, r) =>
            {
                m.Name = r.Name.Trim(); m.Description = r.Description; m.MaterialSubtypeId = r.MaterialSubtypeId; m.BaseUomId = r.BaseUomId;
                m.HsnCode = r.HsnCode?.Trim(); m.TaxCategoryId = r.TaxCategoryId; m.IsStockable = r.IsStockable ?? m.IsStockable;
                m.CanPurchase = r.CanPurchase ?? m.CanPurchase; m.CanSell = r.CanSell ?? m.CanSell; m.CanIssue = r.CanIssue ?? m.CanIssue;
                m.ReorderLevel = r.ReorderLevel; m.StandardRate = r.StandardRate; m.Status = r.Status ?? m.Status;
            },
            Include = q => q.Include(m => m.Brands),
            Validate = async (r, id, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name).MaxLength("hsnCode", r.HsnCode, 10)
                    .Must((r.Brands ?? []).Count(b => b.IsPreferred) <= 1, "brands", "Only one brand can be preferred.");
                if (!await Exists<MaterialSubtype>(db, r.MaterialSubtypeId, ct)) v.Add("materialSubtypeId", "Pick a material subtype.");
                if (!await Exists<Uom>(db, r.BaseUomId, ct)) v.Add("baseUomId", "Pick a base unit.");
                if (!await Exists<TaxCategory>(db, r.TaxCategoryId, ct)) v.Add("taxCategoryId", "Unknown tax category.");
                var brandIds = (r.Brands ?? []).Select(b => b.BrandId).Distinct().ToList();
                if (await db.Set<Brand>().CountAsync(b => brandIds.Contains(b.Id), ct) != brandIds.Count) v.Add("brands", "Unknown brand.");
                if (id is { } existing && await db.Set<Material>().AnyAsync(m => m.Id == existing && m.BaseUomId != r.BaseUomId, ct) &&
                    await db.Set<UomConversion>().AnyAsync(c => c.MaterialId == existing, ct))
                {
                    v.Add("baseUomId", "Remove this material's unit conversions before changing its base unit.");
                }

                return v;
            },
            AfterApply = (m, r, db, _) =>
            {
                db.RemoveRange(m.Brands);
                m.Brands.Clear();
                foreach (var b in (r.Brands ?? []).DistinctBy(b => b.BrandId))
                {
                    db.Add(new MaterialBrand { MaterialId = m.Id, BrandId = b.BrandId, IsPreferred = b.IsPreferred });
                }

                return Task.CompletedTask;
            },
            Filter = (q, http) =>
            {
                if (QueryGuid(http, "subtypeId") is { } subtype) q = q.Where(m => m.MaterialSubtypeId == subtype);
                if (QueryGuid(http, "typeId") is { } type) q = q.Where(m => m.MaterialSubtype!.MaterialTypeId == type);
                if (http.Query["stockable"] == "true") q = q.Where(m => m.IsStockable);
                return q;
            },
            SearchOn = [m => m.Code, m => m.Name, m => m.HsnCode],
        });
    }

    // ---------- Services ----------

    private static void MapServices(IEndpointRouteBuilder api)
    {
        api.MapCrud("/service-categories", "Services", new CrudSpec<ServiceCategory, NamedDto, NamedRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = t => new NamedDto(t.Id, t.Code, t.Name, null, null, t.Status, t.RowVersion),
            Create = r => new ServiceCategory { Name = r.Name },
            Apply = (t, r) => { t.Name = r.Name.Trim(); t.Status = r.Status ?? t.Status; },
            Validate = (r, _, _, _) => Task.FromResult(new Validator().Required("name", r.Name, 100)),
            SearchOn = [t => t.Code, t => t.Name],
        });

        api.MapCrud("/service-subcategories", "Services", new CrudSpec<ServiceSubcategory, NamedDto, NamedRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Project = t => new NamedDto(t.Id, t.Code, t.Name, t.ServiceCategoryId, t.ServiceCategory!.Name, t.Status, t.RowVersion),
            Create = r => new ServiceSubcategory { Name = r.Name },
            Apply = (t, r) => { t.Name = r.Name.Trim(); t.ServiceCategoryId = r.ParentId!.Value; t.Status = r.Status ?? t.Status; },
            Validate = async (r, _, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name, 100);
                if (r.ParentId is null || !await Exists<ServiceCategory>(db, r.ParentId, ct)) v.Add("parentId", "Pick a service category.");
                return v;
            },
            Filter = (q, http) => QueryGuid(http, "parentId") is { } id ? q.Where(t => t.ServiceCategoryId == id) : q,
            SearchOn = [t => t.Code, t => t.Name],
        });

        api.MapCrud("/services", "Services", new CrudSpec<Service, ServiceDto, ServiceRequest>
        {
            ViewPermission = View,
            ManagePermission = Manage,
            Import = MasterImports.Services,
            Project = s => new ServiceDto(s.Id, s.Code, s.Name, s.Description, s.ServiceSubcategory!.ServiceCategoryId, s.ServiceSubcategory.ServiceCategory!.Name,
                s.ServiceSubcategoryId, s.ServiceSubcategory.Name, s.SacCode, s.DefaultUomId, s.DefaultUom!.Code, s.StandardRate, s.TaxCategoryId,
                s.TaxCategory!.Name, s.Status, s.RowVersion),
            Create = r => new Service { Name = r.Name },
            Apply = (s, r) =>
            {
                s.Name = r.Name.Trim(); s.Description = r.Description; s.ServiceSubcategoryId = r.ServiceSubcategoryId; s.SacCode = r.SacCode?.Trim();
                s.DefaultUomId = r.DefaultUomId; s.StandardRate = r.StandardRate; s.TaxCategoryId = r.TaxCategoryId; s.Status = r.Status ?? s.Status;
            },
            Validate = async (r, _, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name).MaxLength("sacCode", r.SacCode, 10)
                    .Must(r.StandardRate is null or >= 0, "standardRate", "Cannot be negative.");
                if (!await Exists<ServiceSubcategory>(db, r.ServiceSubcategoryId, ct)) v.Add("serviceSubcategoryId", "Pick a service subcategory.");
                if (!await Exists<Uom>(db, r.DefaultUomId, ct)) v.Add("defaultUomId", "Unknown unit.");
                if (!await Exists<TaxCategory>(db, r.TaxCategoryId, ct)) v.Add("taxCategoryId", "Unknown tax category.");
                return v;
            },
            Filter = (q, http) =>
            {
                if (QueryGuid(http, "subcategoryId") is { } sub) q = q.Where(s => s.ServiceSubcategoryId == sub);
                if (QueryGuid(http, "categoryId") is { } cat) q = q.Where(s => s.ServiceSubcategory!.ServiceCategoryId == cat);
                return q;
            },
            SearchOn = [s => s.Code, s => s.Name, s => s.SacCode],
        });
    }

    // ---------- Projects ----------

    private static void MapProjects(IEndpointRouteBuilder api)
    {
        api.MapCrud("/cost-centers", "Projects", new CrudSpec<CostCenter, CostCenterDto, CostCenterRequest>
        {
            ViewPermission = Permissions.Projects.View,
            ManagePermission = Permissions.Projects.Manage,
            Project = c => new CostCenterDto(c.Id, c.Code, c.Name, c.Department, c.Status, c.RowVersion),
            Create = r => new CostCenter { Name = r.Name },
            Apply = (c, r) => { c.Name = r.Name.Trim(); c.Department = r.Department?.Trim(); c.Status = r.Status ?? c.Status; },
            Validate = (r, _, _, _) => Task.FromResult(new Validator().Required("name", r.Name, 100)),
            SearchOn = [c => c.Code, c => c.Name, c => c.Department],
        });

        api.MapCrud("/projects", "Projects", new CrudSpec<Project, ProjectDto, ProjectRequest>
        {
            ViewPermission = Permissions.Projects.View,
            ManagePermission = Permissions.Projects.Manage,
            Import = MasterImports.Projects,
            Project = p => new ProjectDto(p.Id, p.Code, p.Name, p.CompanyId, p.Company!.Code, p.CustomerId, p.Customer!.LegalName, p.ProjectManagerUserId,
                p.CostCenterId, p.CostCenter!.Name, p.Department, p.StartDate, p.EndDate, p.BudgetAmount, p.ProjectStatus, p.Status, p.RowVersion),
            Create = r => new Project { Name = r.Name },
            Apply = (p, r) =>
            {
                p.Name = r.Name.Trim(); p.CompanyId = r.CompanyId; p.CustomerId = r.CustomerId; p.ProjectManagerUserId = r.ProjectManagerUserId;
                p.CostCenterId = r.CostCenterId; p.Department = r.Department?.Trim(); p.StartDate = r.StartDate; p.EndDate = r.EndDate;
                p.BudgetAmount = r.BudgetAmount; p.ProjectStatus = r.ProjectStatus ?? p.ProjectStatus; p.Status = r.Status ?? p.Status;
            },
            Validate = async (r, _, db, ct) =>
            {
                var v = new Validator().Required("name", r.Name)
                    .Must(r.EndDate is null || r.StartDate is null || r.EndDate >= r.StartDate, "endDate", "Must be on or after the start date.")
                    .Must(r.BudgetAmount is null or >= 0, "budgetAmount", "Cannot be negative.");
                if (!await Exists<Company>(db, r.CompanyId, ct)) v.Add("companyId", "Pick a company.");
                if (!await Exists<Customer>(db, r.CustomerId, ct)) v.Add("customerId", "Unknown customer.");
                if (!await Exists<CostCenter>(db, r.CostCenterId, ct)) v.Add("costCenterId", "Unknown cost center.");
                return v;
            },
            Filter = (q, http) =>
            {
                if (QueryGuid(http, "companyId") is { } company) q = q.Where(p => p.CompanyId == company);
                if (QueryGuid(http, "customerId") is { } customer) q = q.Where(p => p.CustomerId == customer);
                if (Enum.TryParse<ProjectStatus>(http.Query["projectStatus"], true, out var status)) q = q.Where(p => p.ProjectStatus == status);
                return q;
            },
            SearchOn = [p => p.Code, p => p.Name],
        });
    }
}
