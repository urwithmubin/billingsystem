using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Platform.Modules.Core.Persistence;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Core.Messaging;

/// <summary>A tenant's own mail account. At most one per tenant; without it the platform's account is used.</summary>
public sealed class EmailSettings : TenantEntity
{
    public required string Host { get; set; }
    public int Port { get; set; } = 587;
    public required string Username { get; set; }
    public required string PasswordEncrypted { get; set; }
    public required string FromAddress { get; set; }
    public required string FromName { get; set; }
}

/// <summary>
/// A tenant's WhatsApp Business account (Meta Cloud API). At most one per tenant. The tenant supplies the account id
/// and an access token; the number and the message template are looked up or created through the API.
/// </summary>
public sealed class WhatsAppSettings : TenantEntity
{
    public required string BusinessAccountId { get; set; }
    public required string AccessTokenEncrypted { get; set; }
    public required string PhoneNumberId { get; set; }
    public required string DisplayPhoneNumber { get; set; }
    public string? VerifiedName { get; set; }

    /// <summary>Added to customer numbers that were saved without a country code, e.g. "91".</summary>
    public required string DefaultCountryCode { get; set; }

    /// <summary>Meta's review state of the invoice template: APPROVED, PENDING, REJECTED, PAUSED…</summary>
    public required string TemplateStatus { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
}

internal sealed class EmailSettingsConfiguration : IEntityTypeConfiguration<EmailSettings>
{
    public void Configure(EntityTypeBuilder<EmailSettings> b)
    {
        b.ToTable("email_settings", CoreSchema.Name);
        b.Property(x => x.Host).HasMaxLength(253);
        b.Property(x => x.Username).HasMaxLength(320);
        b.Property(x => x.PasswordEncrypted).HasMaxLength(2000);
        b.Property(x => x.FromAddress).HasMaxLength(320);
        b.Property(x => x.FromName).HasMaxLength(100);
        b.HasIndex(x => x.TenantId).IsUnique();
    }
}

internal sealed class WhatsAppSettingsConfiguration : IEntityTypeConfiguration<WhatsAppSettings>
{
    public void Configure(EntityTypeBuilder<WhatsAppSettings> b)
    {
        b.ToTable("whatsapp_settings", CoreSchema.Name);
        b.Property(x => x.BusinessAccountId).HasMaxLength(30);
        b.Property(x => x.AccessTokenEncrypted).HasMaxLength(4000);
        b.Property(x => x.PhoneNumberId).HasMaxLength(30);
        b.Property(x => x.DisplayPhoneNumber).HasMaxLength(30);
        b.Property(x => x.VerifiedName).HasMaxLength(200);
        b.Property(x => x.DefaultCountryCode).HasMaxLength(4);
        b.Property(x => x.TemplateStatus).HasMaxLength(30);
        b.HasIndex(x => x.TenantId).IsUnique();
    }
}
