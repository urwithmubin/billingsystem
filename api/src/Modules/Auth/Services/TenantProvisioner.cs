using Microsoft.EntityFrameworkCore;
using Platform.Modules.Auth.Domain;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Numbering;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Services;

/// <summary>Creates a tenant with its first admin, the standard roles (PRD section 7) and default numbering rules.</summary>
public sealed class TenantProvisioner(PlatformDbContext db, PasswordService passwords, TimeProvider clock, IEnumerable<ITenantSeed> seeds)
{
    public static IReadOnlyList<(string Name, string Description, string[] Permissions)> StandardRoles { get; } =
    [
        ("Finance Manager", "Invoices, receipts, expenses, approvals and reports",
        [
            Permissions.Setup.CompaniesView, Permissions.Masters.View, Permissions.Projects.View, Permissions.Sales.View,
            Permissions.Sales.OrdersManage, Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesApprove,
            Permissions.Sales.InvoicesCancel, Permissions.Sales.ReceiptsManage, Permissions.Expenses.View,
            Permissions.Expenses.Manage, Permissions.Expenses.Approve, Permissions.Expenses.Pay, Permissions.Reports.View,
            Permissions.Finance.View, Permissions.Finance.VouchersManage, Permissions.Finance.AccountsManage,
        ]),
        ("Project Manager", "Projects, vendor and employee costs, project reports",
        [
            Permissions.Setup.CompaniesView, Permissions.Masters.View, Permissions.Projects.View, Permissions.Projects.Manage,
            Permissions.Sales.View, Permissions.Expenses.View, Permissions.Expenses.Manage, Permissions.Expenses.Approve,
            Permissions.Employees.View, Permissions.Employees.Manage, Permissions.Store.View, Permissions.Reports.View,
        ]),
        ("Store Manager", "Material receipts, issues, transfers and stock",
        [
            Permissions.Setup.CompaniesView, Permissions.Masters.View, Permissions.Projects.View, Permissions.Store.View,
            Permissions.Store.Manage, Permissions.Store.ApproveAdjustment, Permissions.Reports.View,
        ]),
        ("Employee", "Travel, expense and reimbursement requests", [Permissions.Setup.CompaniesView, Permissions.Projects.View, Permissions.Expenses.Manage]),
        ("Auditor", "Read-only access to transactions and the audit trail",
        [
            Permissions.Setup.CompaniesView, Permissions.Setup.UsersView, Permissions.Audit.View, Permissions.Masters.View,
            Permissions.Projects.View, Permissions.Store.View, Permissions.Sales.View, Permissions.Expenses.View,
            Permissions.Employees.View, Permissions.Reports.View, Permissions.Finance.View,
        ]),
    ];

    /// <param name="planCode">Subscription plan, e.g. "TRIAL"; null leaves the tenant unlimited (seed and demo data).</param>
    /// <param name="adminPasswordHash">An already hashed password (self-service sign-up keeps only the hash); overrides <paramref name="adminPassword"/>.</param>
    public async Task<Tenant> ProvisionAsync(string code, string name, string adminEmail, string adminName, string adminPassword, CancellationToken ct,
        string? planCode = null, string? adminPasswordHash = null)
    {
        var plan = planCode is null ? null : await db.Set<Platform.Modules.Core.Subscriptions.Plan>().AsNoTracking().SingleOrDefaultAsync(p => p.Code == planCode, ct);
        var tenant = new Tenant
        {
            Code = code.Trim().ToUpperInvariant(), Name = name.Trim(), CreatedAt = clock.GetUtcNow(), PlanId = plan?.Id,
            SubscriptionEndsOn = plan?.DefaultDays is { } days ? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(days) : null,
        };
        db.Add(tenant);
        await db.SaveChangesAsync(ct);

        using var scope = TenantScope.Begin(tenant.Id);
        foreach (var (roleName, description, permissions) in StandardRoles)
        {
            db.Add(new Role { Name = roleName, Description = description, Permissions = [.. permissions], IsSystem = true });
        }

        var admin = new User
        {
            Email = adminEmail.Trim(),
            NormalizedEmail = adminEmail.Trim().ToLowerInvariant(),
            DisplayName = adminName,
            IsTenantAdmin = true,
        };
        admin.PasswordHash = adminPasswordHash ?? passwords.Hash(admin, adminPassword);
        db.Add(admin);

        foreach (var rule in NumberingDefaults.Rules)
        {
            db.Add(new NumberingRule { DocumentType = rule.DocumentType, Name = rule.Name, Pattern = rule.Pattern, MinDigits = 5 });
        }

        foreach (var seed in seeds)
        {
            await seed.SeedAsync(ct);
        }

        await db.SaveChangesAsync(ct);
        return tenant;
    }

    public Task<bool> ExistsAsync(string code, CancellationToken ct) =>
        db.Set<Tenant>().AnyAsync(t => t.Code == code.Trim().ToUpperInvariant(), ct);
}
