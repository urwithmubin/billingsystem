using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Auth.Domain;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Subscriptions;
using Microsoft.Extensions.Caching.Memory;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Endpoints;

public sealed record TenantDto(Guid Id, string Code, string Name, TenantStatus Status, DateTimeOffset CreatedAt, int Users, string? AdminEmail,
    Guid? PlanId = null, string? PlanName = null, SubscriptionState Subscription = SubscriptionState.Unlimited, DateOnly? SubscriptionEndsOn = null, int GraceDays = 15);

public sealed record TenantSubscriptionRequest(Guid? PlanId, DateOnly? EndsOn, int GraceDays);

public sealed record PlanDto(Guid Id, string Code, string Name, string? Description, List<string> Features, int? MaxUsers, int? MaxCompanies, int? MaxProjects,
    int? MaxStorageMb, int? MaxInvoicesPerMonth, int? DefaultDays, bool IsActive, int Tenants);

public sealed record PlanRequest(string Name, string? Description, List<string>? Features, int? MaxUsers, int? MaxCompanies, int? MaxProjects,
    int? MaxStorageMb, int? MaxInvoicesPerMonth, int? DefaultDays, bool IsActive);

public sealed record CreateTenantRequest(string Code, string Name, string AdminEmail, string AdminName, string AdminPassword);

public sealed record TenantStatusRequest(string? Reason);

public sealed record TenantAdminDto(Guid Id, string Email, string DisplayName, bool IsLocked, bool MfaEnabled);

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

            // Tenants onboarded here start on the trial; change the plan afterwards to upgrade.
            var tenant = await provisioner.ProvisionAsync(code, r.Name!.Trim(), r.AdminEmail!.Trim(), r.AdminName!.Trim(), r.AdminPassword!, ct, "TRIAL");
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

        // Upgrade, downgrade, renew or extend: set the plan, the paid-until date and the grace period.
        group.MapPut("/{id:guid}/subscription", async (Guid id, TenantSubscriptionRequest r, PlatformDbContext db, IAuditLog audit, IMemoryCache cache,
            CancellationToken ct) =>
        {
            var tenant = await db.Set<Tenant>().SingleOrDefaultAsync(t => t.Id == id, ct);
            if (tenant is null) return Results.NotFound();
            var plan = r.PlanId is { } planId ? await db.Set<Plan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId, ct) : null;
            var v = new Validator()
                .Must(r.PlanId is null || plan is not null, "planId", "Unknown plan.")
                .Must(r.GraceDays is >= 0 and <= 90, "graceDays", "Use 0 to 90 days.")
                .Must(tenant.Code != PlatformAdmin.TenantCode, "planId", "The platform tenant has no plan.");
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);

            tenant.PlanId = plan?.Id;
            tenant.SubscriptionEndsOn = plan is null ? null : r.EndsOn;
            tenant.GraceDays = r.GraceDays;
            audit.Record("Tenant", tenant.Id, "SUBSCRIPTION", $"{plan?.Code ?? "UNLIMITED"} until {r.EndsOn?.ToString("yyyy-MM-dd") ?? "open"}, grace {r.GraceDays} days");
            await db.SaveChangesAsync(ct);
            SubscriptionService.Forget(cache, tenant.Id);
            return Results.Ok(await ToDtoAsync(db, tenant, ct));
        });

        group.MapGet("/{id:guid}/admins", async (Guid id, PlatformDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            if (!await db.Set<Tenant>().AnyAsync(t => t.Id == id && t.Code != PlatformAdmin.TenantCode, ct)) return Results.NotFound();
            using var scope = TenantScope.Begin(id);
            var now = clock.GetUtcNow();
            return Results.Ok(await ActiveAdmins(db).AsNoTracking().OrderBy(u => u.CreatedAt)
                .Select(u => new TenantAdminDto(u.Id, u.Email, u.DisplayName, u.LockedUntil > now, u.MfaEnabled)).ToListAsync(ct));
        });

        // For an admin who is locked out and cannot use "Forgot password". Only tenant admins: they manage their own users.
        group.MapPost("/{id:guid}/admins/{userId:guid}/password", async (Guid id, Guid userId, SetPasswordRequest r, PlatformDbContext db,
            PasswordService passwords, IAuditLog audit, TimeProvider clock, CancellationToken ct) =>
        {
            var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == id && t.Code != PlatformAdmin.TenantCode, ct);
            if (tenant is null) return Results.NotFound();
            if (tenant.Status != TenantStatus.Active) throw new BusinessRuleException("Activate the tenant first. Its users cannot sign in now.");

            // One transaction, so the password never changes without a record in both audit trails.
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            string email;
            using (TenantScope.Begin(id))
            {
                var user = await ActiveAdmins(db).SingleOrDefaultAsync(u => u.Id == userId, ct);
                if (user is null) return Results.NotFound();
                var errors = PasswordService.Validate(r.NewPassword).ToArray();
                if (errors.Length > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = errors });

                email = user.Email;
                await UserAdminEndpoints.ReplacePasswordAsync(user, r.NewPassword, db, passwords, clock, ct);
                audit.Record("User", user.Id, "PASSWORD_RESET", $"{email}, by the platform administrator");
                await db.SaveChangesAsync(ct);
            }

            audit.Record("Tenant", tenant.Id, "PASSWORD_RESET", $"{tenant.Code}: {email}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        var plans = api.MapGroup("/platform/plans").WithTags("Platform").RequirePlatformAdmin();

        plans.MapGet("/", async (PlatformDbContext db, CancellationToken ct) =>
        {
            var counts = await db.Set<Tenant>().AsNoTracking().Where(t => t.PlanId != null).GroupBy(t => t.PlanId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
            return (await db.Set<Plan>().AsNoTracking().OrderBy(p => p.SortOrder).ToListAsync(ct))
                .Select(p => ToDto(p, counts.FirstOrDefault(c => c.Key == p.Id)?.Count ?? 0)).ToList();
        });

        plans.MapPut("/{id:guid}", async (Guid id, PlanRequest r, PlatformDbContext db, IAuditLog audit, IMemoryCache cache, CancellationToken ct) =>
        {
            var plan = await db.Set<Plan>().SingleOrDefaultAsync(p => p.Id == id, ct);
            if (plan is null) return Results.NotFound();
            var features = (r.Features ?? []).Distinct().ToList();
            var v = new Validator().Required("name", r.Name, 100).MaxLength("description", r.Description, 500)
                .Must(features.All(f => Features.All.Any(x => x.Code == f)), "features", "Unknown feature.")
                .Must(new[] { r.MaxUsers, r.MaxCompanies, r.MaxProjects, r.MaxStorageMb, r.MaxInvoicesPerMonth, r.DefaultDays }.All(x => x is null or >= 1), "limits", "Limits must be at least 1, or empty for unlimited.");
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            plan.Name = r.Name.Trim();
            plan.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
            plan.Features = features;
            (plan.MaxUsers, plan.MaxCompanies, plan.MaxProjects, plan.MaxStorageMb, plan.MaxInvoicesPerMonth, plan.DefaultDays, plan.IsActive) =
                (r.MaxUsers, r.MaxCompanies, r.MaxProjects, r.MaxStorageMb, r.MaxInvoicesPerMonth, r.DefaultDays, r.IsActive);
            audit.Record("Plan", plan.Id, AuditActions.Update, plan.Code);
            await db.SaveChangesAsync(ct);
            foreach (var tenantId in await db.Set<Tenant>().Where(t => t.PlanId == plan.Id).Select(t => t.Id).ToListAsync(ct)) SubscriptionService.Forget(cache, tenantId);
            return Results.Ok(ToDto(plan, 0));
        });
    }

    private static PlanDto ToDto(Plan p, int tenants) => new(p.Id, p.Code, p.Name, p.Description, p.Features, p.MaxUsers, p.MaxCompanies, p.MaxProjects,
        p.MaxStorageMb, p.MaxInvoicesPerMonth, p.DefaultDays, p.IsActive, tenants);

    /// <summary>The tenant admins who can sign in. Use inside the tenant's scope.</summary>
    private static IQueryable<User> ActiveAdmins(PlatformDbContext db) =>
        db.Set<User>().Where(u => u.IsTenantAdmin && u.Status == UserStatus.Active);

    /// <summary>User counts live behind row-level security, so read them inside the tenant's scope.</summary>
    private static async Task<TenantDto> ToDtoAsync(PlatformDbContext db, Tenant t, CancellationToken ct)
    {
        using var scope = TenantScope.Begin(t.Id);
        var users = await db.Set<User>().AsNoTracking().CountAsync(ct);
        var admin = await db.Set<User>().AsNoTracking().Where(u => u.IsTenantAdmin).OrderBy(u => u.CreatedAt).Select(u => u.Email).FirstOrDefaultAsync(ct);
        var plan = t.PlanId is { } planId ? await db.Set<Plan>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId, ct) : null;
        var state = SubscriptionService.Snapshot(t, plan, DateOnly.FromDateTime(DateTime.UtcNow)).State;
        return new TenantDto(t.Id, t.Code, t.Name, t.Status, t.CreatedAt, users, admin, plan?.Id, plan?.Name, state, t.SubscriptionEndsOn, t.GraceDays);
    }
}
