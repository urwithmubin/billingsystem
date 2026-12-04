using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.People.Domain;
using Platform.Modules.People.Endpoints;
using Platform.Modules.People.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

/// <summary>
/// Query budgets. The API reports the database commands each request ran (X-Db-Commands), so an N+1 query, where the
/// count grows with the rows on a page, fails here rather than in production.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PerformanceTests(PlatformFactory factory)
{
    private static async Task<(int Commands, int Connections)> Measure(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (int.Parse(response.Headers.GetValues("X-Db-Commands").Single()), int.Parse(response.Headers.GetValues("X-Db-Connections").Single()));
    }

    private async Task<HttpClient> WithInvoicesAsync()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"Q{s}");
        var (material, _, _) = await CreateMaterialAsync(admin, s);
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");
        for (var i = 0; i < 3; i++)
        {
            var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"Q{s}{i}", $"Budget Buyer {i}", null, null, null, null,
                new AddressModel(null, null, "Bengaluru", "Karnataka", null, "IN"), null, null, null, null, 30, null, null, null, null, null)));
            await Read<InvoiceDto>(await admin.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(new DateOnly(2026, 11, 20), null, company.Id, null, customer.Id, null, null,
                null, null, null, null, [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1 + i, 1000, null, gst18)], null)));
        }

        return admin;
    }

    [Theory]
    [InlineData("/api/v1/invoices")]
    [InlineData("/api/v1/customers")]
    [InlineData("/api/v1/materials")]
    [InlineData("/api/v1/projects")]
    [InlineData("/api/v1/employees")]
    [InlineData("/api/v1/stock-documents")]
    [InlineData("/api/v1/expenses")]
    [InlineData("/api/v1/users")]
    [InlineData("/api/v1/audit-events")]
    public async Task A_list_runs_the_same_queries_for_one_row_or_fifty(string path)
    {
        var client = await WithInvoicesAsync();
        var one = await Measure(client, $"{path}?pageSize=1");
        var fifty = await Measure(client, $"{path}?pageSize=50");
        Assert.Equal(one.Commands, fifty.Commands);
        Assert.True(fifty.Commands <= 5, $"{path} ran {fifty.Commands} commands.");
    }

    [Theory]
    [InlineData("/api/v1/dashboard", 32)]
    [InlineData("/api/v1/notifications", 25)]
    [InlineData("/api/v1/reports/project-finance", 14)]
    [InlineData("/api/v1/reports/project-finance/trend", 14)]
    [InlineData("/api/v1/receivables/ageing", 5)]
    [InlineData("/api/v1/reports/invoice-register", 5)]
    [InlineData("/api/v1/approvals/inbox", 8)]
    public async Task Busy_screens_stay_within_their_query_budget_on_one_connection(string path, int budget)
    {
        var client = await WithInvoicesAsync();
        var (commands, connections) = await Measure(client, path);
        Assert.True(commands <= budget, $"{path} ran {commands} commands; budget {budget}.");
        Assert.Equal(1, connections);
    }

    [Fact]
    public async Task Switching_tenant_on_an_open_connection_reapplies_row_level_security()
    {
        await WithInvoicesAsync();
        var demo = (await factory.LoginAsync()).User.TenantId;
        var platform = (await factory.LoginAsync("PLATFORM", "root@platform.local")).User.TenantId;

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        // Raw SQL skips EF's tenant filter, so only row-level security decides what comes back.
        Task<List<Guid>> TenantsWithCustomers() => db.Database.SqlQueryRaw<Guid>("SELECT DISTINCT tenant_id AS \"Value\" FROM master.customers").ToListAsync();

        using (TenantScope.Begin(demo))
        {
            await db.Database.OpenConnectionAsync();
            Assert.Equal([demo], await TenantsWithCustomers());
        }

        using (TenantScope.Begin(platform))
        {
            Assert.DoesNotContain(demo, await TenantsWithCustomers());

            // A switch inside a rolled-back transaction must not leave the connection on the wrong tenant.
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                using (TenantScope.Begin(demo)) Assert.Equal([demo], await TenantsWithCustomers());
                await tx.RollbackAsync();
            }

            Assert.DoesNotContain(demo, await TenantsWithCustomers());
        }

        using (TenantScope.Begin(demo)) Assert.Equal([demo], await TenantsWithCustomers());
        await db.Database.CloseConnectionAsync();
    }

    [Fact]
    public async Task Monthly_employee_cost_in_one_pass_matches_month_by_month()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"M{s}");
        var project = await Read<ProjectDto>(await admin.PostAsJsonAsync("/api/v1/projects", new ProjectRequest(
            $"P{s}", "Cost trend", company.Id, null, null, null, null, new DateOnly(2026, 4, 1), null, null, ProjectStatus.Active, null, null)));
        async Task<EmployeeDto> Employee(string code, CostMethod method) => await Read<EmployeeDto>(await admin.PostAsJsonAsync("/api/v1/employees", new EmployeeRequest(
            $"{code}{s}", code, company.Id, null, null, null, null, null, null, null, new DateOnly(2026, 1, 1), null, method,
            [new CostRateModel(new DateOnly(2026, 4, 1), 400, 50_000), new CostRateModel(new DateOnly(2026, 10, 15), 450, 55_000)], null, null)));
        var hourly = await Employee("H", CostMethod.Timesheet);
        var monthly = await Employee("A", CostMethod.Allocation);
        Assert.True((await admin.PostAsJsonAsync("/api/v1/timesheets", new TimesheetRequest(hourly.Id,
            [new(project.Id, new DateOnly(2026, 9, 30), 7.5m, null), new(project.Id, new DateOnly(2026, 10, 14), 8, null), new(project.Id, new DateOnly(2026, 10, 15), 6, null)]))).IsSuccessStatusCode);
        Assert.True((await admin.PostAsJsonAsync("/api/v1/project-allocations",
            new Platform.Modules.People.Endpoints.AllocationRequest(monthly.Id, project.Id, null, 33.3m, new DateOnly(2026, 9, 10), new DateOnly(2026, 11, 20)))).IsSuccessStatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        using var tenant = TenantScope.Begin((await factory.LoginAsync()).User.TenantId);
        var calculator = scope.ServiceProvider.GetRequiredService<EmployeeCostCalculator>();
        HashSet<Guid> companies = [company.Id];

        var byMonth = await calculator.ByMonthAsync(new DateOnly(2026, 9, 1), new DateOnly(2026, 11, 30), companies, CancellationToken.None);
        foreach (var month in new[] { new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1) })
        {
            var single = (await calculator.CalculateAsync(month, month.AddMonths(1).AddDays(-1), null, companies, CancellationToken.None)).Sum(r => r.Cost);
            Assert.True(single > 0);
            Assert.Equal(single, byMonth[month]);
        }
    }
}
