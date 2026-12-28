using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Core.Endpoints;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Expenses.Endpoints;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Finance.Endpoints;
using Platform.Modules.Finance.Services;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Reports.Accounting;
using Platform.Modules.Reports.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Store.Domain;
using Platform.Modules.Store.Endpoints;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class FinanceTests(PlatformFactory factory)
{
    private const string Api = "/api/v1/finance";

    private static DateOnly Day(int month, int day, int year = 2026) => new(year, month, day);

    private static async Task<Dictionary<string, AccountDto>> AccountsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<ChartDto>($"{Api}/accounts"))!.Accounts.ToDictionary(a => a.Name);

    private static VoucherLineRequest Dr(AccountDto a, decimal amount, Guid? party = null) => new(a.Id, party, null, amount, 0, null);
    private static VoucherLineRequest Cr(AccountDto a, decimal amount, Guid? party = null) => new(a.Id, party, null, 0, amount, null);

    private static async Task<VoucherDetailDto> SaveAsync(HttpClient client, VoucherType type, DateOnly date, Guid company, params VoucherLineRequest[] lines) =>
        await Read<VoucherDetailDto>(await client.PostAsJsonAsync($"{Api}/vouchers", new VoucherRequest(type, date, company, null, $"{type} for the test", lines, null)));

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, VoucherDetailDto v) =>
        client.PostAsJsonAsync($"{Api}/vouchers/{v.Id}/post", new VoucherActionRequest(null, v.RowVersion));

    private static async Task<VoucherDetailDto> EnterAsync(HttpClient client, VoucherType type, DateOnly date, Guid company, params VoucherLineRequest[] lines) =>
        await Read<VoucherDetailDto>(await PostAsync(client, await SaveAsync(client, type, date, company, lines)));

    private static async Task<CustomerDto> CustomerAsync(HttpClient admin, string s) => await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers",
        new CustomerRequest($"C{s}", $"Books Buyer {s}", null, null, null, null, new AddressModel(null, null, "Mysuru", "Karnataka", null, "IN"), null, null, null, null, 30, null, null, null, null, null)));

    private sealed record Setup(HttpClient Admin, CompanyDto Company, CustomerDto Customer, VendorDto Vendor, InvoiceDto Invoice, ExpenseDto Bill, ReceiptDto Receipt);

    /// <summary>
    /// One of everything in September 2026: stock opened at 1,000 and 300 of it issued, an invoice of 11,800 with 8,000 received,
    /// and an office bill of 20,000 + GST 3,600 - TDS 400 with 10,000 paid.
    /// </summary>
    private async Task<Setup> TradeAsync()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"F{s}");
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");
        var tds = await IdOf(admin, "/api/v1/tax-deductions", "TDS194J2");
        var customer = await CustomerAsync(admin, s);
        var vendor = await Read<VendorDto>(await admin.PostAsJsonAsync("/api/v1/vendors", new VendorRequest($"V{s}", $"Books Vendor {s}", null, null, null, null,
            new AddressModel(null, null, "Bengaluru", "Karnataka", null, "IN"), null, null, null, null, null, null, null, null, tds, null, null, null)));
        var (material, pcs, _) = await CreateMaterialAsync(admin, s);

        var store = await Read<StoreDto>(await admin.PostAsJsonAsync("/api/v1/stores", new StoreRequest($"S{s}", "Main", company.Id, null, null, false, null, null, null)));
        var project = await Read<ProjectDto>(await admin.PostAsJsonAsync("/api/v1/projects", new ProjectRequest($"P{s}", $"Project {s}", company.Id, customer.Id, null, null, null, null, null, null, null, null, null)));
        foreach (var (type, quantity, cost) in new[] { (StockDocumentType.Opening, 100m, (decimal?)10m), (StockDocumentType.Issue, 30m, null) })
        {
            var stock = await Read<StockDocumentDto>(await admin.PostAsJsonAsync("/api/v1/stock-documents", new StockDocumentRequest(type, Day(9, 1), store.Id, null,
                type == StockDocumentType.Issue ? project.Id : null, null, null, null, [new StockLineRequest(material.Id, pcs, quantity, cost, null, null, null, null, null)], null)));
            await Read<StockDocumentDto>(await admin.PostAsJsonAsync($"/api/v1/stock-documents/{stock.Id}/post", new DocumentActionRequest(null, null)));
        }

        var invoice = await Read<InvoiceDto>(await admin.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(Day(9, 5), null, company.Id, null, customer.Id,
            null, null, null, [], null, null, [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1, 10_000, null, gst18)], null)));
        foreach (var action in new[] { "submit", "approve", "post" })
        {
            var r = await admin.PostAsJsonAsync($"/api/v1/invoices/{invoice.Id}/{action}", new ActionRequest(null, null));
            if (r.IsSuccessStatusCode) invoice = await Read<InvoiceDto>(r);
        }

        Assert.Equal(InvoiceStatus.Posted, invoice.Status);
        var receipt = await Read<ReceiptDto>(await admin.PostAsJsonAsync("/api/v1/receipts", new ReceiptRequest(Day(9, 20), company.Id, null, customer.Id, null,
            PaymentMode.Bank, "UTR1", null, null, 8_000, null, [new AllocationRequest(invoice.Id, 8_000)])));
        var bill = await Read<ExpenseDto>(await admin.PostAsJsonAsync("/api/v1/expenses", new ExpenseRequest(Day(9, 12), company.Id, PayeeType.Vendor, null,
            vendor.Id, null, null, null, "BV/1", null, [new ExpenseLineRequest(await IdOf(admin, "/api/v1/expense-categories", "OFFICE"), "Printers", null, 20_000, gst18)], null, null)));
        foreach (var action in new[] { "submit", "approve" })
            await Read<ExpenseDto>(await admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/{action}", new ClaimActionRequest(null, null)));
        bill = await Read<ExpenseDto>(await admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/pay",
            new ClaimActionRequest(null, null, Day(9, 15), PayoutMode.Bank, "UTR9", 10_000)));
        return new Setup(admin, company, customer, vendor, invoice, bill, receipt);
    }

    [Fact]
    public async Task Documents_reach_the_books_by_themselves_and_every_statement_agrees()
    {
        var t = await TradeAsync();
        var period = $"companyId={t.Company.Id}&from=2026-09-01&to=2026-09-30";

        var tb = (await t.Admin.GetFromJsonAsync<TrialBalanceDto>($"{Api}/trial-balance?{period}"))!;
        Assert.Equal(tb.Debit, tb.Credit);
        Assert.Equal(tb.ClosingDebit, tb.ClosingCredit);
        decimal Closing(string name) => tb.Rows.SingleOrDefault(r => r.Name == name) is { } r ? r.ClosingDebit - r.ClosingCredit : 0;
        Assert.Equal(3_800m, Closing("Customers"));
        Assert.Equal(-13_200m, Closing("Vendors"));
        Assert.Equal(-2_000m, Closing("Bank"));
        Assert.Equal(-10_000m, Closing("Sales"));
        Assert.Equal((-900m, -900m), (Closing("Output CGST"), Closing("Output SGST")));
        Assert.Equal((1_800m, 1_800m), (Closing("Input CGST"), Closing("Input SGST")));
        Assert.Equal(-400m, Closing("TDS payable"));
        Assert.Equal(20_000m, Closing("Office and admin"));
        Assert.Equal((700m, 300m, -1_000m), (Closing("Stock in hand"), Closing("Change in stock"), Closing("Opening balance difference")));

        var pl = (await t.Admin.GetFromJsonAsync<ProfitLossDto>($"{Api}/profit-loss?{period}"))!;
        Assert.Equal((10_000m, 300m, 9_700m, -10_300m), (pl.DirectIncome.Amount, pl.DirectExpenses.Amount, pl.GrossProfit, pl.NetProfit));

        var bs = (await t.Admin.GetFromJsonAsync<BalanceSheetDto>($"{Api}/balance-sheet?companyId={t.Company.Id}&asOf=2026-09-30"))!;
        Assert.Equal(0, bs.Difference);
        Assert.Equal(1_000m, bs.OpeningDifference);
        Assert.Equal(-10_300m, bs.Equity.Rows.Single(r => r.Name == "Profit for the year").Amount);
        Assert.Equal(bs.Assets.Amount, bs.Liabilities.Amount + bs.Equity.Amount);

        var cash = (await t.Admin.GetFromJsonAsync<CashFlowDto>($"{Api}/cash-flow?{period}"))!;
        Assert.Equal((0m, -2_000m, -2_000m), (cash.Opening, cash.NetChange, cash.Closing));
        Assert.Equal([8_000m, -10_000m], cash.Operating.Rows.Select(r => r.Amount));

        var book = (await t.Admin.GetFromJsonAsync<DayBookDto>($"{Api}/day-book?{period}"))!;
        Assert.Equal(["Stock", "Stock", "Sales", "Purchase", "Payment", "Receipt"], book.Entries.Select(e => e.VoucherType));
        Assert.Equal((6, book.Credit), (book.Total, book.Debit));
        Assert.All(book.Entries, e => Assert.Equal(e.Lines.Sum(l => l.Debit), e.Lines.Sum(l => l.Credit)));
        Assert.Equal(t.Bill.Header.Id, book.Entries.Single(e => e.VoucherType == "Payment").OpenId);

        // The export to an accounting package is built separately; both must say the same about each document.
        var exported = (await t.Admin.GetFromJsonAsync<List<VoucherDto>>("/api/v1/accounting/vouchers?from=2026-09-01&to=2026-09-30"))!;
        foreach (var e in book.Entries.Where(e => e.VoucherType != "Stock"))
            Assert.Equal(e.Amount, exported.Single(v => v.SourceType == e.SourceType && v.SourceId == e.SourceId).Debit);

        // The ledger runs from the opening balance to the figure in the trial balance.
        var accounts = await AccountsAsync(t.Admin);
        var ledger = (await t.Admin.GetFromJsonAsync<LedgerDto>($"{Api}/ledger?accountId={accounts["Customers"].Id}&partyId={t.Customer.Id}&{period}"))!;
        Assert.Equal([11_800m, 3_800m], ledger.Lines.Select(l => l.Balance));
        Assert.Equal(["Sales", "Bank"], ledger.Lines.Select(l => l.Particulars));
        Assert.Equal(3_800m, ledger.Closing);
        ledger = (await t.Admin.GetFromJsonAsync<LedgerDto>($"{Api}/ledger?accountId={accounts["Bank"].Id}&companyId={t.Company.Id}&from=2026-09-16&to=2026-09-30"))!;
        Assert.Equal((-10_000m, 8_000m, -2_000m), (ledger.Opening, ledger.Debit, ledger.Closing));
        Assert.Equal(t.Customer.LegalName, ledger.Lines.Single().Particulars);
        var parties = (await t.Admin.GetFromJsonAsync<List<PartyBalanceRow>>($"{Api}/party-balances?accountId={accounts["Vendors"].Id}&{period}"))!;
        Assert.Equal(-13_200m, Assert.Single(parties).Closing);

        // A cancelled document leaves the books.
        await Read<ReceiptDto>(await t.Admin.PostAsJsonAsync($"/api/v1/receipts/{t.Receipt.Id}/cancel", new ActionRequest("Bounced", null)));
        tb = (await t.Admin.GetFromJsonAsync<TrialBalanceDto>($"{Api}/trial-balance?{period}"))!;
        Assert.Equal(11_800m, Closing("Customers"));
        Assert.Equal(tb.ClosingDebit, tb.ClosingCredit);

        foreach (var report in new[] { "day-book", "trial-balance", "profit-loss", "cash-flow", "balance-sheet", $"ledger?accountId={accounts["Bank"].Id}" })
            Assert.Equal(HttpStatusCode.OK, (await t.Admin.GetAsync($"{Api}/{report}{(report.Contains('?') ? '&' : '?')}{period}&format=xlsx")).StatusCode);
    }

    [Fact]
    public async Task Employee_expenses_advances_and_refunds_settle_on_the_employee_statement()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"E{s}");
        var employee = await Read<Platform.Modules.People.Endpoints.EmployeeDto>(await admin.PostAsJsonAsync("/api/v1/employees",
            new { code = $"E{s}", name = $"Asha {s}", companyId = company.Id, costMethod = 1 }));
        async Task Act(string path, Guid id, params (string Action, ClaimActionRequest Body)[] steps)
        {
            foreach (var (action, body) in steps)
            {
                var r = await admin.PostAsJsonAsync($"/api/v1/{path}/{id}/{action}", body);
                Assert.True(r.IsSuccessStatusCode, $"{path} {action}: {await r.Content.ReadAsStringAsync()}");
            }
        }

        var none = new ClaimActionRequest(null, null);
        var advance = await Read<AdvanceDto>(await admin.PostAsJsonAsync("/api/v1/advances", new { documentDate = "2026-09-01", companyId = company.Id, employeeId = employee.Id, purpose = "Site visit", amount = 5_000 }));
        await Act("advances", advance.Header.Id, ("submit", none), ("approve", none), ("pay", new ClaimActionRequest(null, null, Day(9, 2), PayoutMode.Cash, "Voucher 1")));
        var expense = await Read<ExpenseDto>(await admin.PostAsJsonAsync("/api/v1/expenses", new ExpenseRequest(Day(9, 4), company.Id, PayeeType.Employee, employee.Id,
            null, null, null, advance.Header.Id, null, null, [new ExpenseLineRequest(await IdOf(admin, "/api/v1/expense-categories", "FOOD"), "Meals", null, 3_500, null)], null, null)));
        await Act("expenses", expense.Header.Id, ("submit", none), ("approve", none));
        var settled = await admin.PostAsJsonAsync($"/api/v1/advances/{advance.Header.Id}/settle", new { paymentReference = "Cash back", refundReference = "Cash back", remarks = "Done", paidOn = "2026-09-06" });
        Assert.True(settled.IsSuccessStatusCode, await settled.Content.ReadAsStringAsync());

        var statement = (await admin.GetFromJsonAsync<StatementDto>($"/api/v1/reports/employee-statement?employeeId={employee.Id}&to=2027-12-31"))!;
        Assert.Equal(0, statement.Closing);
        Assert.Equal(["Advance", "Expense", "Advance returned"], statement.Lines.Select(l => l.Type).OrderBy(x => x switch { "Advance" => 0, "Expense" => 1, _ => 2 }));
        Assert.Equal((5_000m, 5_000m), (statement.Debits, statement.Credits));
        var accounts = await AccountsAsync(admin);
        var cash = (await admin.GetFromJsonAsync<LedgerDto>($"{Api}/ledger?accountId={accounts["Cash"].Id}&companyId={company.Id}&from=2026-04-01&to=2027-12-31"))!;
        Assert.Equal(-3_500m, cash.Closing);
    }

    [Fact]
    public async Task Vouchers_must_balance_follow_their_type_and_cannot_change_once_posted()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"J{s}");
        var customer = await CustomerAsync(admin, s);
        var a = await AccountsAsync(admin);
        foreach (var kind in new[] { PartyKind.Customer, PartyKind.Vendor, PartyKind.Employee })
            Assert.Equal(kind == PartyKind.Customer, (await admin.GetFromJsonAsync<List<PartyOption>>($"{Api}/parties/{kind}"))!.Any(p => p.Id == customer.Id));

        // A control account needs its party, other accounts must not have one, and each line has one side.
        async Task Refused(string expected, params VoucherLineRequest[] lines) => Assert.Contains(expected, await Problem(await admin.PostAsJsonAsync($"{Api}/vouchers",
            new VoucherRequest(VoucherType.Journal, Day(9, 1), company.Id, null, null, lines, null)), HttpStatusCode.BadRequest));
        await Refused("Pick the customer", Dr(a["Customers"], 100), Cr(a["Sales"], 100));
        await Refused("not kept by party", Dr(a["Rent"], 100, customer.Id), Cr(a["Salaries"], 100));
        await Refused("either a debit or a credit", new VoucherLineRequest(a["Rent"].Id, null, null, 5, 5, null));

        // A draft can wait out of balance, but not be posted.
        var draft = await SaveAsync(admin, VoucherType.Journal, Day(9, 1), company.Id, Dr(a["Rent"], 100), Cr(a["Salaries payable"], 90));
        Assert.Null(draft.VoucherNo);
        Assert.Contains("must be equal", await Problem(await PostAsync(admin, draft), HttpStatusCode.UnprocessableEntity));
        draft = await Read<VoucherDetailDto>(await admin.PutAsJsonAsync($"{Api}/vouchers/{draft.Id}", new VoucherRequest(VoucherType.Journal, Day(9, 1), company.Id, "R1", "Rent due",
            [Dr(a["Rent"], 100), Cr(a["Salaries payable"], 100)], draft.RowVersion)));
        var posted = await Read<VoucherDetailDto>(await PostAsync(admin, draft));
        Assert.StartsWith("JV/2026-27/", posted.VoucherNo);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync($"{Api}/vouchers/{posted.Id}", new VoucherRequest(VoucherType.Journal, Day(9, 1), company.Id, null, null,
            [Dr(a["Rent"], 1), Cr(a["Salaries payable"], 1)], posted.RowVersion))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"{Api}/vouchers/{posted.Id}")).StatusCode);

        async Task Wrong(VoucherType type, string expected, params VoucherLineRequest[] lines) =>
            Assert.Contains(expected, await Problem(await PostAsync(admin, await SaveAsync(admin, type, Day(9, 1), company.Id, lines)), HttpStatusCode.UnprocessableEntity));
        await Wrong(VoucherType.Journal, "cannot use a cash or bank", Dr(a["Rent"], 10), Cr(a["Cash"], 10));
        await Wrong(VoucherType.Contra, "between cash and bank", Dr(a["Rent"], 10), Cr(a["Cash"], 10));
        await Wrong(VoucherType.Payment, "must credit", Dr(a["Cash"], 10), Cr(a["Rent"], 10));
        await Wrong(VoucherType.Receipt, "must debit", Dr(a["Rent"], 10), Cr(a["Cash"], 10));

        // Opening balances and write-offs show on the customer's statement of account.
        await EnterAsync(admin, VoucherType.Opening, Day(4, 1), company.Id, Dr(a["Customers"], 5_000, customer.Id), Cr(a["Opening balance difference"], 5_000));
        var opened = (await admin.GetFromJsonAsync<TrialBalanceDto>($"{Api}/trial-balance?companyId={company.Id}&from=2026-04-01&to=2026-04-30"))!;
        Assert.Equal((5_000m, 5_000m, 0m), (opened.OpeningDebit, opened.OpeningCredit, opened.Debit));
        var writeOff = await EnterAsync(admin, VoucherType.Journal, Day(9, 2), company.Id, Dr(a["General expenses"], 200), Cr(a["Customers"], 200, customer.Id));
        var statement = (await admin.GetFromJsonAsync<StatementDto>($"/api/v1/reports/customer-statement?customerId={customer.Id}&to=2026-09-30"))!;
        Assert.Equal([5_000m, 4_800m], statement.Lines.Select(l => l.Balance));
        Assert.Contains((await admin.GetFromJsonAsync<List<VoucherDto>>("/api/v1/accounting/vouchers?from=2026-09-01&to=2026-09-30"))!, v => v.SourceId == writeOff.Id && v.Balanced);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"{Api}/vouchers/{writeOff.Id}/cancel", new VoucherActionRequest(" ", null))).StatusCode);
        var cancelled = await Read<VoucherDetailDto>(await admin.PostAsJsonAsync($"{Api}/vouchers/{writeOff.Id}/cancel", new VoucherActionRequest("Entered twice", null)));
        Assert.Equal(VoucherStatus.Cancelled, cancelled.Status);
        statement = (await admin.GetFromJsonAsync<StatementDto>($"/api/v1/reports/customer-statement?customerId={customer.Id}&to=2026-09-30"))!;
        Assert.Equal(5_000m, statement.Closing);
    }

    [Fact]
    public async Task Profit_carries_forward_and_a_closed_year_refuses_postings()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var company = await CreateCompanyAsync(admin, $"Y{Unique()}", 2024);
        var next = await admin.PostAsJsonAsync($"/api/v1/companies/{company.Id}/financial-years", new FinancialYearRequest("2025-26", Day(4, 1, 2025), Day(3, 31)));
        Assert.True(next.IsSuccessStatusCode);
        var a = await AccountsAsync(admin);
        await EnterAsync(admin, VoucherType.Receipt, Day(5, 1, 2024), company.Id, Dr(a["Bank"], 1_000), Cr(a["Interest received"], 1_000));
        await EnterAsync(admin, VoucherType.Payment, Day(5, 1, 2025), company.Id, Dr(a["Rent"], 300), Cr(a["Bank"], 300));

        var tb = (await admin.GetFromJsonAsync<TrialBalanceDto>($"{Api}/trial-balance?companyId={company.Id}&from=2025-04-01&to=2026-03-31"))!;
        Assert.DoesNotContain(tb.Rows, r => r.Name == "Interest received");
        Assert.Equal(1_000m, tb.Rows.Single(r => r.Name == "Profit brought forward").ClosingCredit);
        Assert.Equal((tb.OpeningDebit, tb.ClosingDebit), (tb.OpeningCredit, tb.ClosingCredit));
        var ledger = (await admin.GetFromJsonAsync<LedgerDto>($"{Api}/ledger?accountId={a["Profit brought forward"].Id}&companyId={company.Id}&from=2025-04-01&to=2026-03-31"))!;
        Assert.Equal(-1_000m, ledger.Closing);

        var bs = (await admin.GetFromJsonAsync<BalanceSheetDto>($"{Api}/balance-sheet?companyId={company.Id}&asOf=2026-03-31"))!;
        Assert.Equal(0, bs.Difference);
        var profit = bs.Equity.Rows.Single(r => r.Name == "Profit for the year");
        Assert.Equal((-300m, 1_000m), (profit.Amount, profit.Previous));
        Assert.Equal((700m, 1_000m), (bs.Equity.Amount, bs.Equity.Previous));

        // Every year is listed, however many the companies have between them.
        for (var y = 2040; y < 2100; y++)
            Assert.True((await admin.PostAsJsonAsync($"/api/v1/companies/{company.Id}/financial-years", new FinancialYearRequest($"{y}", Day(4, 1, y), Day(3, 31, y + 1)))).IsSuccessStatusCode);
        var years = (await admin.GetFromJsonAsync<List<YearDto>>($"{Api}/years"))!.Where(y => y.CompanyId == company.Id).ToDictionary(y => y.Code);
        Assert.Equal((1_000m, -300m), (years["2024-25"].NetProfit, years["2025-26"].NetProfit));
        Task<HttpResponseMessage> Set(string code, string action, string? why = null) => admin.PostAsJsonAsync($"{Api}/years/{years[code].Id}/{action}", new YearActionRequest(why));
        Assert.Contains("earlier years", await Problem(await Set("2025-26", "close"), HttpStatusCode.UnprocessableEntity));
        var draft = await SaveAsync(admin, VoucherType.Journal, Day(6, 1, 2024), company.Id, Dr(a["Rent"], 5), Cr(a["Salaries payable"], 5));
        Assert.Contains("draft vouchers", await Problem(await Set("2024-25", "close"), HttpStatusCode.UnprocessableEntity));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Api}/vouchers/{draft.Id}")).StatusCode);
        Assert.True((await Read<YearDto>(await Set("2024-25", "close"))).IsClosed);

        draft = await SaveAsync(admin, VoucherType.Journal, Day(6, 1, 2024), company.Id, Dr(a["Rent"], 5), Cr(a["Salaries payable"], 5));
        Assert.Contains("is closed", await Problem(await PostAsync(admin, draft), HttpStatusCode.UnprocessableEntity));
        Assert.Contains("reason", await Problem(await Set("2024-25", "reopen"), HttpStatusCode.UnprocessableEntity));
        Assert.False((await Read<YearDto>(await Set("2024-25", "reopen", "Audit adjustment"))).IsClosed);
        await Read<VoucherDetailDto>(await PostAsync(admin, draft));
    }

    [Fact]
    public async Task Bank_accounts_get_their_own_ledger_by_rule_and_reconcile_to_the_bank_statement()
    {
        var t = await TradeAsync();
        var bank = await Read<BankAccountDto>(await t.Admin.PostAsJsonAsync($"/api/v1/companies/{t.Company.Id}/bank-accounts",
            new BankAccountRequest("HDFC Bank", null, "Current", "50100012345678", "HDFC0000001", true, true, null, null)));
        var chart = (await t.Admin.GetFromJsonAsync<ChartDto>($"{Api}/accounts"))!;
        var code = $"B{Unique()}";
        var hdfc = await Read<AccountDto>(await t.Admin.PostAsJsonAsync($"{Api}/accounts",
            new AccountRequest(code, $"HDFC {code}", chart.Groups.Single(g => g.Name == "Bank accounts").Id, bank.Id, null, null, null)));
        Assert.True(hdfc.IsMoney);

        // The rule moves this company's bank receipts and payments, past ones included, to its own bank ledger.
        const string two = "2";
        Assert.Contains("one company", await Problem(await t.Admin.PutAsJsonAsync($"{Api}/posting-rules", new List<RuleDto> { new(RuleKinds.MoneyIn, two, null, hdfc.Id) }), HttpStatusCode.BadRequest));
        Assert.Contains("cash or bank", await Problem(await t.Admin.PutAsJsonAsync($"{Api}/posting-rules",
            new List<RuleDto> { new(RuleKinds.MoneyIn, two, t.Company.Id, chart.Accounts.Single(x => x.Name == "Rent").Id) }), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await t.Admin.PutAsJsonAsync($"{Api}/posting-rules",
            new List<RuleDto> { new(RuleKinds.MoneyIn, two, t.Company.Id, hdfc.Id), new(RuleKinds.MoneyOut, two, t.Company.Id, hdfc.Id) })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await t.Admin.DeleteAsync($"{Api}/accounts/{hdfc.Id}")).StatusCode);

        Task<ReconciliationDto?> Sheet(string more = "") => t.Admin.GetFromJsonAsync<ReconciliationDto>($"{Api}/bank-reconciliation?accountId={hdfc.Id}&asOf=2026-09-30{more}");
        var sheet = (await Sheet())!;
        Assert.Equal((-2_000m, 8_000m, 10_000m, 0m), (sheet.BookBalance, sheet.DepositsNotCleared, sheet.WithdrawalsNotCleared, sheet.BankBalance));
        var deposit = sheet.Entries.Single(e => e.Deposit > 0);
        Assert.Equal(t.Customer.LegalName, deposit.Particulars);

        Assert.Equal(HttpStatusCode.NoContent, (await t.Admin.PutAsJsonAsync($"{Api}/bank-reconciliation",
            new ClearRequest(hdfc.Id, [new ClearItem(deposit.SourceType, deposit.SourceId, Day(9, 22))]))).StatusCode);
        sheet = (await Sheet())!;
        Assert.Equal((-2_000m, 8_000m), (sheet.BookBalance, sheet.BankBalance));
        Assert.Single(sheet.Entries);
        Assert.Equal(2, (await Sheet("&all=true"))!.Entries.Count);
        // Before the bank date it was still on its way.
        var earlier = (await t.Admin.GetFromJsonAsync<ReconciliationDto>($"{Api}/bank-reconciliation?accountId={hdfc.Id}&asOf=2026-09-21"))!;
        Assert.Equal(8_000m, earlier.DepositsNotCleared);
        Assert.Equal(HttpStatusCode.BadRequest, (await t.Admin.PutAsJsonAsync($"{Api}/bank-reconciliation",
            new ClearRequest(hdfc.Id, [new ClearItem("receipt", Guid.NewGuid(), Day(9, 22))]))).StatusCode);
    }

    [Fact]
    public async Task Chart_keeps_the_accounts_documents_need_and_follows_new_expense_categories()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var chart = (await admin.GetFromJsonAsync<ChartDto>($"{Api}/accounts?balances=true"))!;
        var sales = chart.Accounts.Single(a => a.Name == "Sales");
        Assert.True(sales.PostedByDocuments);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"{Api}/accounts/{sales.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"{Api}/accounts/{sales.Id}",
            new AccountRequest(sales.Code, sales.Name, chart.Groups.Single(g => g.Name == "Indirect income").Id, null, null, null, sales.RowVersion))).StatusCode);

        var group = await Read<GroupDto>(await admin.PostAsJsonAsync($"{Api}/groups", new GroupRequest($"Vehicles {s}", chart.Groups.Single(g => g.Name == "Fixed assets").Id, null)));
        Assert.Equal(AccountNature.Asset, group.Nature);
        var van = await Read<AccountDto>(await admin.PostAsJsonAsync($"{Api}/accounts", new AccountRequest($"V{s}", $"Van {s}", group.Id, null, null, null, null)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"{Api}/groups/{group.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"{Api}/accounts", new AccountRequest($"V{s}", "Another", group.Id, null, null, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Api}/accounts/{van.Id}")).StatusCode);

        await admin.PostAsJsonAsync("/api/v1/expense-categories", new { code = $"X{s}", name = $"Courier {s}" });
        chart = (await admin.GetFromJsonAsync<ChartDto>($"{Api}/accounts"))!;
        var courier = chart.Accounts.Single(a => a.Name == $"Courier {s}");
        var rules = (await admin.GetFromJsonAsync<RulesDto>($"{Api}/posting-rules"))!;
        Assert.Contains(rules.Rules, r => r.Kind == RuleKinds.ExpenseCategory && r.AccountId == courier.Id);
    }

    [Fact]
    public async Task The_books_respect_permissions_companies_and_tenants()
    {
        var t = await TradeAsync();
        var other = await CreateCompanyAsync(t.Admin, $"O{Unique()}");
        var a = await AccountsAsync(t.Admin);
        var hidden = await EnterAsync(t.Admin, VoucherType.Receipt, Day(9, 3), other.Id, Dr(a["Cash"], 777), Cr(a["Interest received"], 777));

        var clerk = await factory.CreateUserClientAsync(t.Admin, [Permissions.Finance.View], false, [t.Company.Id]);
        var tb = (await clerk.GetFromJsonAsync<TrialBalanceDto>($"{Api}/trial-balance?from=2026-09-01&to=2026-09-30"))!;
        Assert.DoesNotContain(tb.Rows, r => r.Name == "Interest received");
        Assert.Equal(3_800m, tb.Rows.Single(r => r.Name == "Customers").ClosingDebit);
        Assert.Empty((await clerk.GetFromJsonAsync<TrialBalanceDto>($"{Api}/trial-balance?companyId={other.Id}&from=2026-09-01&to=2026-09-30"))!.Rows);
        Assert.Equal(HttpStatusCode.NotFound, (await clerk.GetAsync($"{Api}/vouchers/{hidden.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"{Api}/vouchers", new { })).StatusCode);
        var outsider = await factory.CreateUserClientAsync(t.Admin, [Permissions.Sales.View]);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"{Api}/trial-balance")).StatusCode);

        var code = $"T{Unique()}";
        await factory.CreateTenantAsync(code, $"{code}@x.local");
        var stranger = await factory.CreateSignedInClientAsync(code, $"{code}@x.local");
        Assert.Empty((await stranger.GetFromJsonAsync<TrialBalanceDto>($"{Api}/trial-balance?from=2026-04-01&to=2027-03-31"))!.Rows);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{Api}/ledger?accountId={a["Bank"].Id}")).StatusCode);
        Assert.Empty((await stranger.GetFromJsonAsync<PagedResult<VoucherListItem>>($"{Api}/vouchers"))!.Items);
    }
}
