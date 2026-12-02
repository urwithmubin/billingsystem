using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Expenses.Endpoints;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.People.Domain;
using Platform.Modules.People.Endpoints;
using Platform.Modules.Reports.Endpoints;
using Platform.Modules.Reports.Services;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Store.Domain;
using Platform.Modules.Store.Endpoints;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class ReportTests(PlatformFactory factory)
{
    private static readonly DateOnly Day = new(2026, 11, 12);

    [Fact]
    public async Task Project_finance_adds_revenue_material_people_and_expenses()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"R{s}");
        var project = await Read<ProjectDto>(await admin.PostAsJsonAsync("/api/v1/projects", new ProjectRequest(
            $"P{s}", "Campus network", company.Id, null, null, null, null, new DateOnly(2026, 4, 1), null, 15_000, ProjectStatus.Active, null, null)));
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"C{s}", "Campus Trust", null, null, null, null,
            new AddressModel(null, null, "Mysuru", "Karnataka", null, "IN"), null, null, null, null, 30, null, null, null, null, null)));
        var vendor = await Read<VendorDto>(await admin.PostAsJsonAsync("/api/v1/vendors", new VendorRequest($"V{s}", "Cable Laying Co", null, null, null, null,
            new AddressModel(null, null, "Bengaluru", "Karnataka", null, "IN"), null, null, null, null, null, null, null, null, null, null, null, null)));
        var store = await Read<StoreDto>(await admin.PostAsJsonAsync("/api/v1/stores", new StoreRequest($"S{s}", "Store", company.Id, null, null, false, null, null, null)));
        var (material, pcs, _) = await CreateMaterialAsync(admin, s);
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");

        // Material: receive 10 at 100, issue 4 to the project = 400.
        async Task Post(StockDocumentType type, decimal qty, Guid? projectId, Guid? vendorId, decimal? cost)
        {
            var draft = await Read<StockDocumentDto>(await admin.PostAsJsonAsync("/api/v1/stock-documents", new StockDocumentRequest(type, Day, store.Id, null, projectId, vendorId,
                null, null, [new StockLineRequest(material.Id, pcs, qty, cost, null, null, null, null, null)], null)));
            await Read<StockDocumentDto>(await admin.PostAsJsonAsync($"/api/v1/stock-documents/{draft.Id}/post", new DocumentActionRequest(null, null)));
        }

        await Post(StockDocumentType.Receipt, 10, null, vendor.Id, 100);
        await Post(StockDocumentType.Issue, 4, project.Id, null, null);

        // Revenue: a posted invoice of 50,000 before tax.
        var invoice = await Read<InvoiceDto>(await admin.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(Day, null, company.Id, null, customer.Id, null, project.Id,
            null, [], null, null, [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1, 50_000, null, gst18)], null)));
        foreach (var action in new[] { "submit", "approve", "post" })
        {
            invoice = await Read<InvoiceDto>(await admin.PostAsJsonAsync($"/api/v1/invoices/{invoice.Id}/{action}", new ActionRequest(null, null)));
        }

        // Expenses: an approved vendor bill of 10,000 + GST counts at 10,000 (GST is recoverable).
        var bill = await Read<ExpenseDto>(await admin.PostAsJsonAsync("/api/v1/expenses", new ExpenseRequest(Day, company.Id, PayeeType.Vendor, null, vendor.Id, project.Id,
            null, null, "CL/1", null, [new ExpenseLineRequest(await IdOf(admin, "/api/v1/expense-categories", "SUBCON"), "Trenching", null, 10_000, gst18)], null, null)));
        foreach (var action in new[] { "submit", "approve" })
        {
            bill = await Read<ExpenseDto>(await admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/{action}", new ClaimActionRequest(null, null)));
        }

        // A draft expense is not counted.
        await Read<ExpenseDto>(await admin.PostAsJsonAsync("/api/v1/expenses", new ExpenseRequest(Day, company.Id, PayeeType.Vendor, null, vendor.Id, project.Id,
            null, null, "CL/2", null, [new ExpenseLineRequest(await IdOf(admin, "/api/v1/expense-categories", "SUBCON"), "Draft", null, 99_000, null)], null, null)));

        // People: 10 hours at 500 = 5,000.
        var employee = await Read<EmployeeDto>(await admin.PostAsJsonAsync("/api/v1/employees", new EmployeeRequest($"E{s}", "Site engineer", company.Id, null, null, null, null,
            null, null, null, null, null, CostMethod.Timesheet, [new CostRateModel(new DateOnly(2026, 4, 1), 500, 80_000)], null, null)));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync("/api/v1/timesheets",
            new TimesheetRequest(employee.Id, [new TimesheetLine(project.Id, Day, 10, null)]))).StatusCode);

        var row = Assert.Single((await admin.GetFromJsonAsync<List<ProjectFinanceRow>>(
            $"/api/v1/reports/project-finance?from=2026-11-01&to=2026-11-30&projectId={project.Id}"))!);
        Assert.Equal(50_000m, row.Revenue);
        Assert.Equal(400m, row.MaterialCost);
        Assert.Equal(5_000m, row.EmployeeCost);
        Assert.Equal(10_000m, row.ExpenseCost);
        Assert.Equal(15_400m, row.TotalCost);
        Assert.Equal(34_600m, row.Profit);
        Assert.Equal(69.2m, row.MarginPercent);
        Assert.Equal(102.7m, row.BudgetUsedPercent);
        Assert.Equal(59_000m, row.Outstanding);

        var csv = await admin.GetAsync($"/api/v1/reports/project-finance?projectId={project.Id}&format=csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.StartsWith("ProjectId,ProjectCode,ProjectName", text.TrimStart('﻿'));
        Assert.Contains($"P{s}", text);

        var vendors = await admin.GetFromJsonAsync<List<VendorSummaryRow>>("/api/v1/reports/vendor-summary?from=2026-11-01&to=2026-11-30");
        var v = Assert.Single(vendors!, r => r.VendorId == vendor.Id);
        Assert.Equal(10_000m, v.Taxable);
        Assert.Equal(11_800m, v.AwaitingPayment);
        Assert.Equal(0m, v.AwaitingApproval);
        Assert.Equal(1_000m, v.MaterialReceived);

        // A reports user limited to this company sees the over-budget reminder and the dashboard for this company only.
        var analyst = await factory.CreateUserClientAsync(admin, [Permissions.Reports.View, Permissions.Sales.View], allCompanies: false, companyIds: [company.Id]);
        var notes = await analyst.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications");
        Assert.Contains(notes!, n => n.Kind == "over-budget" && n.Title.StartsWith($"P{s}"));
        var dashboard = await analyst.GetFromJsonAsync<DashboardDto>("/api/v1/dashboard");
        Assert.Equal(59_000m, dashboard!.Outstanding);
        Assert.Equal(6, dashboard.Trend.Count);
        Assert.Equal(project.Id, Assert.Single(dashboard.Projects).ProjectId);

        var clerk = await factory.CreateUserClientAsync(admin, [Permissions.Expenses.Manage]);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync("/api/v1/reports/project-finance")).StatusCode);
        Assert.DoesNotContain((await clerk.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications"))!, n => n.Kind == "over-budget");
    }
}
