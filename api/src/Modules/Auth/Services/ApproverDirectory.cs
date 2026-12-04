using Microsoft.EntityFrameworkCore;
using Platform.Modules.Auth.Domain;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Auth.Services;

public sealed class ApproverDirectory(PlatformDbContext db) : IApproverDirectory
{
    public async Task<List<EmailRecipient>> ApproversAsync(Guid? userId, Guid? roleId, string permission, Guid? companyId, CancellationToken ct)
    {
        var users = db.Set<User>().AsNoTracking().Where(u => u.Status == UserStatus.Active);
        if (userId is not null)
        {
            return await Select(users.Where(u => u.Id == userId)).ToListAsync(ct);
        }

        if (companyId is { } company)
        {
            users = users.Where(u => u.IsTenantAdmin || u.AllCompanies || u.CompanyAccess.Any(c => c.CompanyId == company));
        }

        var matching = roleId is not null
            ? users.Where(u => u.Roles.Any(r => r.RoleId == roleId))
            : users.Where(u => u.Roles.Any(r => r.Role!.Permissions.Contains(permission)));
        var found = await Select(matching).ToListAsync(ct);
        return found.Count > 0 ? found : await Select(users.Where(u => u.IsTenantAdmin)).ToListAsync(ct);
    }

    public Task<EmailRecipient?> UserAsync(Guid userId, CancellationToken ct) =>
        Select(db.Set<User>().AsNoTracking().Where(u => u.Id == userId && u.Status == UserStatus.Active)).SingleOrDefaultAsync(ct);

    public Task<List<EmailRecipient>> ActiveUsersAsync(CancellationToken ct) =>
        db.Set<User>().AsNoTracking().Where(u => u.Status == UserStatus.Active).OrderBy(u => u.DisplayName).Take(1000)
            .Select(u => new EmailRecipient(u.Id, u.Email, u.DisplayName)).ToListAsync(ct);

    private sealed record ApproverProfile(bool IsTenantAdmin, bool AllCompanies, List<Guid> Companies, List<Guid> Roles, List<string> Permissions);

    // Approver checks run once per open task and delegation, so each user's access is read once per request.
    private readonly Dictionary<Guid, ApproverProfile?> profiles = [];

    public async Task<bool> IsApproverAsync(Guid userId, Guid? targetUserId, Guid? targetRoleId, string permission, Guid? companyId, CancellationToken ct)
    {
        if (!profiles.TryGetValue(userId, out var user))
        {
            user = await db.Set<User>().AsNoTracking().Where(u => u.Id == userId && u.Status == UserStatus.Active)
                .Select(u => new ApproverProfile(u.IsTenantAdmin, u.AllCompanies, u.CompanyAccess.Select(c => c.CompanyId).ToList(),
                    u.Roles.Select(r => r.RoleId).ToList(), u.Roles.SelectMany(r => r.Role!.Permissions).ToList()))
                .SingleOrDefaultAsync(ct);
            profiles[userId] = user;
        }

        if (user is null) return false;
        if (user.IsTenantAdmin) return true;
        if (companyId is { } company && !user.AllCompanies && !user.Companies.Contains(company)) return false;
        if (targetUserId is not null) return targetUserId == userId;
        if (targetRoleId is { } role) return user.Roles.Contains(role);
        return user.Permissions.Contains(permission);
    }

    private static IQueryable<EmailRecipient> Select(IQueryable<User> users) =>
        users.OrderBy(u => u.DisplayName).Take(50).Select(u => new EmailRecipient(u.Id, u.Email, u.DisplayName));
}
