using Platform.SharedKernel.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Modules.Core.Messaging;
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

    /// <summary>
    /// Lets tenants use a mail server on a private network, on any port and without encryption. Only for tests and for
    /// installations where every tenant is trusted.
    /// </summary>
    public bool AllowPrivateHosts { get; set; }
}

public sealed class SmtpOptions
{
    /// <summary>Empty means the platform has no account: only tenants with their own can send, the rest is written to the application log.</summary>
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

    public void EnqueueWhatsApp(string to, string subject, string text, string templateName, Dictionary<string, string> values, string category)
    {
        if (!options.Value.Enabled) return;
        var now = clock.GetUtcNow();
        db.Add(new EmailMessage
        {
            TenantId = tenant.TenantId, Channel = MessageChannel.WhatsApp, To = to, Subject = subject, Body = text, Category = category,
            TemplateName = templateName, TemplateValues = values, TriggeredBy = tenant.UserName, CreatedAt = now, NextAttemptAt = now,
        });
    }

    private void Add(string to, string subject, string body, string? category, EmailAttachment? attachment)
    {
        if (!options.Value.Enabled || string.IsNullOrWhiteSpace(to)) return;
        var now = clock.GetUtcNow();
        db.Add(new EmailMessage
        {
            TenantId = tenant.TenantId, To = to.Trim(), Subject = subject.Length > 300 ? subject[..300] : subject, Body = body, Category = category,
            TriggeredBy = tenant.UserName, CreatedAt = now, NextAttemptAt = now,
            AttachmentName = attachment?.FileName, AttachmentContentType = attachment?.ContentType, AttachmentContent = attachment?.Content,
        });
    }
}

/// <summary>
/// Sends queued e-mail and WhatsApp messages from the tenant's own account, or the platform's. Each pass claims a batch with FOR UPDATE SKIP LOCKED (so several API instances can run it),
/// pushing the claimed rows' next attempt into the future as a lease; failures back off exponentially until
/// <see cref="EmailOptions.MaxAttempts"/>, then the message is marked failed.
/// </summary>
public sealed class EmailDispatcher(IServiceScopeFactory scopes, IOptions<EmailOptions> options, TimeProvider clock, ILogger<EmailDispatcher> logger, IServiceProvider services)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.DispatchEnabled) return;
        // Not exclusive: batches are claimed with SKIP LOCKED, so every instance can help send.
        await JobLoop.RunAsync(services, "email-dispatch", TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(Math.Max(1, options.Value.PollSeconds)), exclusive: false,
            async ct =>
            {
                while (await DispatchBatchAsync(ct) > 0)
                {
                }
            }, logger, stoppingToken);
    }

    public async Task<int> DispatchBatchAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var messaging = scope.ServiceProvider.GetRequiredService<MessagingService>();
        // The lease outlasts the slowest batch: 20 messages of at most 45 seconds each.
        var ids = await db.Database.SqlQuery<Guid>($"""
            UPDATE core.email_outbox SET next_attempt_at = now() + interval '16 minutes'
            WHERE id IN (SELECT id FROM core.email_outbox WHERE status = 1 AND next_attempt_at <= now()
                         ORDER BY created_at LIMIT 20 FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(ct);
        if (ids.Count == 0) return 0;

        // Accounts that did not answer in this batch. Their other messages wait instead of holding up everybody else's.
        var unreachable = new HashSet<(Guid?, MessageChannel)>();
        foreach (var message in await db.Set<EmailMessage>().Where(m => ids.Contains(m.Id)).OrderBy(m => m.CreatedAt).ToListAsync(ct))
        {
            // Settings are tenant data, so read them as the message's tenant.
            using var tenant = message.TenantId is { } id ? TenantScope.Begin(id) : null;
            if (unreachable.Contains((message.TenantId, message.Channel)))
            {
                message.NextAttemptAt = clock.GetUtcNow().AddMinutes(2);
            }
            else
            {
                await AttemptAsync(message, messaging, unreachable, ct);
            }

            // One at a time: a message that went out is on record before the next one starts.
            await db.SaveChangesAsync(ct);
        }

        return ids.Count;
    }

    private async Task AttemptAsync(EmailMessage message, MessagingService messaging, HashSet<(Guid?, MessageChannel)> unreachable, CancellationToken ct)
    {
        message.Attempts++;
        try
        {
            if (await messaging.DeliverAsync(message, ct))
            {
                message.Status = EmailStatus.Sent;
                message.SentAt = clock.GetUtcNow();
                message.LastError = null;
                return;
            }

            message.Status = EmailStatus.NotSent;
            message.LastError = message.Channel == MessageChannel.WhatsApp ? MessagingService.NoWhatsAppAccount : MessagingService.NoEmailAccount;
            logger.LogInformation("No account to send {Channel} message {Id} to {To}: {Subject}\n{Body}", message.Channel, message.Id, message.To, message.Subject, message.Body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var delivery = ex as DeliveryException;
            message.LastError = Shorten(delivery?.Message ?? "Something went wrong while sending.");
            if (delivery?.AccountUnreachable == true) unreachable.Add((message.TenantId, message.Channel));
            if (delivery?.Permanent == true || message.Attempts >= options.Value.MaxAttempts) message.Status = EmailStatus.Failed;
            else message.NextAttemptAt = clock.GetUtcNow().AddMinutes(Math.Pow(2, message.Attempts));
            logger.LogWarning(delivery is null ? ex : null, "{Channel} message {Id} to {To} failed (attempt {Attempt}): {Error}",
                message.Channel, message.Id, message.To, message.Attempts, message.LastError);
        }
    }

    internal static string Shorten(string error) => error.Length > 1000 ? error[..1000] : error;
}
