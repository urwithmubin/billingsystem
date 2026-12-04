using Microsoft.EntityFrameworkCore;
using Platform.Modules.Auth.Domain;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Services;

/// <summary>Loads the caller's roles and company access once per request.</summary>
public sealed class AccessControl(PlatformDbContext db, ITenantContext context) : IAccessControl
{
    private Snapshot? snapshot;

    private sealed record Snapshot(bool IsAdmin, HashSet<string> Permissions, IReadOnlySet<Guid>? Companies, IReadOnlySet<Guid> Roles);

    public async Task<bool> HasPermissionAsync(string permission, CancellationToken ct = default)
    {
        var s = await LoadAsync(ct);
        return s.IsAdmin || s.Permissions.Contains(permission);
    }

    public async Task<bool> IsTenantAdminAsync(CancellationToken ct = default) => (await LoadAsync(ct)).IsAdmin;

    public async Task<IReadOnlySet<Guid>> RoleIdsAsync(CancellationToken ct = default) => (await LoadAsync(ct)).Roles;

    public async Task<IReadOnlySet<Guid>?> AllowedCompanyIdsAsync(CancellationToken ct = default) => (await LoadAsync(ct)).Companies;

    private async Task<Snapshot> LoadAsync(CancellationToken ct)
    {
        if (snapshot is not null)
        {
            return snapshot;
        }

        var user = await db.Set<User>().AsNoTracking()
            .Where(u => u.Id == context.UserId && u.Status == UserStatus.Active)
            .Select(u => new
            {
                u.IsTenantAdmin,
                u.AllCompanies,
                Permissions = u.Roles.SelectMany(r => r.Role!.Permissions).ToList(),
                Companies = u.CompanyAccess.Select(c => c.CompanyId).ToList(),
                RoleIds = u.Roles.Select(r => r.RoleId).ToList(),
            })
            .SingleOrDefaultAsync(ct);

        snapshot = user is null
            ? new Snapshot(false, [], new HashSet<Guid>(), new HashSet<Guid>())
            : new Snapshot(
                user.IsTenantAdmin,
                user.Permissions.ToHashSet(),
                user.IsTenantAdmin || user.AllCompanies ? null : user.Companies.ToHashSet(),
                user.RoleIds.ToHashSet());
        return snapshot;
    }
}
