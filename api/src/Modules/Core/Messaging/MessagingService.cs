using Microsoft.EntityFrameworkCore;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Core.Messaging;

/// <summary>Reads the current tenant's accounts and hands messages over to them.</summary>
public sealed class MessagingService(PlatformDbContext db, SecretProtector secrets, SmtpTransport smtp, IWhatsAppClient whatsApp, TimeProvider clock)
{
    public const string NoEmailAccount = "There is no e-mail account to send from. Add one under Settings, E-mail & WhatsApp.";
    public const string NoWhatsAppAccount = "WhatsApp is not connected. Connect it under Settings, E-mail & WhatsApp.";

    public Task<EmailSettings?> EmailAsync(CancellationToken ct) => db.Set<EmailSettings>().SingleOrDefaultAsync(ct);

    public Task<WhatsAppSettings?> WhatsAppAsync(CancellationToken ct) => db.Set<WhatsAppSettings>().SingleOrDefaultAsync(ct);

    public SmtpAccount Account(EmailSettings s) =>
        new(s.Host, s.Port, s.Username, secrets.Unprotect(s.PasswordEncrypted), s.FromAddress, s.FromName, RequireTls: true, Trusted: false);

    /// <summary>
    /// Sends one message and records on it which account was used. Returns false when there is no account at all.
    /// Runs in the tenant's scope, except for messages that belong to no tenant.
    /// </summary>
    public async Task<bool> DeliverAsync(EmailMessage message, CancellationToken ct)
    {
        if (message.Channel == MessageChannel.WhatsApp)
        {
            if (await WhatsAppAsync(ct) is not { } wa) return false;
            message.SentFrom = wa.DisplayPhoneNumber;
            message.ProviderMessageId = await whatsApp.SendAsync(wa.PhoneNumberId, message.To, message.TemplateName!, message.TemplateValues ?? [],
                secrets.Unprotect(wa.AccessTokenEncrypted), ct);
            return true;
        }

        var own = message.TenantId is null || MessageCategories.IsFromPlatform(message.Category) ? null : await EmailAsync(ct);
        var account = own is not null ? Account(own) : smtp.PlatformAccount();
        if (account is null) return false;
        message.SentFrom = account.FromAddress;
        await smtp.SendAsync(account, message, ct);
        return true;
    }

    /// <summary>Asks WhatsApp for the template's current review state. The caller saves.</summary>
    public async Task RefreshTemplateAsync(WhatsAppSettings settings, CancellationToken ct)
    {
        settings.TemplateStatus = await whatsApp.EnsureTemplateAsync(settings.BusinessAccountId, WhatsAppTemplate.Invoice, secrets.Unprotect(settings.AccessTokenEncrypted), ct);
        settings.CheckedAt = clock.GetUtcNow();
    }

    /// <summary>
    /// A number as WhatsApp wants it: digits with the country code. Returns null when it cannot be one. A number written
    /// without "+" or "00" and no longer than a national number gets the tenant's country code.
    /// </summary>
    public static string? NormalizeNumber(string? input, string defaultCountryCode)
    {
        var text = (input ?? "").Trim();
        if (text.Any(c => !char.IsAsciiDigit(c) && c is not ('+' or ' ' or '-' or '(' or ')' or '.'))) return null;
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        if (text.StartsWith('+')) { }
        else if (digits.StartsWith("00", StringComparison.Ordinal)) digits = digits[2..];
        else
        {
            digits = digits.TrimStart('0');
            if (digits.Length <= 10) digits = defaultCountryCode + digits;
        }

        return digits.Length is >= 8 and <= 15 && digits[0] != '0' ? digits : null;
    }
}
