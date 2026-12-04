using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Reports.Domain;
using Platform.Modules.Reports.Endpoints;
using Platform.Modules.Reports.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

public sealed class ReportCatalogTests
{
    [Fact]
    public void Periods_cover_the_day_week_or_month_before_the_run()
    {
        var wednesday = new DateOnly(2026, 12, 2);
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1)), ReportCatalog.Period(ReportFrequency.Daily, wednesday));
        Assert.Equal((new DateOnly(2026, 11, 23), new DateOnly(2026, 11, 29)), ReportCatalog.Period(ReportFrequency.Weekly, wednesday));
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), ReportCatalog.Period(ReportFrequency.Monthly, wednesday));
        Assert.Equal(new DateOnly(2026, 12, 7), ReportCatalog.Next(ReportFrequency.Weekly, wednesday));
        Assert.Equal(new DateOnly(2027, 1, 1), ReportCatalog.Next(ReportFrequency.Monthly, new DateOnly(2026, 12, 31)));

        var schedule = new RecurringInvoice { Name = "x", TemplateJson = "{}", StartOn = new DateOnly(2026, 1, 31), Frequency = RecurrenceFrequency.Monthly };
        Assert.Equal(new DateOnly(2026, 2, 28), schedule.RunDate(1));
        Assert.Equal(new DateOnly(2026, 3, 31), schedule.RunDate(2));
    }
}

[Collection(ApiCollection.Name)]
public sealed class AutomationTests(PlatformFactory factory)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<long> CountAsync(string sql)
    {
        await using var db = factory.OpenRawConnection();
        await using var cmd = new Npgsql.NpgsqlCommand(sql, db);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task ExecAsync(Guid tenantId, string sql)
    {
        await using var db = factory.OpenRawConnection();
        await using var cmd = new Npgsql.NpgsqlCommand($"SELECT set_config('app.tenant_id', '{tenantId}', false); {sql}", db);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Recurring_invoices_create_dated_drafts_and_pause_when_they_cannot()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"R{s}");
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"R{s}", "Retainer Client Ltd", null, null, null, null,
            new AddressModel(null, null, "Pune", "Maharashtra", null, "IN"), null, null, null, null, 30, null, null, null, null, null)));
        var (material, _, _) = await CreateMaterialAsync(admin, s);
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");
        var (clerk, _) = await factory.CreateUserWithRoleAsync(admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage]);
        var me = (await clerk.GetFromJsonAsync<UserDto>("/api/v1/auth/me"))!;
        var (viewer, _) = await factory.CreateUserWithRoleAsync(admin, [Permissions.Sales.View]);

        var source = await Read<InvoiceDto>(await clerk.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 16),
            company.Id, null, customer.Id, null, null, null, null, "Monthly AMC", null,
            [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, "AMC support", null, 1, 25_000, 0, gst18)], null)));

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/v1/recurring-invoices")).StatusCode);
        Assert.Contains("startOn", await Problem(await clerk.PostAsJsonAsync("/api/v1/recurring-invoices",
            new CreateRecurringInvoiceRequest(source.Id, null, RecurrenceFrequency.Monthly, Today.AddDays(-1), null)), HttpStatusCode.BadRequest));
        var schedule = await Read<RecurringInvoiceDto>(await clerk.PostAsJsonAsync("/api/v1/recurring-invoices",
            new CreateRecurringInvoiceRequest(source.Id, "AMC retainer", RecurrenceFrequency.Monthly, Today, null)));
        Assert.Equal(15, schedule.DueInDays);
        Assert.Equal(29_500, schedule.Amount);

        var job = factory.Services.GetRequiredService<RecurringInvoiceJob>();
        Assert.True(await job.RunOnceAsync(CancellationToken.None) >= 1);
        Assert.Equal(0, await job.RunOnceAsync(CancellationToken.None));
        var list = (await clerk.GetFromJsonAsync<List<RecurringInvoiceDto>>("/api/v1/recurring-invoices"))!;
        var after = list.Single(x => x.Id == schedule.Id);
        Assert.Equal(1, after.GeneratedCount);
        Assert.Equal(Today.AddMonths(1), after.NextRunOn);

        var generated = await Read<InvoiceDto>(await clerk.GetAsync($"/api/v1/invoices/{after.LastInvoiceId}"));
        Assert.Equal(InvoiceStatus.Draft, generated.Status);
        Assert.Equal(Today, generated.InvoiceDate);
        Assert.Equal(Today.AddDays(15), generated.DueDate);
        Assert.Equal(29_500, generated.NetTotal);
        Assert.Contains("Recurring: AMC retainer", generated.Remarks);
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM core.email_outbox WHERE \"to\" = '{me.Email}' AND category = 'invoice.recurring'"));

        // "Create now" makes the next one early.
        var now = await clerk.PostAsync($"/api/v1/recurring-invoices/{schedule.Id}/run", null);
        Assert.Equal(HttpStatusCode.OK, now.StatusCode);
        after = (await clerk.GetFromJsonAsync<List<RecurringInvoiceDto>>("/api/v1/recurring-invoices"))!.Single(x => x.Id == schedule.Id);
        Assert.Equal(2, after.GeneratedCount);
        Assert.Equal(Today.AddMonths(2), after.NextRunOn);

        // The customer is deactivated: the next run fails, the schedule pauses and the owner hears why.
        await ExecAsync(me.TenantId, $"UPDATE sales.recurring_invoices SET next_run_on = '{Today:yyyy-MM-dd}' WHERE id = '{schedule.Id}'");
        await ExecAsync(me.TenantId, $"UPDATE master.customers SET status = 2 WHERE id = '{customer.Id}'");
        await job.RunOnceAsync(CancellationToken.None);
        after = (await clerk.GetFromJsonAsync<List<RecurringInvoiceDto>>("/api/v1/recurring-invoices"))!.Single(x => x.Id == schedule.Id);
        Assert.False(after.IsActive);
        Assert.Contains("inactive", after.LastError);
        Assert.Equal(2, after.GeneratedCount);
        Assert.Equal(HttpStatusCode.Conflict, (await clerk.PostAsync($"/api/v1/recurring-invoices/{schedule.Id}/run", null)).StatusCode);

        // Another tenant never sees it.
        await factory.CreateTenantAsync($"Q{s}", $"admin{s}@q.local");
        var other = await factory.CreateSignedInClientAsync($"Q{s}", $"admin{s}@q.local");
        Assert.Empty((await other.GetFromJsonAsync<List<RecurringInvoiceDto>>("/api/v1/recurring-invoices"))!);
    }

    [Fact]
    public async Task Scheduled_reports_email_an_attachment_as_the_owner()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var (analyst, roleId) = await factory.CreateUserWithRoleAsync(admin, [Permissions.Reports.View]);
        var me = (await analyst.GetFromJsonAsync<UserDto>("/api/v1/auth/me"))!;
        var (other, _) = await factory.CreateUserWithRoleAsync(admin, [Permissions.Reports.View]);
        var to = $"finance{Unique().ToLowerInvariant()}@demo.local";

        Assert.Contains((await analyst.GetFromJsonAsync<List<ReportOptionDto>>("/api/v1/report-schedules/reports"))!, r => r.Key == "invoice-register");
        Assert.Contains("recipients", await Problem(await analyst.PostAsJsonAsync("/api/v1/report-schedules",
            new ReportScheduleRequest("Monthly invoices", "invoice-register", "xlsx", ReportFrequency.Monthly, ["not-an-email"])), HttpStatusCode.BadRequest));
        Assert.Contains("report", await Problem(await analyst.PostAsJsonAsync("/api/v1/report-schedules",
            new ReportScheduleRequest("X", "secret-report", "xlsx", ReportFrequency.Monthly, [to])), HttpStatusCode.BadRequest));

        var schedule = await Read<ReportScheduleDto>(await analyst.PostAsJsonAsync("/api/v1/report-schedules",
            new ReportScheduleRequest("Monthly invoices", "invoice-register", "xlsx", ReportFrequency.Monthly, [to, "  " + to.ToUpperInvariant()])));
        Assert.Single(schedule.Recipients);
        Assert.Equal(new DateOnly(Today.Year, Today.Month, 1).AddMonths(1), schedule.NextRunOn);
        Assert.DoesNotContain((await other.GetFromJsonAsync<List<ReportScheduleDto>>("/api/v1/report-schedules"))!, x => x.Id == schedule.Id);
        Assert.Contains((await admin.GetFromJsonAsync<List<ReportScheduleDto>>("/api/v1/report-schedules"))!, x => x.Id == schedule.Id);

        // Send now: an Excel attachment for last month.
        Assert.Equal(HttpStatusCode.OK, (await analyst.PostAsync($"/api/v1/report-schedules/{schedule.Id}/send", null)).StatusCode);
        await using (var db = factory.OpenRawConnection())
        {
            await using var cmd = new Npgsql.NpgsqlCommand(
                $"SELECT attachment_name, attachment_content, subject FROM core.email_outbox WHERE \"to\" = '{to}' AND category = 'report.scheduled'", db);
            await using var reader = await cmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Matches(@"^invoice-register-\d{8}-\d{8}\.xlsx$", reader.GetString(0));
            var content = (byte[])reader[1];
            Assert.Equal((byte)'P', content[0]);
            Assert.Equal((byte)'K', content[1]);
            Assert.StartsWith("Monthly invoices: 01 ", reader.GetString(2));
        }

        // Due today: the job sends it as the owner and moves the date on.
        var job = factory.Services.GetRequiredService<ReportScheduleJob>();
        await ExecAsync(me.TenantId, $"UPDATE reports.report_schedules SET next_run_on = '{Today:yyyy-MM-dd}' WHERE id = '{schedule.Id}'");
        Assert.True(await job.RunOnceAsync(CancellationToken.None) >= 1);
        var after = (await analyst.GetFromJsonAsync<List<ReportScheduleDto>>("/api/v1/report-schedules"))!.Single(x => x.Id == schedule.Id);
        Assert.Equal(2, after.SentCount);
        Assert.True(after.NextRunOn > Today);
        Assert.Equal(2, await CountAsync($"SELECT count(*) FROM core.email_outbox WHERE \"to\" = '{to}' AND category = 'report.scheduled'"));

        // The owner loses the permission: the next run is refused and the schedule pauses.
        var role = (await admin.GetFromJsonAsync<List<RoleDto>>("/api/v1/roles"))!.Single(r => r.Id == roleId);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/v1/roles/{roleId}", new RoleRequest(role.Name, null, [], role.RowVersion))).StatusCode);
        await ExecAsync(me.TenantId, $"UPDATE reports.report_schedules SET next_run_on = '{Today:yyyy-MM-dd}' WHERE id = '{schedule.Id}'");
        await job.RunOnceAsync(CancellationToken.None);
        after = (await admin.GetFromJsonAsync<List<ReportScheduleDto>>("/api/v1/report-schedules"))!.Single(x => x.Id == schedule.Id);
        Assert.False(after.IsActive);
        Assert.Contains("permission", after.LastError);
        Assert.Equal(2, await CountAsync($"SELECT count(*) FROM core.email_outbox WHERE \"to\" = '{to}' AND category = 'report.scheduled'"));
    }
}
