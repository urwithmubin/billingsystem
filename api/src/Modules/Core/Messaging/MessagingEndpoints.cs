using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Core.Messaging;

public sealed record EmailSettingsDto(string Host, int Port, string Username, string FromAddress, string FromName, uint RowVersion);

/// <summary>The password is write-only: leave it out to keep the saved one.</summary>
public sealed record EmailSettingsRequest(string? Host, int? Port, string? Username, string? Password, string? FromAddress, string? FromName, uint? RowVersion);

public sealed record WhatsAppSettingsDto(string BusinessAccountId, string DisplayPhoneNumber, string? VerifiedName, string DefaultCountryCode,
    string TemplateStatus, string TemplateText, DateTimeOffset CheckedAt, uint RowVersion);

public sealed record WhatsAppSettingsRequest(string? BusinessAccountId, string? AccessToken, string? DefaultCountryCode, string? PhoneNumberId, string? Pin, uint? RowVersion);

/// <summary><see cref="PlatformEmail"/> says whether e-mail goes out from the platform's account while the tenant has none.</summary>
public sealed record MessagingSettingsDto(EmailSettingsDto? Email, WhatsAppSettingsDto? WhatsApp, bool PlatformEmail);

/// <summary>Connecting stops at a question when the account has several numbers, or the number is not registered yet.</summary>
public sealed record WhatsAppConnectResult(WhatsAppSettingsDto? Settings, IReadOnlyList<WhatsAppNumber>? ChooseNumber, bool NeedsPin);

public sealed record TestMessageRequest(string? To);

public sealed record TestMessageResult(bool Sent, string? Error);

/// <summary>
/// The tenant's own e-mail and WhatsApp accounts. Only tenant admins: whoever sets the mail server can read everything
/// sent through it, password reset links included.
/// </summary>
public static class MessagingEndpoints
{
    internal static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/messaging").WithTags("Messaging").AddEndpointFilter(async (context, next) =>
            await context.HttpContext.RequestServices.GetRequiredService<IAccessControl>().IsTenantAdminAsync(context.HttpContext.RequestAborted)
                ? await next(context)
                : Results.Problem(title: "Only an administrator can change how messages are sent.", statusCode: StatusCodes.Status403Forbidden));

        group.MapGet("/settings", async (MessagingService messaging, SmtpTransport smtp, CancellationToken ct) =>
            new MessagingSettingsDto(ToDto(await messaging.EmailAsync(ct)), ToDto(await messaging.WhatsAppAsync(ct)), smtp.PlatformAccount() is not null));

        group.MapPut("/email", SaveEmail);
        group.MapDelete("/email", (PlatformDbContext db, MessagingService messaging, CancellationToken ct) => Remove(db, messaging.EmailAsync(ct), ct));
        group.MapPost("/email/test", TestEmail);

        group.MapPut("/whatsapp", ConnectWhatsApp);
        group.MapDelete("/whatsapp", (PlatformDbContext db, MessagingService messaging, CancellationToken ct) => Remove(db, messaging.WhatsAppAsync(ct), ct));
        group.MapPost("/whatsapp/refresh", async (MessagingService messaging, PlatformDbContext db, CancellationToken ct) =>
        {
            if (await messaging.WhatsAppAsync(ct) is not { } settings) return Results.NotFound();
            try
            {
                await messaging.RefreshTemplateAsync(settings, ct);
            }
            catch (DeliveryException ex)
            {
                throw new BusinessRuleException(ex.Message);
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(settings));
        });
        group.MapPost("/whatsapp/test", TestWhatsApp);
    }

    // ---------- E-mail ----------

    /// <summary>Signs in to the mail server before saving, so a wrong password shows here and not days later in the log.</summary>
    private static async Task<IResult> SaveEmail(EmailSettingsRequest r, PlatformDbContext db, MessagingService messaging, SmtpTransport smtp,
        SecretProtector secrets, CancellationToken ct)
    {
        var current = await messaging.EmailAsync(ct);
        var host = r.Host?.Trim().ToLowerInvariant();
        var from = r.FromAddress?.Trim();
        var username = string.IsNullOrWhiteSpace(r.Username) ? from : r.Username.Trim();
        var v = new Validator().Required("host", host, 253).Required("fromAddress", from, 320).Required("fromName", r.FromName, 100)
            .MaxLength("username", username, 320).MaxLength("password", r.Password, 300)
            .Must(string.IsNullOrEmpty(host) || Uri.CheckHostName(host) != UriHostNameType.Unknown, "host", "Enter a server name such as smtp.example.com.")
            .Must(r.Port is > 0 and <= 65535, "port", "Enter a port, usually 587.")
            .Must(string.IsNullOrEmpty(from) || MailAddress(from), "fromAddress", "Enter an e-mail address.");
        // The saved password goes only to the server it was entered for.
        var keeps = current is not null && string.IsNullOrEmpty(r.Password);
        if (current is null || current.Host != host || current.Username != username)
            v.Must(!string.IsNullOrEmpty(r.Password), "password", current is null ? "Required." : "Enter the password again when the server or username changes.");
        if (!v.IsValid) return Results.ValidationProblem(v.Errors);

        var settings = current ?? new EmailSettings { Host = "", Username = "", PasswordEncrypted = "", FromAddress = "", FromName = "" };
        if (current is not null) Concurrency.Expect(db, current, r.RowVersion);
        settings.Host = host!;
        settings.Port = r.Port!.Value;
        settings.Username = username!;
        settings.FromAddress = from!;
        settings.FromName = r.FromName!.Trim();
        if (!keeps) settings.PasswordEncrypted = secrets.Protect(r.Password!);
        try
        {
            await smtp.VerifyAsync(messaging.Account(settings), ct);
        }
        catch (DeliveryException ex)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { [ex.Field ?? "host"] = [ex.Message] });
        }

        if (current is null) db.Add(settings);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(settings));
    }

    private static async Task<IResult> TestEmail(TestMessageRequest r, PlatformDbContext db, MessagingService messaging, ITenantContext tenant,
        TimeProvider clock, CancellationToken ct)
    {
        if (await messaging.EmailAsync(ct) is not { } settings) throw new BusinessRuleException("Save the e-mail account first.");
        if (string.IsNullOrWhiteSpace(r.To) || !MailAddress(r.To.Trim()))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["to"] = ["Enter an e-mail address."] });
        return await TestAsync(new EmailMessage
        {
            To = r.To.Trim(), Subject = "Test e-mail", Category = "test",
            Body = $"This is a test from {settings.FromName}.\n\nYour e-mail account works: approvals, reports and invoices will be sent from {settings.FromAddress}.\n",
        }, db, messaging, tenant, clock, ct);
    }

    // ---------- WhatsApp ----------

    /// <summary>
    /// The tenant gives the account id and a token. The rest is done here: find the number, register it when needed, and
    /// submit the invoice message for WhatsApp's approval.
    /// </summary>
    private static async Task<IResult> ConnectWhatsApp(WhatsAppSettingsRequest r, PlatformDbContext db, MessagingService messaging, IWhatsAppClient whatsApp,
        SecretProtector secrets, TimeProvider clock, CancellationToken ct)
    {
        var current = await messaging.WhatsAppAsync(ct);
        var account = r.BusinessAccountId?.Trim();
        var token = r.AccessToken?.Trim();
        var country = (r.DefaultCountryCode ?? "").Trim().TrimStart('+');
        var v = new Validator().Required("businessAccountId", account, 30).MaxLength("accessToken", token, 2000)
            .Must(string.IsNullOrEmpty(account) || account.All(char.IsAsciiDigit), "businessAccountId", "The account id is a number, shown in WhatsApp Manager.")
            .Must(country.Length is >= 1 and <= 3 && country.All(char.IsAsciiDigit) && country[0] != '0', "defaultCountryCode", "Enter a country code such as 91.")
            .Must(string.IsNullOrEmpty(r.Pin) || (r.Pin.Length == 6 && r.Pin.All(char.IsAsciiDigit)), "pin", "The PIN has six digits.")
            .Must(!string.IsNullOrEmpty(token) || (current is not null && current.BusinessAccountId == account), "accessToken",
                current is null ? "Required." : "Enter the token for this account.");
        if (!v.IsValid) return Results.ValidationProblem(v.Errors);

        string status;
        WhatsAppNumber number;
        try
        {
            if (string.IsNullOrEmpty(token)) token = secrets.Unprotect(current!.AccessTokenEncrypted);
            var numbers = await whatsApp.NumbersAsync(account!, token, ct);
            if (numbers.Count == 0) return Invalid("businessAccountId", "This account has no phone number yet. Add one in WhatsApp Manager.");
            // A choice made before is kept, unless the form asks for another number.
            var wanted = r.PhoneNumberId ?? (current?.BusinessAccountId == account ? current?.PhoneNumberId : null);
            var match = numbers.Count == 1 ? numbers[0] : numbers.SingleOrDefault(n => n.Id == wanted);
            if (match is null) return Results.Ok(new WhatsAppConnectResult(null, numbers, false));
            number = match;

            if (!number.IsConnected)
            {
                if (string.IsNullOrEmpty(r.Pin)) return Results.Ok(new WhatsAppConnectResult(null, numbers.Count > 1 ? numbers : null, true));
                await whatsApp.RegisterAsync(number.Id, r.Pin, token, ct);
            }

            status = await whatsApp.EnsureTemplateAsync(account!, WhatsAppTemplate.Invoice, token, ct);
        }
        catch (DeliveryException ex)
        {
            return Invalid(ex.Field ?? "businessAccountId", ex.Message);
        }

        var settings = current ?? new WhatsAppSettings
        {
            BusinessAccountId = "", AccessTokenEncrypted = "", PhoneNumberId = "", DisplayPhoneNumber = "", DefaultCountryCode = "", TemplateStatus = "",
        };
        if (current is not null) Concurrency.Expect(db, current, r.RowVersion);
        settings.BusinessAccountId = account!;
        if (!string.IsNullOrEmpty(r.AccessToken)) settings.AccessTokenEncrypted = secrets.Protect(token);
        settings.PhoneNumberId = number.Id;
        settings.DisplayPhoneNumber = number.DisplayPhoneNumber;
        settings.VerifiedName = number.VerifiedName;
        settings.DefaultCountryCode = country;
        settings.TemplateStatus = status;
        settings.CheckedAt = clock.GetUtcNow();
        if (current is null) db.Add(settings);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new WhatsAppConnectResult(ToDto(settings), null, false));
    }

    private static async Task<IResult> TestWhatsApp(TestMessageRequest r, PlatformDbContext db, MessagingService messaging, ITenantContext tenant,
        TimeProvider clock, CancellationToken ct)
    {
        if (await messaging.WhatsAppAsync(ct) is not { } settings) throw new BusinessRuleException("Connect WhatsApp first.");
        if (MessagingService.NormalizeNumber(r.To, settings.DefaultCountryCode) is not { } to) return Invalid("to", "Enter a WhatsApp number.");
        var template = WhatsAppTemplate.Invoice;
        return await TestAsync(new EmailMessage
        {
            Channel = MessageChannel.WhatsApp, To = to, Subject = "Test message", Category = "test",
            Body = template.Render(template.Samples), TemplateName = template.Name, TemplateValues = new Dictionary<string, string>(template.Samples),
        }, db, messaging, tenant, clock, ct);
    }

    // ---------- Shared ----------

    /// <summary>Sends straight away, so the admin sees the outcome, and logs it like any other message.</summary>
    private static async Task<IResult> TestAsync(EmailMessage message, PlatformDbContext db, MessagingService messaging, ITenantContext tenant,
        TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        message.TenantId = tenant.TenantId;
        message.TriggeredBy = tenant.UserName;
        message.CreatedAt = message.NextAttemptAt = now;
        message.Attempts = 1;
        try
        {
            await messaging.DeliverAsync(message, ct);
            message.Status = EmailStatus.Sent;
            message.SentAt = clock.GetUtcNow();
        }
        catch (DeliveryException ex)
        {
            message.Status = EmailStatus.Failed;
            message.LastError = Email.EmailDispatcher.Shorten(ex.Message);
        }

        db.Add(message);
        await db.SaveChangesAsync(CancellationToken.None);
        return Results.Ok(new TestMessageResult(message.Status == EmailStatus.Sent, message.LastError));
    }

    private static async Task<IResult> Remove<T>(PlatformDbContext db, Task<T?> settings, CancellationToken ct) where T : class
    {
        if (await settings is not { } found) return Results.NotFound();
        db.Remove(found);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static IResult Invalid(string field, string message) => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>A plain address, without a display name.</summary>
    public static bool MailAddress(string text) => MailboxAddress.TryParse(text, out var parsed) && parsed.Address == text && text.Contains('@');

    private static EmailSettingsDto? ToDto(EmailSettings? s) => s is null ? null : new(s.Host, s.Port, s.Username, s.FromAddress, s.FromName, s.RowVersion);

    private static WhatsAppSettingsDto? ToDto(WhatsAppSettings? s) => s is null ? null : new(s.BusinessAccountId, s.DisplayPhoneNumber, s.VerifiedName,
        s.DefaultCountryCode, s.TemplateStatus, WhatsAppTemplate.Invoice.Text, s.CheckedAt, s.RowVersion);
}
