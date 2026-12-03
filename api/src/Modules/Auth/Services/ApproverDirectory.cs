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

    private static IQueryable<EmailRecipient> Select(IQueryable<User> users) =>
        users.OrderBy(u => u.DisplayName).Take(50).Select(u => new EmailRecipient(u.Id, u.Email, u.DisplayName));
}
