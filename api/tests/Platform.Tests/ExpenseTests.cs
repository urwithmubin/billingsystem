using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Expenses.Endpoints;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.People.Domain;
using Platform.Modules.People.Endpoints;
using Platform.Modules.People.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class ExpenseTests(PlatformFactory factory)
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    private sealed record Setup(HttpClient Admin, string Suffix, Guid CompanyId, Guid ProjectId, Guid Travel, Guid Site);

    private async Task<Setup> ArrangeAsync()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"E{s}");
        var project = await Read<ProjectDto>(await admin.PostAsJsonAsync("/api/v1/projects", new ProjectRequest(
            $"P{s}", "Site rollout", company.Id, null, null, null, null, new DateOnly(2026, 4, 1), null, 500_000, ProjectStatus.Active, null, null)));
        return new Setup(admin, s, company.Id, project.Id, await IdOf(admin, "/api/v1/expense-categories", "TRAVEL"), await IdOf(admin, "/api/v1/expense-categories", "SITE"));
    }

    private static async Task<EmployeeDto> CreateEmployeeAsync(Setup x, string code, Guid? userId = null, CostMethod method = CostMethod.Timesheet,
        decimal hourly = 500, decimal monthly = 60_000) =>
        await Read<EmployeeDto>(await x.Admin.PostAsJsonAsync("/api/v1/employees", new EmployeeRequest(
            $"{code}{x.Suffix}", $"Employee {code}", x.CompanyId, null, null, "Field", null, null, userId, null, new DateOnly(2026, 1, 1), null, method,
            [new CostRateModel(new DateOnly(2026, 4, 1), hourly, monthly)], null, null)));

    /// <summary>A signed-in user with only expenses.manage, linked to a new employee.</summary>
    private async Task<(HttpClient Client, EmployeeDto Employee)> SelfServiceUserAsync(Setup x, string code)
    {
        var client = await factory.CreateUserClientAsync(x.Admin, [Permissions.Expenses.Manage]);
        var me = await client.GetFromJsonAsync<UserDto>("/api/v1/auth/me");
        return (client, await CreateEmployeeAsync(x, code, me!.Id));
    }

    private static ExpenseRequest EmployeeExpense(Setup x, Guid? employeeId, decimal amount, Guid? advanceId = null, Guid? categoryId = null) =>
        new(Day, x.CompanyId, PayeeType.Employee, employeeId, null, x.ProjectId, null, advanceId, null, "Client visit",
            [new ExpenseLineRequest(categoryId ?? x.Travel, "Cab fare", Day, amount, null)], null, null);

    private static async Task<T> Act<T>(HttpClient client, string path, Guid id, string action, string? remarks = null, PayoutMode? mode = null, string? reference = null) =>
        await Read<T>(await client.PostAsJsonAsync($"/api/v1/{path}/{id}/{action}", new ClaimActionRequest(remarks, null, null, mode, reference)));

    private static async Task<ExpenseDto> ApprovedExpense(HttpClient submitter, HttpClient approver, ExpenseRequest request)
    {
        var draft = await Read<ExpenseDto>(await submitter.PostAsJsonAsync("/api/v1/expenses", request));
        await Act<ExpenseDto>(submitter, "expenses", draft.Header.Id, "submit");
        return await Act<ExpenseDto>(approver, "expenses", draft.Header.Id, "approve");
    }

    [Fact]
    public async Task Project_employee_cost_uses_timesheet_hours_and_allocation_share()
    {
        var x = await ArrangeAsync();
        var hourly = await CreateEmployeeAsync(x, "H", hourly: 500);
        var allocated = await CreateEmployeeAsync(x, "A", method: CostMethod.Allocation, monthly: 60_000);

        Assert.Equal(HttpStatusCode.NoContent, (await x.Admin.PostAsJsonAsync("/api/v1/timesheets", new TimesheetRequest(hourly.Id,
            [new TimesheetLine(x.ProjectId, new DateOnly(2026, 11, 2), 8, "Survey"), new TimesheetLine(x.ProjectId, new DateOnly(2026, 11, 3), 4, null)]))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await x.Admin.PostAsJsonAsync("/api/v1/project-allocations",
            new AllocationRequest(allocated.Id, x.ProjectId, "Lead", 50, new DateOnly(2026, 11, 16), null))).StatusCode);

        // More than 100% across overlapping allocations is refused.
        await Problem(await x.Admin.PostAsJsonAsync("/api/v1/project-allocations",
            new AllocationRequest(allocated.Id, x.ProjectId, "Extra", 60, new DateOnly(2026, 11, 20), null)), HttpStatusCode.BadRequest);

        // More than 24 hours in one day is refused.
        await Problem(await x.Admin.PostAsJsonAsync("/api/v1/timesheets", new TimesheetRequest(hourly.Id,
            [new TimesheetLine(x.ProjectId, new DateOnly(2026, 11, 2), 17, null)])), HttpStatusCode.BadRequest);

        var rows = await x.Admin.GetFromJsonAsync<List<EmployeeCostRow>>($"/api/v1/reports/project-employee-cost?from=2026-11-01&to=2026-11-30&projectId={x.ProjectId}");
        var byHours = Assert.Single(rows!, r => r.EmployeeId == hourly.Id);
        Assert.Equal(12m, byHours.Hours);
        Assert.Equal(6_000m, byHours.Cost);

        // 15 of 30 days at 50% of 60,000.
        var byShare = Assert.Single(rows!, r => r.EmployeeId == allocated.Id);
        Assert.Equal(15_000m, byShare.Cost);
        Assert.Equal(7.5m, byShare.AllocatedDays);
    }

    [Fact]
    public async Task Employee_raises_own_expense_and_is_reimbursed_after_approval()
    {
        var x = await ArrangeAsync();
        var (employee, me) = await SelfServiceUserAsync(x, "S");
        var other = await CreateEmployeeAsync(x, "O");

        // Only for themselves, and they never see others' expenses.
        await Problem(await employee.PostAsJsonAsync("/api/v1/expenses", EmployeeExpense(x, other.Id, 100)), HttpStatusCode.BadRequest);
        var othersExpense = await Read<ExpenseDto>(await x.Admin.PostAsJsonAsync("/api/v1/expenses", EmployeeExpense(x, other.Id, 100)));
        Assert.Equal(HttpStatusCode.NotFound, (await employee.GetAsync($"/api/v1/expenses/{othersExpense.Header.Id}")).StatusCode);

        var draft = await Read<ExpenseDto>(await employee.PostAsJsonAsync("/api/v1/expenses", EmployeeExpense(x, null, 1_250)));
        Assert.Equal(me.Id, draft.Header.EmployeeId);
        Assert.Equal(1_250m, draft.NetTotal);
        var mine = await employee.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>("/api/v1/expenses");
        Assert.Equal(draft.Header.Id, Assert.Single(mine!.Items).Id);

        var submitted = await Act<ExpenseDto>(employee, "expenses", draft.Header.Id, "submit");
        Assert.Equal(ClaimStatus.Submitted, submitted.Header.Status);
        Assert.StartsWith("EXP/2026-27/", submitted.Header.DocumentNo);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsJsonAsync($"/api/v1/expenses/{draft.Header.Id}/approve", new ClaimActionRequest(null, null))).StatusCode);

        // Returned for correction, fixed and approved.
        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/expenses/{draft.Header.Id}/return", new ClaimActionRequest(null, null)), HttpStatusCode.UnprocessableEntity);
        Assert.Equal(ClaimStatus.Draft, (await Act<ExpenseDto>(x.Admin, "expenses", draft.Header.Id, "return", "Attach the receipt")).Header.Status);
        await Act<ExpenseDto>(employee, "expenses", draft.Header.Id, "submit");
        var approved = await Act<ExpenseDto>(x.Admin, "expenses", draft.Header.Id, "approve");
        Assert.Equal(ClaimStatus.Approved, approved.Header.Status);

        // Employee expenses are paid through a reimbursement claim, not directly.
        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/expenses/{draft.Header.Id}/pay", new ClaimActionRequest(null, null, null, PayoutMode.Bank)),
            HttpStatusCode.UnprocessableEntity);

        var claim = await Read<ReimbursementDto>(await employee.PostAsJsonAsync("/api/v1/reimbursements", new ReimbursementRequest(draft.Header.Id, null)));
        Assert.Equal(1_250m, claim.Amount);
        await Problem(await employee.PostAsJsonAsync("/api/v1/reimbursements", new ReimbursementRequest(draft.Header.Id, null)), HttpStatusCode.UnprocessableEntity);
        await Act<ReimbursementDto>(employee, "reimbursements", claim.Header.Id, "submit");
        await Act<ReimbursementDto>(x.Admin, "reimbursements", claim.Header.Id, "approve");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await employee.PostAsJsonAsync($"/api/v1/reimbursements/{claim.Header.Id}/pay", new ClaimActionRequest(null, null, null, PayoutMode.Bank))).StatusCode);
        var paid = await Act<ReimbursementDto>(x.Admin, "reimbursements", claim.Header.Id, "pay", mode: PayoutMode.Bank, reference: "NEFT123");
        Assert.Equal(ClaimStatus.Paid, paid.Header.Status);

        var expense = await employee.GetFromJsonAsync<ExpenseDto>($"/api/v1/expenses/{draft.Header.Id}");
        Assert.Equal(ClaimStatus.Paid, expense!.Header.Status);
        Assert.Equal(claim.Header.Id, expense.ReimbursementId);
    }

    [Fact]
    public async Task Vendor_expense_applies_gst_and_tds_and_can_be_rejected()
    {
        var x = await ArrangeAsync();
        var tds = await IdOf(x.Admin, "/api/v1/tax-deductions", "TDS194J2");
        var gst18 = await IdOf(x.Admin, "/api/v1/tax-categories", "GST18");
        var vendor = await Read<VendorDto>(await x.Admin.PostAsJsonAsync("/api/v1/vendors", new VendorRequest($"V{x.Suffix}", "Pune Subcontractors", null, null, null, null,
            new AddressModel(null, null, "Pune", "Maharashtra", null, "IN"), null, null, null, null, null, null, null, null, tds, null, null, null)));

        ExpenseRequest Bill(decimal amount) => new(Day, x.CompanyId, PayeeType.Vendor, null, vendor.Id, x.ProjectId, null, null, "PS/778", null,
            [new ExpenseLineRequest(x.Site, "Cabling labour", null, amount, gst18)], null, null);

        var bill = await Read<ExpenseDto>(await x.Admin.PostAsJsonAsync("/api/v1/expenses", Bill(10_000)));
        Assert.Equal("IGST18", Assert.Single(bill.TaxLines, t => t.Kind == ExpenseTaxKind.Addition).Code);
        Assert.Equal(1_800m, bill.TaxTotal);
        Assert.Equal(200m, bill.DeductionTotal);
        Assert.Equal(11_600m, bill.NetTotal);

        // Self-service users cannot record vendor bills.
        var (employee, _) = await SelfServiceUserAsync(x, "V");
        await Problem(await employee.PostAsJsonAsync("/api/v1/expenses", Bill(500)), HttpStatusCode.BadRequest);

        // Site expenses need a project.
        await Problem(await x.Admin.PostAsJsonAsync("/api/v1/expenses", Bill(500) with { ProjectId = null }), HttpStatusCode.BadRequest);

        await Act<ExpenseDto>(x.Admin, "expenses", bill.Header.Id, "submit");
        var paid = await Act<ExpenseDto>(x.Admin, "expenses", (await Act<ExpenseDto>(x.Admin, "expenses", bill.Header.Id, "approve")).Header.Id, "pay",
            mode: PayoutMode.Bank, reference: "UTR998");
        Assert.Equal(ClaimStatus.Paid, paid.Header.Status);
        Assert.Equal("UTR998", paid.Header.PaymentReference);

        var second = await Read<ExpenseDto>(await x.Admin.PostAsJsonAsync("/api/v1/expenses", Bill(2_000)));
        await Act<ExpenseDto>(x.Admin, "expenses", second.Header.Id, "submit");
        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/expenses/{second.Header.Id}/reject", new ClaimActionRequest(null, null)), HttpStatusCode.UnprocessableEntity);
        var rejected = await Act<ExpenseDto>(x.Admin, "expenses", second.Header.Id, "reject", "Duplicate of PS/778");
        Assert.Equal(ClaimStatus.Rejected, rejected.Header.Status);
        Assert.Equal("Duplicate of PS/778", rejected.Header.RejectReason);
        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/expenses/{second.Header.Id}/pay", new ClaimActionRequest(null, null, null, PayoutMode.Bank)),
            HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Vendor_bills_can_be_paid_in_instalments()
    {
        var x = await ArrangeAsync();
        var tds = await IdOf(x.Admin, "/api/v1/tax-deductions", "TDS194J2");
        var gst18 = await IdOf(x.Admin, "/api/v1/tax-categories", "GST18");
        var vendor = await Read<VendorDto>(await x.Admin.PostAsJsonAsync("/api/v1/vendors", new VendorRequest($"W{x.Suffix}", "Chennai Cabling", null, null, null, null,
            new AddressModel(null, null, "Chennai", "Tamil Nadu", null, "IN"), null, null, null, null, null, null, null, null, tds, null, null, null)));
        var bill = await Read<ExpenseDto>(await x.Admin.PostAsJsonAsync("/api/v1/expenses", new ExpenseRequest(Day, x.CompanyId, PayeeType.Vendor, null, vendor.Id,
            x.ProjectId, null, null, "CC/12", null, [new ExpenseLineRequest(x.Site, "Cabling", null, 10_000, gst18)], null, null)));
        Assert.Equal(11_600m, bill.NetTotal);
        await Act<ExpenseDto>(x.Admin, "expenses", bill.Header.Id, "submit");
        await Act<ExpenseDto>(x.Admin, "expenses", bill.Header.Id, "approve");

        async Task<HttpResponseMessage> Pay(decimal? amount, string reference) =>
            await x.Admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/pay", new ClaimActionRequest(null, null, Day.AddDays(5), PayoutMode.Bank, reference, amount));

        var first = await Read<ExpenseDto>(await Pay(5_000, "UTR1"));
        Assert.Equal(ClaimStatus.PartiallyPaid, first.Header.Status);
        Assert.Equal(5_000m, first.PaidAmount);
        Assert.Equal(6_600m, first.Balance);
        Assert.StartsWith("VP/2026-27/", Assert.Single(first.Payments!).PaymentNo);

        Assert.Contains("amount", await Problem(await Pay(7_000, "UTR2"), HttpStatusCode.UnprocessableEntity));
        Assert.Contains("cancel", (await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/cancel", new ClaimActionRequest("Dup", null)),
            HttpStatusCode.UnprocessableEntity)).ToLowerInvariant());

        var rest = await Read<ExpenseDto>(await Pay(null, "UTR3"));
        Assert.Equal(ClaimStatus.Paid, rest.Header.Status);
        Assert.Equal(0m, rest.Balance);
        Assert.Equal([5_000m, 6_600m], rest.Payments!.Select(p => p.Amount));
        await Problem(await Pay(1, "UTR4"), HttpStatusCode.UnprocessableEntity);

        var summary = await x.Admin.GetFromJsonAsync<List<Platform.Modules.Reports.Endpoints.VendorSummaryRow>>($"/api/v1/reports/vendor-summary?projectId={x.ProjectId}");
        var row = Assert.Single(summary!, r => r.VendorId == vendor.Id);
        Assert.Equal(11_600m, row.Paid);
        Assert.Equal(0m, row.AwaitingPayment);
    }

    [Fact]
    public async Task Advance_settles_against_expenses_with_refund_or_extra_reimbursement()
    {
        var x = await ArrangeAsync();
        var (employee, me) = await SelfServiceUserAsync(x, "T");

        var travel = await Read<TravelRequestDto>(await employee.PostAsJsonAsync("/api/v1/travel-requests", new TravelRequestRequest(
            Day, x.CompanyId, null, x.ProjectId, "Site survey", "Bengaluru", "Pune", Day.AddDays(2), Day.AddDays(4), 12_000, null, null)));
        await Act<TravelRequestDto>(employee, "travel-requests", travel.Header.Id, "submit");

        // An advance needs an approved travel request.
        AdvanceRequest Advance(decimal amount) => new(Day, x.CompanyId, null, x.ProjectId, travel.Header.Id, "Pune trip", amount, Day.AddDays(1), null, null);
        await Problem(await employee.PostAsJsonAsync("/api/v1/advances", Advance(10_000)), HttpStatusCode.BadRequest);
        Assert.Equal(ClaimStatus.Approved, (await Act<TravelRequestDto>(x.Admin, "travel-requests", travel.Header.Id, "approve")).Header.Status);

        async Task<AdvanceDto> PaidAdvance(decimal amount)
        {
            var draft = await Read<AdvanceDto>(await employee.PostAsJsonAsync("/api/v1/advances", Advance(amount)));
            await Act<AdvanceDto>(employee, "advances", draft.Header.Id, "submit");
            await Act<AdvanceDto>(x.Admin, "advances", draft.Header.Id, "approve");
            return await Act<AdvanceDto>(x.Admin, "advances", draft.Header.Id, "pay", mode: PayoutMode.Cash);
        }

        // Spent less than the advance: the balance is refunded.
        var first = await PaidAdvance(10_000);
        Assert.StartsWith("ADV/2026-27/", first.Header.DocumentNo);
        Assert.Equal(10_000m, (await x.Admin.GetFromJsonAsync<TravelRequestDto>($"/api/v1/travel-requests/{travel.Header.Id}"))!.AdvancedAmount);
        await ApprovedExpense(employee, x.Admin, EmployeeExpense(x, null, 4_000, first.Header.Id));
        var pending = await Read<ExpenseDto>(await employee.PostAsJsonAsync("/api/v1/expenses", EmployeeExpense(x, null, 3_000, first.Header.Id)));
        var blocked = await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/advances/{first.Header.Id}/settle", new ClaimActionRequest(null, null)),
            HttpStatusCode.UnprocessableEntity);
        Assert.Contains("draft", blocked);
        await Act<ExpenseDto>(employee, "expenses", pending.Header.Id, "submit");
        await Act<ExpenseDto>(x.Admin, "expenses", pending.Header.Id, "approve");

        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/advances/{first.Header.Id}/settle", new ClaimActionRequest(null, null)), HttpStatusCode.UnprocessableEntity);
        var settled = await Act<AdvanceDto>(x.Admin, "advances", first.Header.Id, "settle", reference: "Cash receipt 17");
        Assert.Equal(ClaimStatus.Settled, settled.Header.Status);
        Assert.Equal(7_000m, settled.SettledExpenses);
        Assert.Equal(3_000m, settled.RefundAmount);
        Assert.Equal(0m, settled.AdditionalAmount);
        Assert.All(settled.Expenses, e => Assert.Equal(ClaimStatus.Settled, e.Status));
        Assert.Null(settled.ReimbursementId);

        // Spent more than the advance: the excess becomes an approved reimbursement.
        var second = await PaidAdvance(5_000);
        await ApprovedExpense(employee, x.Admin, EmployeeExpense(x, null, 6_500, second.Header.Id));
        var over = await Act<AdvanceDto>(x.Admin, "advances", second.Header.Id, "settle");
        Assert.Equal(1_500m, over.AdditionalAmount);
        Assert.Equal(0m, over.RefundAmount);
        var extra = await x.Admin.GetFromJsonAsync<ReimbursementDto>($"/api/v1/reimbursements/{over.ReimbursementId}");
        Assert.Equal(1_500m, extra!.Amount);
        Assert.Equal(ClaimStatus.Approved, extra.Header.Status);
        Assert.Equal(me.Id, extra.Header.EmployeeId);
        Assert.StartsWith("RMB/2026-27/", extra.Header.DocumentNo);
        Assert.Equal(ClaimStatus.Paid, (await Act<ReimbursementDto>(x.Admin, "reimbursements", extra.Header.Id, "pay", mode: PayoutMode.Bank)).Header.Status);

        // A settled advance takes no more expenses.
        await Problem(await employee.PostAsJsonAsync("/api/v1/expenses", EmployeeExpense(x, null, 100, second.Header.Id)), HttpStatusCode.BadRequest);
    }
}
