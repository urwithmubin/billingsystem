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
}

public enum UserStatus
{
    Active = 1,
    Inactive = 2,
}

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

public sealed class LoginHistory : TenantEntity
{
    public Guid? UserId { get; set; }
    public required string Email { get; set; }
    public bool Succeeded { get; set; }
    public string? FailureReason { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
}
