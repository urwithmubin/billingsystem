using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Sales.Endpoints;

public sealed record RecurringInvoiceDto(
    Guid Id, string Name, Guid SourceInvoiceId, Guid CompanyId, Guid CustomerId, string CustomerName, decimal Amount, RecurrenceFrequency Frequency,
    DateOnly StartOn, DateOnly NextRunOn, DateOnly? EndOn, int DueInDays, string OwnerName, bool IsActive, int GeneratedCount,
    DateTimeOffset? LastRunAt, Guid? LastInvoiceId, string? LastError, uint RowVersion);

public sealed record CreateRecurringInvoiceRequest(Guid SourceInvoiceId, string? Name, RecurrenceFrequency Frequency, DateOnly StartOn, DateOnly? EndOn);

public sealed record UpdateRecurringInvoiceRequest(string Name, RecurrenceFrequency Frequency, DateOnly NextRunOn, DateOnly? EndOn, bool IsActive, uint? RowVersion);

internal static class RecurringEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/recurring-invoices").WithTags("Invoices");

        group.MapGet("/", async (PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var allowed = await access.AllowedCompanyIdsAsync(ct);
            var q = db.Set<RecurringInvoice>().AsNoTracking();
            if (allowed is not null) q = q.Where(s => allowed.Contains(s.CompanyId));
            return (await q.OrderByDescending(s => s.IsActive).ThenBy(s => s.NextRunOn).ToListAsync(ct)).Select(ToDto).ToList();
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        group.MapPost("/", async (CreateRecurringInvoiceRequest r, PlatformDbContext db, IAccessControl access, ITenantContext context,
            RecurringInvoiceService service, CancellationToken ct) =>
        {
            var source = await db.Set<Invoice>().AsNoTracking().Include(i => i.Lines).Include(i => i.TaxLines).SingleOrDefaultAsync(i => i.Id == r.SourceInvoiceId, ct);
            var v = new Validator()
                .Must(source is not null && await access.CanAccessCompanyAsync(source.CompanyId, ct), "sourceInvoiceId", "Unknown invoice.")
                .Must(Enum.IsDefined(r.Frequency), "frequency", "Pick how often.")
                .Must(r.StartOn >= service.Today, "startOn", "Cannot be in the past.")
                .Must(r.EndOn is null || r.EndOn >= r.StartOn, "endOn", "Must be on or after the first date.")
                .MaxLength("name", r.Name, 200);
            if (source is { Status: InvoiceStatus.Cancelled }) v.Add("sourceInvoiceId", "Pick an invoice that is not cancelled.");
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);

            var schedule = new RecurringInvoice
            {
                Name = string.IsNullOrWhiteSpace(r.Name) ? $"{source!.CustomerName} – {r.Frequency}" : r.Name.Trim(),
                SourceInvoiceId = source!.Id, CompanyId = source.CompanyId, CustomerId = source.CustomerId, CustomerName = source.CustomerName,
                ProjectId = source.ProjectId, Amount = source.NetTotal,
                TemplateJson = RecurringInvoiceService.Serialize(RecurringInvoiceService.TemplateFrom(source)),
                Frequency = r.Frequency, StartOn = r.StartOn, NextRunOn = r.StartOn, EndOn = r.EndOn,
                DueInDays = Math.Max(0, source.DueDate.DayNumber - source.InvoiceDate.DayNumber),
                OwnerUserId = context.UserId!.Value, OwnerName = context.UserName ?? "",
            };
            db.Add(schedule);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/recurring-invoices/{schedule.Id}", ToDto(schedule));
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        group.MapPut("/{id:guid}", async (Guid id, UpdateRecurringInvoiceRequest r, PlatformDbContext db, IAccessControl access,
            ITenantContext context, RecurringInvoiceService service, CancellationToken ct) =>
        {
            var schedule = await Load(db, access, id, ct);
            if (schedule is null) return Results.NotFound();
            Concurrency.Expect(db, schedule, r.RowVersion);
            var v = new Validator().Required("name", r.Name, 200)
                .Must(Enum.IsDefined(r.Frequency), "frequency", "Pick how often.")
                .Must(r.EndOn is null || r.EndOn >= r.NextRunOn, "endOn", "Must be on or after the next date.")
                .Must(!r.IsActive || r.NextRunOn >= service.Today, "nextRunOn", "Pick today or a later date to resume.");
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);

            schedule.Name = r.Name.Trim();
            if (r.Frequency != schedule.Frequency || r.NextRunOn != schedule.NextRunOn)
            {
                // Re-anchor so later dates follow the new date and frequency.
                schedule.StartOn = r.NextRunOn;
                schedule.GeneratedCount = 0;
            }

            schedule.Frequency = r.Frequency;
            schedule.NextRunOn = r.NextRunOn;
            schedule.EndOn = r.EndOn;
            if (r.IsActive && !schedule.IsActive)
            {
                // Whoever resumes it becomes the owner, so it runs with their access.
                schedule.LastError = null;
                schedule.OwnerUserId = context.UserId!.Value;
                schedule.OwnerName = context.UserName ?? schedule.OwnerName;
            }

            schedule.IsActive = r.IsActive;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(schedule));
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        // Creates the next invoice now instead of waiting for its date.
        group.MapPost("/{id:guid}/run", async (Guid id, PlatformDbContext db, IAccessControl access, RecurringInvoiceService service, CancellationToken ct) =>
        {
            var schedule = await Load(db, access, id, ct);
            if (schedule is null) return Results.NotFound();
            if (!schedule.IsActive) return Results.Problem(title: "Resume the schedule first.", statusCode: 409);
            var invoice = await service.GenerateAsync(schedule, ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { invoiceId = invoice.Id, schedule = ToDto(schedule) });
        }).RequirePermission(Permissions.Sales.InvoicesManage);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var schedule = await Load(db, access, id, ct);
            if (schedule is null) return Results.NotFound();
            db.Remove(schedule);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Permissions.Sales.InvoicesManage);
    }

    private static async Task<RecurringInvoice?> Load(PlatformDbContext db, IAccessControl access, Guid id, CancellationToken ct)
    {
        var schedule = await db.Set<RecurringInvoice>().SingleOrDefaultAsync(s => s.Id == id, ct);
        return schedule is not null && await access.CanAccessCompanyAsync(schedule.CompanyId, ct) ? schedule : null;
    }

    private static RecurringInvoiceDto ToDto(RecurringInvoice s) => new(s.Id, s.Name, s.SourceInvoiceId, s.CompanyId, s.CustomerId, s.CustomerName, s.Amount,
        s.Frequency, s.StartOn, s.NextRunOn, s.EndOn, s.DueInDays, s.OwnerName, s.IsActive, s.GeneratedCount, s.LastRunAt, s.LastInvoiceId, s.LastError, s.RowVersion);
}
