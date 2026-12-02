using Microsoft.EntityFrameworkCore;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core.Domain;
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
    }
}
