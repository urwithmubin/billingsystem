using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Platform.Modules.Reports.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Notifications;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Reports.Services;

public sealed record ReportDefinition(string Key, string Title, string Path, string[] Permissions);

/// <summary>Reports that can be scheduled. Each takes <c>from</c>, <c>to</c> and <c>format</c>.</summary>
public static class ReportCatalog
{
    public static readonly IReadOnlyList<ReportDefinition> All =
    [
        new("invoice-register", "Invoice register", "/reports/invoice-register", [Permissions.Reports.View, Permissions.Sales.View]),
        new("receipt-register", "Receipt register", "/reports/receipt-register", [Permissions.Reports.View, Permissions.Sales.View]),
        new("expense-register", "Expense register", "/reports/expense-register", [Permissions.Reports.View, Permissions.Expenses.View]),
        new("tax-summary", "Tax summary", "/reports/tax-summary", [Permissions.Reports.View]),
        new("employee-claims", "Travel, advances and reimbursements", "/reports/employee-claims", [Permissions.Reports.View, Permissions.Expenses.View]),
        new("project-finance", "Project profitability", "/reports/project-finance", [Permissions.Reports.View]),
        new("vendor-summary", "Vendor summary", "/reports/vendor-summary", [Permissions.Reports.View]),
    ];

    public static ReportDefinition? Find(string? key) => All.FirstOrDefault(r => r.Key == key);

    /// <summary>The period a run on <paramref name="runOn"/> covers.</summary>
    public static (DateOnly From, DateOnly To) Period(ReportFrequency frequency, DateOnly runOn) => frequency switch
    {
        ReportFrequency.Daily => (runOn.AddDays(-1), runOn.AddDays(-1)),
        ReportFrequency.Weekly => (StartOfWeek(runOn).AddDays(-7), StartOfWeek(runOn).AddDays(-1)),
        _ => (new DateOnly(runOn.Year, runOn.Month, 1).AddMonths(-1), new DateOnly(runOn.Year, runOn.Month, 1).AddDays(-1)),
    };

    /// <summary>The next run strictly after <paramref name="after"/>: tomorrow, next Monday, or the next 1st.</summary>
    public static DateOnly Next(ReportFrequency frequency, DateOnly after) => frequency switch
    {
        ReportFrequency.Daily => after.AddDays(1),
        ReportFrequency.Weekly => StartOfWeek(after).AddDays(7),
        _ => new DateOnly(after.Year, after.Month, 1).AddMonths(1),
    };

    private static DateOnly StartOfWeek(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
}

/// <summary>
/// Runs a report endpoint in-process for a given user, exactly as a download would (same parameter binding,
/// permission filter and company scoping), and returns the file.
/// </summary>
public sealed class ReportRunner(EndpointDataSource endpoints, IServiceProvider services)
{
    public async Task<(byte[] Content, string FileName, string ContentType)> RunAsync(string path, IDictionary<string, string?> query, CancellationToken ct)
    {
        var endpoint = endpoints.Endpoints.OfType<RouteEndpoint>().FirstOrDefault(e =>
            e.RoutePattern.RawText?.TrimEnd('/').EndsWith(path, StringComparison.OrdinalIgnoreCase) == true &&
            e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            ?? throw new InvalidOperationException($"No report endpoint at {path}.");

        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Method = "GET";
        http.Request.Path = path;
        http.Request.QueryString = Microsoft.AspNetCore.Http.QueryString.Create(query);
        http.User = new ClaimsPrincipal(new ClaimsIdentity("scheduled-report"));
        http.Response.Body = new MemoryStream();
        http.SetEndpoint(endpoint);
        await endpoint.RequestDelegate!(http);

        var body = ((MemoryStream)http.Response.Body).ToArray();
        if (http.Response.StatusCode == StatusCodes.Status403Forbidden)
        {
            throw new BusinessRuleException("The owner no longer has permission to run this report.");
        }

        if (http.Response.StatusCode != StatusCodes.Status200OK)
        {
            throw new BusinessRuleException($"The report failed ({http.Response.StatusCode}).");
        }

        var disposition = ContentDispositionHeaderValue.TryParse(http.Response.Headers.ContentDisposition.ToString(), out var cd)
            ? (cd.FileNameStar.HasValue ? cd.FileNameStar.Value : cd.FileName.Value)?.Trim('"') : null;
        return (body, disposition ?? "report", http.Response.ContentType ?? "application/octet-stream");
    }
}

public sealed class ReportScheduleService(ReportRunner runner, IEmailOutbox email, TimeProvider clock)
{
    public DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>Runs the report for the period ending before <paramref name="runOn"/> and e-mails it to every recipient.</summary>
    public async Task SendAsync(ReportSchedule schedule, DateOnly runOn, CancellationToken ct)
    {
        var report = ReportCatalog.Find(schedule.Report) ?? throw new BusinessRuleException("This report is no longer available.");
        var (from, to) = ReportCatalog.Period(schedule.Frequency, runOn);
        var (content, fileName, contentType) = await runner.RunAsync(report.Path,
            new Dictionary<string, string?> { ["from"] = from.ToString("yyyy-MM-dd"), ["to"] = to.ToString("yyyy-MM-dd"), ["format"] = schedule.Format }, ct);
        var extension = Path.GetExtension(fileName);
        var attachment = new EmailAttachment($"{Path.GetFileNameWithoutExtension(fileName)}-{from:yyyyMMdd}-{to:yyyyMMdd}{extension}", contentType, content);
        var period = from == to ? $"{from:dd MMM yyyy}" : $"{from:dd MMM yyyy} to {to:dd MMM yyyy}";
        foreach (var to_ in schedule.Recipients)
        {
            email.Enqueue(to_, $"{schedule.Name}: {period}",
                $"Hello,\n\nAttached is the {report.Title.ToLowerInvariant()} for {period}, sent on behalf of {schedule.OwnerName}.\n\n" +
                "You receive this because you are on the recipient list of a scheduled report. Ask the sender to remove you if you no longer need it.\n",
                "report.scheduled", attachment);
        }

        schedule.LastRunAt = clock.GetUtcNow();
        schedule.LastError = null;
        schedule.SentCount++;
    }
}

/// <summary>Sends due scheduled reports every <c>Reports:SchedulePollMinutes</c> (default 30), tenant by tenant, as each owner.</summary>
public sealed class ReportScheduleJob(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ReportScheduleJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Reports:SchedulesEnabled", true)) return;
        var interval = TimeSpan.FromMinutes(Math.Max(1, configuration.GetValue("Reports:SchedulePollMinutes", 30)));
        await Task.Delay(TimeSpan.FromSeconds(40), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Scheduled report pass failed.");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }

    public Task<int> RunOnceAsync(CancellationToken ct) => TenantJobs.ForEachTenantAsync(scopes, async (services, token) =>
    {
        var today = DateOnly.FromDateTime(services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
        var due = await services.GetRequiredService<PlatformDbContext>().Set<ReportSchedule>().AsNoTracking()
            .Where(s => s.IsActive && s.NextRunOn <= today).Select(s => new { s.Id, s.OwnerUserId, s.OwnerName }).ToListAsync(token);
        var sent = 0;
        foreach (var item in due)
        {
            using var user = UserScope.Begin(item.OwnerUserId, item.OwnerName);
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var schedule = await db.Set<ReportSchedule>().SingleAsync(s => s.Id == item.Id, token);
            try
            {
                // One e-mail per pass even after downtime: send the latest period and move on.
                await scope.ServiceProvider.GetRequiredService<ReportScheduleService>().SendAsync(schedule, today, token);
                schedule.NextRunOn = ReportCatalog.Next(schedule.Frequency, today);
                await db.SaveChangesAsync(token);
                sent++;
            }
            catch (Exception ex) when (ex is BusinessRuleException or InvalidOperationException)
            {
                using var retry = scopes.CreateScope();
                var retryDb = retry.ServiceProvider.GetRequiredService<PlatformDbContext>();
                var fresh = await retryDb.Set<ReportSchedule>().SingleAsync(s => s.Id == item.Id, token);
                fresh.IsActive = false;
                fresh.LastError = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
                fresh.LastRunAt = DateTimeOffset.UtcNow;
                if (await retry.ServiceProvider.GetRequiredService<IApproverDirectory>().UserAsync(fresh.OwnerUserId, token) is { } owner)
                {
                    retry.ServiceProvider.GetRequiredService<IEmailOutbox>().Enqueue(owner.Email, $"Scheduled report paused: {fresh.Name}",
                        $"Hello {owner.Name},\n\nThe scheduled report \"{fresh.Name}\" could not be sent:\n\n{fresh.LastError}\n\n" +
                        "It is paused. Fix the cause and resume it under Reports > Scheduled reports.\n", "report.scheduled");
                }

                await retryDb.SaveChangesAsync(token);
                logger.LogWarning("Scheduled report {Id} paused: {Error}", item.Id, ex.Message);
            }
        }

        return sent;
    }, ct);
}
