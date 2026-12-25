using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;

namespace Platform.SharedKernel.Notifications;

public enum EmailStatus
{
    Pending = 1,
    Sent = 2,
    Failed = 3,

    /// <summary>There was no account to send it from, so it was never handed to anyone.</summary>
    NotSent = 4,
}

public enum MessageChannel
{
    Email = 1,
    WhatsApp = 2,
}

/// <summary>
/// Transactional outbox and log for e-mail and WhatsApp messages. Rows are written in the same transaction as the business change that caused
/// them, then sent by a background dispatcher with retries. Not tenant-filtered (the dispatcher works across
/// tenants), so tenant-facing reads must filter on <see cref="TenantId"/> explicitly.
/// </summary>
[NotAudited]
public sealed class EmailMessage : Entity
{
    public Guid? TenantId { get; set; }
    public MessageChannel Channel { get; set; } = MessageChannel.Email;

    /// <summary>An e-mail address, or for WhatsApp the full number in digits with its country code.</summary>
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

    /// <summary>The account the message went out from: an e-mail address or a WhatsApp number.</summary>
    public string? SentFrom { get; set; }

    /// <summary>The user whose action caused the message; empty for background jobs.</summary>
    public string? TriggeredBy { get; set; }

    /// <summary>The id WhatsApp gave the message, for tracing it with Meta.</summary>
    public string? ProviderMessageId { get; set; }

    /// <summary>WhatsApp only: the approved template and its values. <see cref="Body"/> holds the text as the recipient reads it.</summary>
    public string? TemplateName { get; set; }
    public Dictionary<string, string>? TemplateValues { get; set; }

    /// <summary>Optional single attachment (scheduled reports). Kept small: at most 10 MB.</summary>
    public string? AttachmentName { get; set; }
    public string? AttachmentContentType { get; set; }
    public byte[]? AttachmentContent { get; set; }
}

/// <summary>Message categories that are treated specially.</summary>
public static class MessageCategories
{
    public const string PasswordReset = "auth.password_reset";
    public const string SignupVerify = "onboarding.verify";

    /// <summary>These carry a sign-in link, so the log never shows their text and they cannot be sent again.</summary>
    public static bool IsConfidential(string? category) => category is PasswordReset or SignupVerify;

    /// <summary>Messages between a tenant and the platform operator always go out from the platform's own account.</summary>
    public static bool IsFromPlatform(string? category) => category?.StartsWith("onboarding.", StringComparison.Ordinal) == true;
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
        b.Property(x => x.Channel).HasDefaultValue(MessageChannel.Email).HasSentinel((MessageChannel)0);
        b.Property(x => x.SentFrom).HasMaxLength(320);
        b.Property(x => x.TriggeredBy).HasMaxLength(200);
        b.Property(x => x.ProviderMessageId).HasMaxLength(200);
        b.Property(x => x.TemplateName).HasMaxLength(100);
        b.Property(x => x.TemplateValues).HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web),
            v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, JsonSerializerOptions.Web),
            new ValueComparer<Dictionary<string, string>?>((a, c) => ReferenceEquals(a, c), v => v == null ? 0 : v.Count, v => v));
        b.Property(x => x.LastError).HasMaxLength(1000);
        b.Property(x => x.AttachmentName).HasMaxLength(200);
        b.Property(x => x.AttachmentContentType).HasMaxLength(100);
        b.HasIndex(x => new { x.Status, x.NextAttemptAt });
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
    }
}

/// <summary>Queues e-mail and WhatsApp messages in the current unit of work; it is sent after the caller's SaveChanges commits.</summary>
public interface IEmailOutbox
{
    void Enqueue(string to, string subject, string body, string? category = null);

    void Enqueue(string to, string subject, string body, string? category, EmailAttachment attachment);

    /// <summary>Queues a WhatsApp template message. <paramref name="text"/> is the rendered text, kept for the log.</summary>
    void EnqueueWhatsApp(string to, string subject, string text, string templateName, Dictionary<string, string> values, string category);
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
