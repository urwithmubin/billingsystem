using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Auth.Onboarding;

/// <summary>
/// A self-service trial sign-up waiting for its e-mail to be confirmed (PRD section 42). Belongs to no tenant yet, so it
/// has no row-level security; only the hashed password and hashed link token are kept.
/// </summary>
public sealed class Signup : Entity
{
    public required string Code { get; set; }
    public required string CompanyName { get; set; }
    public required string AdminName { get; set; }
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? TenantId { get; set; }
    public string? RequestedByIp { get; set; }
}

public enum UpgradeRequestStatus
{
    Pending = 1,
    Approved = 2,
    Declined = 3,
    Cancelled = 4,
}

/// <summary>
/// A tenant admin's request to move to another plan, decided by a platform admin. Read across tenants by platform
/// admins, so it is not a tenant entity: tenant endpoints filter on <see cref="TenantId"/> themselves.
/// </summary>
public sealed class UpgradeRequest : Entity
{
    public Guid TenantId { get; set; }
    public Guid PlanId { get; set; }
    public Guid? FromPlanId { get; set; }
    public Guid RequestedByUserId { get; set; }
    public string RequestedByName { get; set; } = "";
    public string RequestedByEmail { get; set; } = "";
    public string? Note { get; set; }
    public UpgradeRequestStatus Status { get; set; } = UpgradeRequestStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecidedByName { get; set; }
    public string? DecisionNote { get; set; }
}

internal sealed class SignupConfiguration : IEntityTypeConfiguration<Signup>
{
    public void Configure(EntityTypeBuilder<Signup> b)
    {
        b.ToTable("signups", "auth");
        b.Property(x => x.Code).HasMaxLength(20);
        b.Property(x => x.CompanyName).HasMaxLength(200);
        b.Property(x => x.AdminName).HasMaxLength(100);
        b.Property(x => x.Email).HasMaxLength(320);
        b.Property(x => x.TokenHash).HasMaxLength(64);
        b.Property(x => x.RequestedByIp).HasMaxLength(45);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.Code);
    }
}

internal sealed class UpgradeRequestConfiguration : IEntityTypeConfiguration<UpgradeRequest>
{
    public void Configure(EntityTypeBuilder<UpgradeRequest> b)
    {
        b.ToTable("upgrade_requests", "auth");
        b.Property(x => x.RequestedByName).HasMaxLength(200);
        b.Property(x => x.RequestedByEmail).HasMaxLength(320);
        b.Property(x => x.Note).HasMaxLength(1000);
        b.Property(x => x.DecidedByName).HasMaxLength(200);
        b.Property(x => x.DecisionNote).HasMaxLength(1000);
        b.HasIndex(x => new { x.TenantId, x.Status });
    }
}
