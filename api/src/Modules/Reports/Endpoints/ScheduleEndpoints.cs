using System.Net.Mail;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Reports.Domain;
using Platform.Modules.Reports.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Reports.Endpoints;

public sealed record ReportScheduleDto(Guid Id, string Name, string Report, string ReportTitle, string Format, ReportFrequency Frequency, List<string> Recipients,
    DateOnly NextRunOn, string NextPeriod, string OwnerName, bool IsActive, DateTimeOffset? LastRunAt, string? LastError, int SentCount, uint RowVersion);

public sealed record ReportScheduleRequest(string Name, string Report, string? Format, ReportFrequency Frequency, List<string>? Recipients, bool IsActive = true, uint? RowVersion = null);

public sealed record ReportOptionDto(string Key, string Title);

/// <summary>Scheduled e-mail delivery of reports. Each user manages their own schedules; tenant admins see all.</summary>
internal static class ScheduleEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/report-schedules").WithTags("Reports");

        group.MapGet("/reports", () => ReportCatalog.All.Select(r => new ReportOptionDto(r.Key, r.Title)).ToList())
            .RequirePermission(Permissions.Reports.View);

        group.MapGet("/", async (PlatformDbContext db, ITenantContext context, IAccessControl access, CancellationToken ct) =>
            (await (await Visible(db, context, access, ct)).OrderBy(s => s.Name).ToListAsync(ct)).Select(ToDto).ToList())
            .RequirePermission(Permissions.Reports.View);

        group.MapPost("/", async (ReportScheduleRequest r, PlatformDbContext db, ITenantContext context, ReportScheduleService service, CancellationToken ct) =>
        {
            var v = Validate(r);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            var schedule = new ReportSchedule
            {
                Name = r.Name.Trim(), Report = r.Report, OwnerUserId = context.UserId!.Value, OwnerName = context.UserName ?? "",
            };
            Apply(schedule, r, service.Today, true);
            db.Add(schedule);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/report-schedules/{schedule.Id}", ToDto(schedule));
        }).RequirePermission(Permissions.Reports.View);

        group.MapPut("/{id:guid}", async (Guid id, ReportScheduleRequest r, PlatformDbContext db, ITenantContext context, IAccessControl access,
            ReportScheduleService service, CancellationToken ct) =>
        {
            var schedule = await (await Visible(db, context, access, ct)).AsTracking().SingleOrDefaultAsync(s => s.Id == id, ct);
            if (schedule is null) return Results.NotFound();
            Concurrency.Expect(db, schedule, r.RowVersion);
            var v = Validate(r);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            var resumed = r.IsActive && !schedule.IsActive;
            Apply(schedule, r, service.Today, resumed || r.Frequency != schedule.Frequency);
            if (resumed)
            {
                // Whoever resumes it becomes the owner, so it runs with their access.
                schedule.LastError = null;
                schedule.OwnerUserId = context.UserId!.Value;
                schedule.OwnerName = context.UserName ?? schedule.OwnerName;
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(schedule));
        }).RequirePermission(Permissions.Reports.View);

        // Sends the latest period now, as the caller, without changing the schedule's next date.
        group.MapPost("/{id:guid}/send", async (Guid id, PlatformDbContext db, ITenantContext context, IAccessControl access,
            ReportScheduleService service, CancellationToken ct) =>
        {
            var schedule = await (await Visible(db, context, access, ct)).AsTracking().SingleOrDefaultAsync(s => s.Id == id, ct);
            if (schedule is null) return Results.NotFound();
            var owner = schedule.OwnerName;
            schedule.OwnerName = context.UserName ?? owner;
            await service.SendAsync(schedule, service.Today, ct);
            schedule.OwnerName = owner;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(schedule));
        }).RequirePermission(Permissions.Reports.View);

        group.MapDelete("/{id:guid}", async (Guid id, PlatformDbContext db, ITenantContext context, IAccessControl access, CancellationToken ct) =>
        {
            var schedule = await (await Visible(db, context, access, ct)).AsTracking().SingleOrDefaultAsync(s => s.Id == id, ct);
            if (schedule is null) return Results.NotFound();
            db.Remove(schedule);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(Permissions.Reports.View);
    }

    private static async Task<IQueryable<ReportSchedule>> Visible(PlatformDbContext db, ITenantContext context, IAccessControl access, CancellationToken ct)
    {
        var q = db.Set<ReportSchedule>().AsNoTracking();
        return await access.IsTenantAdminAsync(ct) ? q : q.Where(s => s.OwnerUserId == context.UserId);
    }

    private static Validator Validate(ReportScheduleRequest r)
    {
        var recipients = (r.Recipients ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        var v = new Validator().Required("name", r.Name, 200)
            .Must(ReportCatalog.Find(r.Report) is not null, "report", "Pick a report.")
            .Must(r.Format is null or "xlsx" or "csv", "format", "Use Excel or CSV.")
            .Must(Enum.IsDefined(r.Frequency), "frequency", "Pick how often.")
            .Must(recipients.Count is >= 1 and <= 20, "recipients", "Add 1 to 20 e-mail addresses.");
        foreach (var address in recipients)
        {
            if (!MailAddress.TryCreate(address, out var parsed) || parsed.Address != address || address.Length > 254)
            {
                v.Add("recipients", $"\"{address}\" is not an e-mail address.");
            }
        }

        return v;
    }

    private static void Apply(ReportSchedule s, ReportScheduleRequest r, DateOnly today, bool reschedule)
    {
        s.Name = r.Name.Trim();
        s.Report = r.Report;
        s.Format = r.Format ?? "xlsx";
        s.Frequency = r.Frequency;
        s.Recipients = (r.Recipients ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        s.IsActive = r.IsActive;
        if (reschedule) s.NextRunOn = ReportCatalog.Next(r.Frequency, today);
    }

    private static ReportScheduleDto ToDto(ReportSchedule s)
    {
        var (from, to) = ReportCatalog.Period(s.Frequency, s.NextRunOn);
        return new(s.Id, s.Name, s.Report, ReportCatalog.Find(s.Report)?.Title ?? s.Report, s.Format, s.Frequency, s.Recipients, s.NextRunOn,
            from == to ? $"{from:dd MMM yyyy}" : $"{from:dd MMM} – {to:dd MMM yyyy}", s.OwnerName, s.IsActive, s.LastRunAt, s.LastError, s.SentCount, s.RowVersion);
    }
}
