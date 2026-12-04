using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Sales.Services;

public sealed class RecurringInvoiceService(
    PlatformDbContext db, InvoiceService invoices, IEmailOutbox email, IApproverDirectory directory, IConfiguration configuration, TimeProvider clock)
{
    /// <summary>At most this many invoices are caught up in one pass (e.g. after downtime).</summary>
    public const int MaxCatchUp = 12;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public static string Serialize(InvoiceRequest template) => JsonSerializer.Serialize(template with { RowVersion = null }, Json);

    /// <summary>Builds the template from an existing invoice.</summary>
    public static InvoiceRequest TemplateFrom(Invoice i) => new(
        i.InvoiceDate, i.DueDate, i.CompanyId, i.BranchId, i.CustomerId, i.CustomerOrderId, i.ProjectId, i.PlaceOfSupply,
        i.TaxLines.Where(t => t.Kind == TaxLineKind.Deduction).Select(t => t.TaxId).Distinct().ToList(), i.Remarks, i.Terms,
        i.Lines.OrderBy(l => l.LineNo).Select(l => new InvoiceLineRequest(l.ItemKind, l.MaterialId, l.ServiceId, l.BrandId, l.Description, l.UomId,
            l.Quantity, l.Rate, l.DiscountPercent, l.TaxCategoryId)).ToList(), null);

    /// <summary>Creates the next draft invoice and moves the schedule on. Throws <see cref="BusinessRuleException"/> if the invoice is not valid.</summary>
    public async Task<Invoice> GenerateAsync(RecurringInvoice schedule, CancellationToken ct)
    {
        var template = JsonSerializer.Deserialize<InvoiceRequest>(schedule.TemplateJson, Json) ?? throw new BusinessRuleException("The schedule's template is unreadable.");
        var date = schedule.NextRunOn;
        var request = template with
        {
            InvoiceDate = date,
            DueDate = date.AddDays(schedule.DueInDays),
            Remarks = Join(template.Remarks, $"Recurring: {schedule.Name}, {Period(schedule, date)}."),
            RowVersion = null,
        };

        var invoice = new Invoice();
        var v = await invoices.ApplyAsync(invoice, request, ct);
        if (!v.IsValid) throw new BusinessRuleException(string.Join(" ", v.Errors.SelectMany(e => e.Value)));
        db.Add(invoice);

        schedule.GeneratedCount++;
        schedule.LastRunAt = clock.GetUtcNow();
        schedule.LastInvoiceId = invoice.Id;
        schedule.LastError = null;
        schedule.NextRunOn = schedule.RunDate(schedule.GeneratedCount);
        if (schedule.EndOn is { } end && schedule.NextRunOn > end) schedule.IsActive = false;

        if (await directory.UserAsync(schedule.OwnerUserId, ct) is { } owner)
        {
            email.Enqueue(owner.Email, $"Draft invoice ready: {schedule.CustomerName}, {Period(schedule, date)}",
                $"Hello {owner.Name},\n\nThe recurring invoice \"{schedule.Name}\" created a draft invoice dated {date:dd MMM yyyy} for {schedule.CustomerName} " +
                $"({invoice.NetTotal:N2}). Review it and submit it for approval:\n\n{AppUrl}/sales/invoices/{invoice.Id}\n\n" +
                (schedule.IsActive ? $"The next one is due on {schedule.NextRunOn:dd MMM yyyy}.\n" : "This was the last one in the schedule.\n"),
                "invoice.recurring");
        }

        return invoice;
    }

    /// <summary>Pauses a schedule after a failed run and tells the owner why.</summary>
    public async Task PauseAsync(RecurringInvoice schedule, string error, CancellationToken ct)
    {
        schedule.IsActive = false;
        schedule.LastError = error.Length > 1000 ? error[..1000] : error;
        schedule.LastRunAt = clock.GetUtcNow();
        if (await directory.UserAsync(schedule.OwnerUserId, ct) is { } owner)
        {
            email.Enqueue(owner.Email, $"Recurring invoice paused: {schedule.Name}",
                $"Hello {owner.Name},\n\nThe recurring invoice \"{schedule.Name}\" could not create the invoice due on {schedule.NextRunOn:dd MMM yyyy}:\n\n{error}\n\n" +
                $"Fix the cause, then resume it: {AppUrl}/sales/recurring\n",
                "invoice.recurring");
        }
    }

    private string AppUrl => (configuration["Email:AppUrl"] ?? "http://localhost:5173").TrimEnd('/');

    public static string Period(RecurringInvoice s, DateOnly date) => s.Frequency switch
    {
        RecurrenceFrequency.Monthly => date.ToString("MMM yyyy"),
        RecurrenceFrequency.Yearly => $"{date:MMM yyyy} – {date.AddMonths(11):MMM yyyy}",
        _ => $"{date:MMM} – {date.AddMonths((int)s.Frequency - 1):MMM yyyy}",
    };

    private static string Join(string? a, string b) => string.IsNullOrWhiteSpace(a) ? b : $"{a.Trim()}\n{b}";
}

/// <summary>Creates due recurring invoices every <c>Sales:RecurringPollMinutes</c> (default 30), tenant by tenant, as each schedule's owner.</summary>
public sealed class RecurringInvoiceJob(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<RecurringInvoiceJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Sales:RecurringEnabled", true)) return;
        var interval = TimeSpan.FromMinutes(Math.Max(1, configuration.GetValue("Sales:RecurringPollMinutes", 30)));
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Recurring invoice pass failed.");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }

    public Task<int> RunOnceAsync(CancellationToken ct) => TenantJobs.ForEachTenantAsync(scopes, async (services, token) =>
    {
        var today = DateOnly.FromDateTime(services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
        var due = await services.GetRequiredService<PlatformDbContext>().Set<RecurringInvoice>().AsNoTracking()
            .Where(s => s.IsActive && s.NextRunOn <= today).Select(s => new { s.Id, s.OwnerUserId, s.OwnerName }).ToListAsync(token);
        var created = 0;
        foreach (var item in due)
        {
            // A fresh scope per schedule: permission checks are cached per scope and must be the owner's.
            using var user = UserScope.Begin(item.OwnerUserId, item.OwnerName);
            created += await RunScheduleAsync(item.Id, today, token);
        }

        return created;
    }, ct);

    private async Task<int> RunScheduleAsync(Guid id, DateOnly today, CancellationToken ct)
    {
        var created = 0;
        while (created < RecurringInvoiceService.MaxCatchUp)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var service = scope.ServiceProvider.GetRequiredService<RecurringInvoiceService>();
            var schedule = await db.Set<RecurringInvoice>().SingleAsync(s => s.Id == id, ct);
            if (!schedule.IsActive || schedule.NextRunOn > today) break;
            try
            {
                await service.GenerateAsync(schedule, ct);
                await db.SaveChangesAsync(ct);
                created++;
            }
            catch (Exception ex) when (ex is BusinessRuleException or PermissionDeniedException)
            {
                using var retry = scopes.CreateScope();
                var retryDb = retry.ServiceProvider.GetRequiredService<PlatformDbContext>();
                var fresh = await retryDb.Set<RecurringInvoice>().SingleAsync(s => s.Id == id, ct);
                await retry.ServiceProvider.GetRequiredService<RecurringInvoiceService>().PauseAsync(fresh,
                    ex is PermissionDeniedException ? "The owner no longer has permission to create invoices." : ex.Message, ct);
                await retryDb.SaveChangesAsync(ct);
                logger.LogWarning("Recurring invoice {Id} paused: {Error}", id, ex.Message);
                break;
            }
        }

        return created;
    }
}
