using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Auth.Domain;

public sealed class User : TenantEntity
{
    public required string Email { get; set; }

    /// <summary>Lower-cased email used for sign-in lookups; unique per tenant.</summary>
    public required string NormalizedEmail { get; set; }
    public required string DisplayName { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public UserStatus Status { get; set; } = UserStatus.Active;
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public bool IsTenantAdmin { get; set; }

    /// <summary>Platform operator (super-admin) who onboards and suspends tenants. Only users of the platform tenant.</summary>
    public bool IsPlatformAdmin { get; set; }

    /// <summary>When false the user only sees the companies listed in <see cref="CompanyAccess"/>.</summary>
    public bool AllCompanies { get; set; } = true;
    public List<UserRole> Roles { get; set; } = [];
    public List<UserCompanyAccess> CompanyAccess { get; set; } = [];
}

public sealed class Role : TenantEntity
{
    public required string Name { get; set; }
    public string? Description { get; set; }

    /// <summary>Permission codes from <see cref="Platform.SharedKernel.Security.Permissions"/>.</summary>
    public List<string> Permissions { get; set; } = [];

    /// <summary>Created at tenant setup; can be edited but not deleted.</summary>
    public bool IsSystem { get; set; }
}

[NotAudited]
public sealed class UserRole : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
}

[NotAudited]
public sealed class UserCompanyAccess : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid CompanyId { get; set; }
}

public enum UserStatus
{
    Active = 1,
    Inactive = 2,
}

[NotAudited]
/// <summary>Only a SHA-256 hash of the refresh token is stored. Tokens rotate on every use.</summary>
public sealed class RefreshToken : TenantEntity
{
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
    public string? CreatedByIp { get; set; }
}

[NotAudited]
public sealed class LoginHistory : TenantEntity
{
    public Guid? UserId { get; set; }
    public required string Email { get; set; }
    public bool Succeeded { get; set; }
    public string? FailureReason { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
}
