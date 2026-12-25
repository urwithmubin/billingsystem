using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Auth.Domain;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Auth.Endpoints;

public sealed record PermissionDto(string Code, string Group, string Description);

public sealed record RoleDto(Guid Id, string Name, string? Description, IReadOnlyList<string> Permissions, bool IsSystem, int UserCount, uint RowVersion);

public sealed record RoleRequest(string Name, string? Description, IReadOnlyList<string>? Permissions, uint? RowVersion);

public sealed record UserListItem(Guid Id, string Email, string DisplayName, UserStatus Status, bool IsTenantAdmin, bool AllCompanies,
    IReadOnlyList<Guid> RoleIds, IReadOnlyList<string> RoleNames, IReadOnlyList<Guid> CompanyIds, DateTimeOffset? LastLoginAt, bool IsLocked, uint RowVersion, bool MfaEnabled = false);

public sealed record CreateUserRequest(string Email, string DisplayName, string Password, bool IsTenantAdmin, bool AllCompanies,
    IReadOnlyList<Guid>? RoleIds, IReadOnlyList<Guid>? CompanyIds);

public sealed record UpdateUserRequest(string DisplayName, UserStatus Status, bool IsTenantAdmin, bool AllCompanies,
    IReadOnlyList<Guid>? RoleIds, IReadOnlyList<Guid>? CompanyIds, uint? RowVersion);

public sealed record SetPasswordRequest(string NewPassword);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record MyAccess(bool IsTenantAdmin, IReadOnlyList<string> Permissions);

internal static class UserAdminEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/permissions", () => Permissions.All.Select(p => new PermissionDto(p.Code, p.Group, p.Description)))
            .WithTags("Roles").RequirePermission(Permissions.Setup.UsersView, Permissions.Setup.UsersManage);
        api.MapGet("/auth/me/permissions", MyPermissions).WithTags("Auth");
        api.MapPost("/auth/change-password", ChangePassword).WithTags("Auth");

        var roles = api.MapGroup("/roles").WithTags("Roles");
        roles.MapGet("/", ListRoles).RequirePermission(Permissions.Setup.UsersView, Permissions.Setup.UsersManage);
        roles.MapPost("/", CreateRole).RequirePermission(Permissions.Setup.UsersManage);
        roles.MapPut("/{id:guid}", UpdateRole).RequirePermission(Permissions.Setup.UsersManage);
        roles.MapDelete("/{id:guid}", DeleteRole).RequirePermission(Permissions.Setup.UsersManage);

        var users = api.MapGroup("/users").WithTags("Users");
        users.MapGet("/", ListUsers).RequirePermission(Permissions.Setup.UsersView, Permissions.Setup.UsersManage);
        users.MapPost("/", CreateUser).RequirePermission(Permissions.Setup.UsersManage);
        users.MapPut("/{id:guid}", UpdateUser).RequirePermission(Permissions.Setup.UsersManage);
        users.MapPost("/{id:guid}/password", SetPassword).RequirePermission(Permissions.Setup.UsersManage);
    }

    private static async Task<MyAccess> MyPermissions(ITenantContext context, PlatformDbContext db, CancellationToken ct)
    {
        var user = await db.Set<User>().AsNoTracking().Where(u => u.Id == context.UserId)
            .Select(u => new { u.IsTenantAdmin, Permissions = u.Roles.SelectMany(r => r.Role!.Permissions).ToList() })
            .SingleAsync(ct);
        return user.IsTenantAdmin
            ? new MyAccess(true, Permissions.All.Select(p => p.Code).ToList())
            : new MyAccess(false, user.Permissions.Distinct().Order().ToList());
    }

    private static async Task<Results<NoContent, ValidationProblem>> ChangePassword(
        ChangePasswordRequest request, ITenantContext context, PlatformDbContext db, PasswordService passwords, TimeProvider clock, CancellationToken ct)
    {
        var user = await db.Set<User>().SingleAsync(u => u.Id == context.UserId, ct);
        var v = new Validator();
        if (!passwords.Verify(user, request.CurrentPassword ?? "", out _))
        {
            v.Add("currentPassword", "Incorrect password.");
        }

        foreach (var error in PasswordService.Validate(request.NewPassword))
        {
            v.Add("newPassword", error);
        }

        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        user.PasswordHash = passwords.Hash(user, request.NewPassword);
        await RevokeSessions(db, user.Id, clock, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static Task RevokeSessions(PlatformDbContext db, Guid userId, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return db.Set<RefreshToken>().Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    private static async Task<List<RoleDto>> ListRoles(PlatformDbContext db, CancellationToken ct) =>
        await db.Set<Role>().AsNoTracking().OrderBy(r => r.Name)
            .Select(r => new RoleDto(r.Id, r.Name, r.Description, r.Permissions, r.IsSystem,
                db.Set<UserRole>().Count(ur => ur.RoleId == r.Id), r.RowVersion))
            .ToListAsync(ct);

    private static async Task<Validator> ValidateRole(RoleRequest r, PlatformDbContext db, Guid? id, CancellationToken ct)
    {
        var v = new Validator().Required("name", r.Name, 100).MaxLength("description", r.Description, 500);
        foreach (var code in r.Permissions ?? [])
        {
            if (!Permissions.Exists(code))
            {
                v.Add("permissions", $"Unknown permission {code}.");
            }
        }

        if (!string.IsNullOrWhiteSpace(r.Name) && await db.Set<Role>().AnyAsync(x => x.Name == r.Name.Trim() && x.Id != id, ct))
        {
            v.Add("name", "Another role already has this name.");
        }

        return v;
    }

    private static async Task<Results<Created<RoleDto>, ValidationProblem>> CreateRole(RoleRequest request, PlatformDbContext db, CancellationToken ct)
    {
        var v = await ValidateRole(request, db, null, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        var role = new Role { Name = request.Name.Trim(), Description = request.Description, Permissions = [.. (request.Permissions ?? []).Distinct()] };
        db.Add(role);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/v1/roles/{role.Id}", new RoleDto(role.Id, role.Name, role.Description, role.Permissions, false, 0, role.RowVersion));
    }

    private static async Task<Results<Ok<RoleDto>, NotFound, ValidationProblem>> UpdateRole(Guid id, RoleRequest request, PlatformDbContext db, CancellationToken ct)
    {
        var role = await db.Set<Role>().SingleOrDefaultAsync(r => r.Id == id, ct);
        if (role is null)
        {
            return TypedResults.NotFound();
        }

        var v = await ValidateRole(request, db, id, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        Concurrency.Expect(db, role, request.RowVersion);
        role.Name = request.Name.Trim();
        role.Description = request.Description;
        role.Permissions = [.. (request.Permissions ?? []).Distinct()];
        await db.SaveChangesAsync(ct);
        var users = await db.Set<UserRole>().CountAsync(ur => ur.RoleId == id, ct);
        return TypedResults.Ok(new RoleDto(role.Id, role.Name, role.Description, role.Permissions, role.IsSystem, users, role.RowVersion));
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteRole(Guid id, PlatformDbContext db, CancellationToken ct)
    {
        var role = await db.Set<Role>().SingleOrDefaultAsync(r => r.Id == id, ct);
        if (role is null)
        {
            return TypedResults.NotFound();
        }

        if (role.IsSystem || await db.Set<UserRole>().AnyAsync(ur => ur.RoleId == id, ct))
        {
            return TypedResults.Problem(title: "Standard roles and roles assigned to users cannot be deleted.", statusCode: StatusCodes.Status409Conflict);
        }

        db.Remove(role);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static IQueryable<UserListItem> ProjectUsers(IQueryable<User> q, DateTimeOffset now) => q.Select(u => new UserListItem(
        u.Id, u.Email, u.DisplayName, u.Status, u.IsTenantAdmin, u.AllCompanies,
        u.Roles.Select(r => r.RoleId).ToList(), u.Roles.Select(r => r.Role!.Name).ToList(),
        u.CompanyAccess.Select(c => c.CompanyId).ToList(), u.LastLoginAt, u.LockedUntil > now, u.RowVersion, u.MfaEnabled));

    private static async Task<PagedResult<UserListItem>> ListUsers([AsParameters] PageQuery page, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var q = db.Set<User>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            var term = $"%{page.Search.Trim()}%";
            q = q.Where(u => EF.Functions.ILike(u.Email, term) || EF.Functions.ILike(u.DisplayName, term));
        }

        return await ProjectUsers(q.OrderBy(u => u.DisplayName), clock.GetUtcNow()).ToPagedAsync(page, ct);
    }

    private static async Task ValidateAssignments(Validator v, IReadOnlyList<Guid>? roleIds, IReadOnlyList<Guid>? companyIds, bool allCompanies, PlatformDbContext db, CancellationToken ct)
    {
        var roles = (roleIds ?? []).Distinct().ToList();
        if (roles.Count > 0 && await db.Set<Role>().CountAsync(r => roles.Contains(r.Id), ct) != roles.Count)
        {
            v.Add("roleIds", "Unknown role.");
        }

        var companies = (companyIds ?? []).Distinct().ToList();
        if (companies.Count > 0 && await db.Set<Company>().CountAsync(c => companies.Contains(c.Id), ct) != companies.Count)
        {
            v.Add("companyIds", "Unknown company.");
        }

        v.Must(allCompanies || companies.Count > 0, "companyIds", "Pick at least one company, or allow all companies.");
    }

    private static void ApplyAssignments(User user, IReadOnlyList<Guid>? roleIds, IReadOnlyList<Guid>? companyIds, PlatformDbContext db)
    {
        var roles = (roleIds ?? []).Distinct().ToHashSet();
        foreach (var existing in user.Roles.Where(r => !roles.Contains(r.RoleId)).ToList())
        {
            db.Remove(existing);
        }

        foreach (var roleId in roles.Where(id => user.Roles.All(r => r.RoleId != id)))
        {
            db.Add(new UserRole { UserId = user.Id, RoleId = roleId });
        }

        var companies = user.AllCompanies ? [] : (companyIds ?? []).Distinct().ToHashSet();
        foreach (var existing in user.CompanyAccess.Where(c => !companies.Contains(c.CompanyId)).ToList())
        {
            db.Remove(existing);
        }

        foreach (var companyId in companies.Where(id => user.CompanyAccess.All(c => c.CompanyId != id)))
        {
            db.Add(new UserCompanyAccess { UserId = user.Id, CompanyId = companyId });
        }
    }

    private static async Task<Results<Created<UserListItem>, ValidationProblem>> CreateUser(
        CreateUserRequest request, PlatformDbContext db, PasswordService passwords, TimeProvider clock, CancellationToken ct)
    {
        var email = (request.Email ?? "").Trim();
        var v = new Validator().Required("email", email, 254).Required("displayName", request.DisplayName)
            .Must(email.Contains('@'), "email", "Enter a valid email.");
        foreach (var error in PasswordService.Validate(request.Password))
        {
            v.Add("password", error);
        }

        if (await db.Set<User>().AnyAsync(u => u.NormalizedEmail == email.ToLowerInvariant(), ct))
        {
            v.Add("email", "A user with this email already exists.");
        }

        await ValidateAssignments(v, request.RoleIds, request.CompanyIds, request.AllCompanies, db, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        var user = new User
        {
            Email = email,
            NormalizedEmail = email.ToLowerInvariant(),
            DisplayName = request.DisplayName.Trim(),
            IsTenantAdmin = request.IsTenantAdmin,
            AllCompanies = request.AllCompanies,
        };
        user.PasswordHash = passwords.Hash(user, request.Password);
        db.Add(user);
        ApplyAssignments(user, request.RoleIds, request.CompanyIds, db);
        await db.SaveChangesAsync(ct);

        var dto = await ProjectUsers(db.Set<User>().AsNoTracking().Where(u => u.Id == user.Id), clock.GetUtcNow()).SingleAsync(ct);
        return TypedResults.Created($"/api/v1/users/{user.Id}", dto);
    }

    private static async Task<Results<Ok<UserListItem>, NotFound, ValidationProblem>> UpdateUser(
        Guid id, UpdateUserRequest request, PlatformDbContext db, ITenantContext context, TimeProvider clock, CancellationToken ct)
    {
        var user = await db.Set<User>().Include(u => u.Roles).Include(u => u.CompanyAccess).SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        var v = new Validator().Required("displayName", request.DisplayName);
        if (id == context.UserId && (!request.IsTenantAdmin && user.IsTenantAdmin || request.Status != UserStatus.Active))
        {
            v.Add("isTenantAdmin", "You cannot remove your own admin access or deactivate yourself.");
        }

        await ValidateAssignments(v, request.RoleIds, request.CompanyIds, request.AllCompanies, db, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        Concurrency.Expect(db, user, request.RowVersion);
        user.DisplayName = request.DisplayName.Trim();
        user.Status = request.Status;
        user.IsTenantAdmin = request.IsTenantAdmin;
        user.AllCompanies = request.AllCompanies;
        ApplyAssignments(user, request.RoleIds, request.CompanyIds, db);
        if (user.Status != UserStatus.Active)
        {
            await RevokeSessions(db, user.Id, clock, ct);
        }

        await db.SaveChangesAsync(ct);
        var dto = await ProjectUsers(db.Set<User>().AsNoTracking().Where(u => u.Id == id), clock.GetUtcNow()).SingleAsync(ct);
        return TypedResults.Ok(dto);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> SetPassword(
        Guid id, SetPasswordRequest request, PlatformDbContext db, PasswordService passwords, TimeProvider clock, CancellationToken ct)
    {
        var user = await db.Set<User>().SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        var errors = PasswordService.Validate(request.NewPassword).ToArray();
        if (errors.Length > 0)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = errors });
        }

        await ReplacePasswordAsync(user, request.NewPassword, db, passwords, clock, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>
    /// An administrator sets someone else's password: unlocks the user, ends their sessions and cancels any unused
    /// "forgot password" link. Call it in the user's tenant scope, then save.
    /// </summary>
    internal static async Task ReplacePasswordAsync(User user, string newPassword, PlatformDbContext db, PasswordService passwords, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        user.PasswordHash = passwords.Hash(user, newPassword);
        user.LockedUntil = null;
        user.FailedLoginCount = 0;
        await RevokeSessions(db, user.Id, clock, ct);
        await db.Set<PasswordResetToken>().Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
    }
}
