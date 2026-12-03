using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;

namespace Platform.SharedKernel.Notifications;

public enum EmailStatus
{
    Pending = 1,
    Sent = 2,
    Failed = 3,
}

/// <summary>
/// Transactional outbox for e-mail. Rows are written in the same transaction as the business change that caused
/// them, then sent by a background dispatcher with retries. Not tenant-filtered (the dispatcher works across
/// tenants), so tenant-facing reads must filter on <see cref="TenantId"/> explicitly.
/// </summary>
[NotAudited]
public sealed class EmailMessage : Entity
{
    public Guid? TenantId { get; set; }
    public required string To { get; set; }
    public required string Subject { get; set; }
    public required string Body { get; set; }

    /// <summary>What caused the e-mail, e.g. "approval.pending", for the log screen.</summary>
    public string? Category { get; set; }
    public EmailStatus Status { get; set; } = EmailStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? LastError { get; set; }

    /// <summary>Optional single attachment (scheduled reports). Kept small: at most 10 MB.</summary>
    public string? AttachmentName { get; set; }
    public string? AttachmentContentType { get; set; }
    public byte[]? AttachmentContent { get; set; }
}

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

internal sealed class EmailMessageConfiguration : IEntityTypeConfiguration<EmailMessage>
{
    public void Configure(EntityTypeBuilder<EmailMessage> b)
    {
        b.ToTable("email_outbox", "core");
        b.Property(x => x.To).HasMaxLength(320);
        b.Property(x => x.Subject).HasMaxLength(300);
        b.Property(x => x.Category).HasMaxLength(50);
        b.Property(x => x.LastError).HasMaxLength(1000);
        b.Property(x => x.AttachmentName).HasMaxLength(200);
        b.Property(x => x.AttachmentContentType).HasMaxLength(100);
        b.HasIndex(x => new { x.Status, x.NextAttemptAt });
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
    }
}

/// <summary>Queues e-mail in the current unit of work; it is sent after the caller's SaveChanges commits.</summary>
public interface IEmailOutbox
{
    void Enqueue(string to, string subject, string body, string? category = null);

    void Enqueue(string to, string subject, string body, string? category, EmailAttachment attachment);
}

/// <summary>Delivers one message (SMTP in production, a log line in development).</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

public sealed record EmailRecipient(Guid UserId, string Email, string Name);

/// <summary>Looks up who should hear about an approval. Implemented by the Auth module, which owns users and roles.</summary>
public interface IApproverDirectory
{
    /// <summary>
    /// Active users who can act at a level: the named user, else holders of the role, else holders of the
    /// permission with access to the company. Tenant admins are used only when nobody else qualifies.
    /// </summary>
    Task<List<EmailRecipient>> ApproversAsync(Guid? userId, Guid? roleId, string permission, Guid? companyId, CancellationToken ct);

    Task<EmailRecipient?> UserAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Whether an active user could act at a level routed to <paramref name="targetUserId"/> /
    /// <paramref name="targetRoleId"/> / <paramref name="permission"/>; used for delegated approvals.
    /// </summary>
    Task<List<EmailRecipient>> ActiveUsersAsync(CancellationToken ct);

    Task<bool> IsApproverAsync(Guid userId, Guid? targetUserId, Guid? targetRoleId, string permission, Guid? companyId, CancellationToken ct);
}
