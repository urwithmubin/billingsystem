using System.Net;
using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Core.Email;

public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>When false nothing is queued.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Runs the background sender in this process.</summary>
    public bool DispatchEnabled { get; set; } = true;
    public string From { get; set; } = "no-reply@billing.local";
    public string FromName { get; set; } = "Billing Platform";

    /// <summary>Base URL of the web app, used for links in e-mails.</summary>
    public string AppUrl { get; set; } = "http://localhost:5173";
    public int MaxAttempts { get; set; } = 5;
    public int PollSeconds { get; set; } = 15;
    public SmtpOptions Smtp { get; set; } = new();
}

public sealed class SmtpOptions
{
    /// <summary>Empty means "log e-mails instead of sending them".</summary>
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool EnableSsl { get; set; } = true;
}

internal sealed class EmailOutbox(PlatformDbContext db, ITenantContext tenant, TimeProvider clock, IOptions<EmailOptions> options) : IEmailOutbox
{
    public const int MaxAttachmentBytes = 10 * 1024 * 1024;

    public void Enqueue(string to, string subject, string body, string? category = null) => Add(to, subject, body, category, null);

    public void Enqueue(string to, string subject, string body, string? category, EmailAttachment attachment)
    {
        if (attachment.Content.Length > MaxAttachmentBytes)
        {
            throw new Platform.SharedKernel.Domain.BusinessRuleException("The attachment is larger than 10 MB. Narrow the report.");
        }

        Add(to, subject, body, category, attachment);
    }

    private void Add(string to, string subject, string body, string? category, EmailAttachment? attachment)
    {
        if (!options.Value.Enabled || string.IsNullOrWhiteSpace(to)) return;
        var now = clock.GetUtcNow();
        db.Add(new EmailMessage
        {
            TenantId = tenant.TenantId, To = to.Trim(), Subject = subject.Length > 300 ? subject[..300] : subject, Body = body, Category = category,
            CreatedAt = now, NextAttemptAt = now,
            AttachmentName = attachment?.FileName, AttachmentContentType = attachment?.ContentType, AttachmentContent = attachment?.Content,
        });
    }
}

internal sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        using var client = new SmtpClient(o.Smtp.Host, o.Smtp.Port) { EnableSsl = o.Smtp.EnableSsl };
        if (!string.IsNullOrEmpty(o.Smtp.Username)) client.Credentials = new NetworkCredential(o.Smtp.Username, o.Smtp.Password);
        using var mail = new MailMessage(new MailAddress(o.From, o.FromName), new MailAddress(message.To)) { Subject = message.Subject, Body = message.Body };
        if (message.AttachmentContent is { } content && message.AttachmentName is { } name)
        {
            mail.Attachments.Add(new Attachment(new MemoryStream(content), name, message.AttachmentContentType ?? "application/octet-stream"));
        }

        await client.SendMailAsync(mail, ct);
    }
}

internal sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        logger.LogInformation("E-mail to {To}: {Subject}{Attachment}\n{Body}", message.To, message.Subject,
            message.AttachmentName is null ? "" : $" [attachment {message.AttachmentName}, {message.AttachmentContent?.Length ?? 0} bytes]", message.Body);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Sends queued e-mail. Each pass claims a batch with FOR UPDATE SKIP LOCKED (so several API instances can run it),
/// pushing the claimed rows' next attempt into the future as a lease; failures back off exponentially until
/// <see cref="EmailOptions.MaxAttempts"/>, then the message is marked failed.
/// </summary>
public sealed class EmailDispatcher(IServiceScopeFactory scopes, IOptions<EmailOptions> options, TimeProvider clock, ILogger<EmailDispatcher> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.DispatchEnabled) return;
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                while (await DispatchBatchAsync(stoppingToken) > 0)
                {
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "E-mail dispatch pass failed.");
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.Value.PollSeconds)), stoppingToken);
        }
    }

    public async Task<int> DispatchBatchAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var ids = await db.Database.SqlQuery<Guid>($"""
            UPDATE core.email_outbox SET next_attempt_at = now() + interval '5 minutes'
            WHERE id IN (SELECT id FROM core.email_outbox WHERE status = 1 AND next_attempt_at <= now()
                         ORDER BY created_at LIMIT 20 FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(ct);
        if (ids.Count == 0) return 0;

        foreach (var message in await db.Set<EmailMessage>().Where(m => ids.Contains(m.Id)).ToListAsync(ct))
        {
            message.Attempts++;
            try
            {
                await sender.SendAsync(message, ct);
                message.Status = EmailStatus.Sent;
                message.SentAt = clock.GetUtcNow();
                message.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.LastError = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
                if (message.Attempts >= options.Value.MaxAttempts) message.Status = EmailStatus.Failed;
                else message.NextAttemptAt = clock.GetUtcNow().AddMinutes(Math.Pow(2, message.Attempts));
                logger.LogWarning("E-mail {Id} to {To} failed (attempt {Attempt}): {Error}", message.Id, message.To, message.Attempts, message.LastError);
            }
        }

        await db.SaveChangesAsync(ct);
        return ids.Count;
    }
}
