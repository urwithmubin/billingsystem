using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Auth.Domain;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Endpoints;

public sealed record TenantDto(Guid Id, string Code, string Name, TenantStatus Status, DateTimeOffset CreatedAt, int Users, string? AdminEmail);

public sealed record CreateTenantRequest(string Code, string Name, string AdminEmail, string AdminName, string AdminPassword);

public sealed record TenantStatusRequest(string? Reason);

/// <summary>Super-admin onboarding (PRD: SaaS tenant management): list, create, suspend and re-activate tenants.</summary>
internal static class PlatformAdminEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/platform/tenants").WithTags("Platform").RequirePlatformAdmin();

        group.MapGet("/", async (PlatformDbContext db, CancellationToken ct) =>
        {
            var tenants = await db.Set<Tenant>().AsNoTracking().Where(t => t.Code != PlatformAdmin.TenantCode).OrderBy(t => t.Code).ToListAsync(ct);
            var rows = new List<TenantDto>();
            foreach (var t in tenants) rows.Add(await ToDtoAsync(db, t, ct));
            return rows;
        });

        group.MapPost("/", async (CreateTenantRequest r, TenantProvisioner provisioner, PasswordService passwords, PlatformDbContext db, IAuditLog audit,
            CancellationToken ct) =>
        {
            var code = (r.Code ?? "").Trim().ToUpperInvariant();
            var v = new Validator().Required("code", r.Code, 20).Required("name", r.Name, 200).Required("adminEmail", r.AdminEmail, 320)
                .Required("adminName", r.AdminName, 100)
                .Must(System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9_-]{1,19}$"), "code", "Use 2 to 20 letters, digits, - or _.")
                .Must(code != PlatformAdmin.TenantCode, "code", "This code is reserved.")
                .Must((r.AdminEmail ?? "").Contains('@'), "adminEmail", "Enter a valid e-mail address.")
                .Must((r.AdminPassword ?? "").Length >= 10, "adminPassword", "Use at least 10 characters.");
            if (v.IsValid && await provisioner.ExistsAsync(code, ct)) v.Add("code", "A tenant with this code already exists.");
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);

            var tenant = await provisioner.ProvisionAsync(code, r.Name!.Trim(), r.AdminEmail!.Trim(), r.AdminName!.Trim(), r.AdminPassword!, ct);
            audit.Record("Tenant", tenant.Id, AuditActions.Create, tenant.Code);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/platform/tenants/{tenant.Id}", await ToDtoAsync(db, tenant, ct));
        });

        group.MapPost("/{id:guid}/{action:regex(^(suspend|activate)$)}", async (Guid id, string action, TenantStatusRequest? r, PlatformDbContext db,
            IAuditLog audit, CancellationToken ct) =>
        {
            var tenant = await db.Set<Tenant>().SingleOrDefaultAsync(t => t.Id == id, ct);
            if (tenant is null) return Results.NotFound();
            if (tenant.Code == PlatformAdmin.TenantCode) throw new BusinessRuleException("The platform tenant cannot be suspended.");
            if (action == "suspend")
            {
                if (tenant.Status != TenantStatus.Active) throw new BusinessRuleException("Only active tenants can be suspended.");
                if (string.IsNullOrWhiteSpace(r?.Reason)) throw new BusinessRuleException("Give a reason for suspending.", "reason");
                tenant.Status = TenantStatus.Suspended;
            }
            else
            {
                if (tenant.Status != TenantStatus.Suspended) throw new BusinessRuleException("Only suspended tenants can be activated.");
                tenant.Status = TenantStatus.Active;
            }

            audit.Record("Tenant", tenant.Id, action.ToUpperInvariant(), r?.Reason?.Trim());
            await db.SaveChangesAsync(ct);

            // Sign every user of a suspended tenant out by revoking their refresh tokens.
            if (tenant.Status == TenantStatus.Suspended)
            {
                using var scope = TenantScope.Begin(tenant.Id);
                await db.Set<RefreshToken>().Where(t => t.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow), ct);
            }

            return Results.Ok(await ToDtoAsync(db, tenant, ct));
        });
    }

    /// <summary>User counts live behind row-level security, so read them inside the tenant's scope.</summary>
    private static async Task<TenantDto> ToDtoAsync(PlatformDbContext db, Tenant t, CancellationToken ct)
    {
        using var scope = TenantScope.Begin(t.Id);
        var users = await db.Set<User>().AsNoTracking().CountAsync(ct);
        var admin = await db.Set<User>().AsNoTracking().Where(u => u.IsTenantAdmin).OrderBy(u => u.CreatedAt).Select(u => u.Email).FirstOrDefaultAsync(ct);
        return new TenantDto(t.Id, t.Code, t.Name, t.Status, t.CreatedAt, users, admin);
    }
}
