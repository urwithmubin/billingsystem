using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Platform.Modules.Auth.Domain;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Services;

public static class PlatformAdmin
{
    public const string Claim = "platform_admin";

    /// <summary>The operators' own tenant. It holds only platform admins and cannot be suspended.</summary>
    public const string TenantCode = "PLATFORM";

    /// <summary>
    /// Only platform admins: the token must say so and the user must still be an active platform admin
    /// (checked in the database, so revoking takes effect before the token expires).
    /// </summary>
    public static TBuilder RequirePlatformAdmin<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        builder.RequireAuthorization();
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.User.FindFirst(Claim)?.Value != "true") return Results.Forbid();
            var tenant = http.RequestServices.GetService(typeof(ITenantContext)) as ITenantContext;
            var db = (PlatformDbContext)http.RequestServices.GetService(typeof(PlatformDbContext))!;
            var ok = await db.Set<User>().AsNoTracking().AnyAsync(u => u.Id == tenant!.UserId && u.IsPlatformAdmin && u.Status == UserStatus.Active, http.RequestAborted);
            return ok ? await next(context) : Results.Forbid();
        });
        return builder;
    }
}

/// <summary>Creates the platform tenant and its first super-admin from configuration (Platform:AdminEmail / Platform:AdminPassword).</summary>
public sealed class PlatformAdminSeeder(PlatformDbContext db, PasswordService passwords, IConfiguration configuration, TimeProvider clock)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        var email = configuration["Platform:AdminEmail"];
        var password = configuration["Platform:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return;

        var tenant = await db.Set<Tenant>().SingleOrDefaultAsync(t => t.Code == PlatformAdmin.TenantCode, ct);
        if (tenant is null)
        {
            tenant = new Tenant { Code = PlatformAdmin.TenantCode, Name = "Platform operations", CreatedAt = clock.GetUtcNow() };
            db.Add(tenant);
            await db.SaveChangesAsync(ct);
        }

        using var scope = TenantScope.Begin(tenant.Id);
        var normalized = email.Trim().ToLowerInvariant();
        if (await db.Set<User>().AnyAsync(u => u.NormalizedEmail == normalized, ct)) return;
        var admin = new User
        {
            Email = email.Trim(), NormalizedEmail = normalized, DisplayName = configuration["Platform:AdminName"] ?? "Platform Admin", IsPlatformAdmin = true,
        };
        admin.PasswordHash = passwords.Hash(admin, password);
        db.Add(admin);
        await db.SaveChangesAsync(ct);
    }
}
