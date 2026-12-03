using Microsoft.EntityFrameworkCore;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.Modules.People.Domain;
using Platform.Modules.Store.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Api.Infrastructure;

internal static class DatabaseSetup
{
    /// <summary>Applies migrations and loads reference and demo data when enabled by configuration.</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, IConfiguration configuration)
    {
        await using var scope = services.CreateAsyncScope();
        if (configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database.MigrateAsync();
        }

        await scope.ServiceProvider.GetRequiredService<PlatformAdminSeeder>().SeedAsync(CancellationToken.None);

        if (configuration.GetValue<bool>("Database:SeedDemoData"))
        {
            await scope.ServiceProvider.GetRequiredService<DevelopmentSeeder>().SeedAsync(CancellationToken.None);
        }
    }
}

/// <summary>Creates a DEMO tenant with one admin, a company, a branch and a financial year for local work.</summary>
internal sealed class DevelopmentSeeder(PlatformDbContext db, TenantProvisioner provisioner, IConfiguration configuration)
{
    public const string TenantCode = "DEMO";

    public async Task SeedAsync(CancellationToken ct)
    {
        if (await provisioner.ExistsAsync(TenantCode, ct))
        {
            return;
        }

        // Note: a local database created before roles and numbering existed has neither for DEMO.
        // Drop the local database to re-seed (see README).

        var tenant = await provisioner.ProvisionAsync(
            TenantCode,
            "Demo Services Pvt Ltd",
            configuration["Seed:AdminEmail"] ?? "admin@demo.local",
            "Demo Admin",
            configuration["Seed:AdminPassword"] ?? throw new InvalidOperationException("Seed:AdminPassword is required when Database:SeedDemoData is on."),
            ct);

        using var scope = TenantScope.Begin(tenant.Id);
        var inr = await db.Set<Currency>().SingleAsync(c => c.Code == "INR", ct);
        var company = new Company
        {
            Code = "DEMO",
            LegalName = "Demo Services Private Limited",
            TradeName = "Demo Services",
            BaseCurrencyId = inr.Id,
            Address = new Address { City = "Bengaluru", State = "Karnataka", Country = "IN" },
        };
        db.Add(company);
        db.Add(new Branch { CompanyId = company.Id, Code = "HO", Name = "Head Office", Address = new Address { City = "Bengaluru", Country = "IN" } });
        db.Add(new FinancialYear { CompanyId = company.Id, Code = "2026-27", StartDate = new DateOnly(2026, 4, 1), EndDate = new DateOnly(2027, 3, 31) });
        await db.SaveChangesAsync(ct);

        await SeedSampleMastersAsync(company, ct);
    }

    /// <summary>The PRD's own examples, so every screen has something to show.</summary>
    private async Task SeedSampleMastersAsync(Company company, CancellationToken ct)
    {
        var pcs = await db.Set<Uom>().SingleAsync(u => u.Code == "PCS", ct);
        var box = await db.Set<Uom>().SingleAsync(u => u.Code == "BOX", ct);
        var hrs = await db.Set<Uom>().SingleAsync(u => u.Code == "HRS", ct);
        var gst18 = await db.Set<TaxCategory>().SingleAsync(c => c.Code == "GST18", ct);
        var tds = await db.Set<TaxDeduction>().SingleAsync(d => d.Code == "TDS194J2", ct);

        var keyboard = new MaterialType { Code = "KEYBOARD", Name = "Keyboard" };
        var mechanical = new MaterialSubtype { Code = "KB-MECH", Name = "Mechanical Keyboard", MaterialTypeId = keyboard.Id };
        var normal = new MaterialSubtype { Code = "KB-NORMAL", Name = "Normal Keyboard", MaterialTypeId = keyboard.Id };
        var logitech = new Brand { Code = "LOGITECH", Name = "Logitech", Manufacturer = "Logitech International", Country = "CH" };
        var k120 = new Material
        {
            Code = "K120", Name = "Logitech K120", MaterialSubtypeId = normal.Id, BaseUomId = pcs.Id, HsnCode = "84716060",
            TaxCategoryId = gst18.Id, StandardRate = 650, ReorderLevel = 20,
        };
        db.AddRange(keyboard, mechanical, normal, logitech, k120);
        db.Add(new MaterialBrand { MaterialId = k120.Id, BrandId = logitech.Id, IsPreferred = true });
        db.Add(new UomConversion { MaterialId = k120.Id, FromUomId = box.Id, ToUomId = pcs.Id, Factor = 20 });

        var it = new ServiceCategory { Code = "IT", Name = "IT services" };
        var support = new ServiceSubcategory { Code = "IT-SUPPORT", Name = "Support and maintenance", ServiceCategoryId = it.Id };
        db.AddRange(it, support, new Service
        {
            Code = "AMC", Name = "Annual maintenance contract", ServiceSubcategoryId = support.Id, SacCode = "998713",
            DefaultUomId = hrs.Id, StandardRate = 1200, TaxCategoryId = gst18.Id,
        });

        var local = new Customer
        {
            Code = "ACME", LegalName = "Acme Technologies Pvt Ltd", TaxRegistrationNo = "29AACCA1234A1Z5", PaymentTermsDays = 30,
            BillingAddress = new Address { City = "Bengaluru", State = "Karnataka", Country = "IN" },
            ShippingAddress = new Address { City = "Bengaluru", State = "Karnataka", Country = "IN" },
            DefaultTaxDeductionId = tds.Id,
        };
        var outstation = new Customer
        {
            Code = "GLOBEX", LegalName = "Globex Industries Ltd", TaxRegistrationNo = "27AABCG5678B1Z2", PaymentTermsDays = 45,
            BillingAddress = new Address { City = "Pune", State = "Maharashtra", Country = "IN" },
            ShippingAddress = new Address { City = "Pune", State = "Maharashtra", Country = "IN" },
        };
        db.AddRange(local, outstation);
        db.Add(new Vendor
        {
            Code = "TECHSUP", LegalName = "TechSupply Distributors", VendorType = VendorType.MaterialSupplier,
            Address = new Address { City = "Bengaluru", State = "Karnataka", Country = "IN" }, PaymentTermsDays = 30,
        });

        var costCenter = new CostCenter { Code = "OPS", Name = "Operations" };
        db.Add(costCenter);
        var project = new Project
        {
            Code = "ACME-IT", Name = "Acme IT rollout", CompanyId = company.Id, CustomerId = local.Id, CostCenterId = costCenter.Id,
            StartDate = new DateOnly(2026, 4, 1), BudgetAmount = 1_500_000,
        };
        db.Add(project);

        var adminUser = await db.Set<Platform.Modules.Auth.Domain.User>().OrderBy(u => u.CreatedAt).Select(u => u.Id).FirstAsync(ct);
        var lead = new Employee
        {
            Code = "E001", Name = "Demo Admin", CompanyId = company.Id, Department = "Operations", Designation = "Project manager", UserId = adminUser,
            CostCenterId = costCenter.Id, JoinedOn = new DateOnly(2024, 4, 1), CostMethod = CostMethod.Allocation,
        };
        var engineer = new Employee
        {
            Code = "E002", Name = "Priya Sharma", CompanyId = company.Id, Department = "Operations", Designation = "Field engineer", ManagerId = lead.Id,
            CostCenterId = costCenter.Id, JoinedOn = new DateOnly(2025, 6, 1), CostMethod = CostMethod.Timesheet,
        };
        lead.CostRates.Add(new EmployeeCostRate { EmployeeId = lead.Id, EffectiveFrom = new DateOnly(2026, 4, 1), HourlyCost = 900, MonthlyCost = 150_000 });
        engineer.CostRates.Add(new EmployeeCostRate { EmployeeId = engineer.Id, EffectiveFrom = new DateOnly(2026, 4, 1), HourlyCost = 450, MonthlyCost = 75_000 });
        db.AddRange(lead, engineer);
        db.Add(new ProjectAllocation { EmployeeId = lead.Id, ProjectId = project.Id, Role = "Project manager", AllocationPercent = 50, FromDate = new DateOnly(2026, 4, 1) });
        db.Add(new ProjectAllocation { EmployeeId = engineer.Id, ProjectId = project.Id, Role = "Engineer", AllocationPercent = 100, FromDate = new DateOnly(2026, 4, 1) });

        var store = new Warehouse { Code = "MAIN", Name = "Main store", CompanyId = company.Id };
        store.Locations.Add(new StoreLocation { WarehouseId = store.Id, Code = "R1", Name = "Rack 1" });
        store.Locations.Add(new StoreLocation { WarehouseId = store.Id, Code = "R2", Name = "Rack 2" });
        db.Add(store);
        db.Add(new Warehouse { Code = "SITE", Name = "Acme site store", CompanyId = company.Id });

        await db.SaveChangesAsync(ct);
    }
}
