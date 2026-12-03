using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Expenses.Endpoints;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Reports.Accounting;
using Platform.Modules.Reports.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class AccountingTests(PlatformFactory factory)
{
    [Fact]
    public async Task Vouchers_balance_need_every_ledger_mapped_and_export_once_with_a_trace()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"A{s}");
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");
        var tds = await IdOf(admin, "/api/v1/tax-deductions", "TDS194J2");
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"C{s}", "Ledger Buyer Pvt Ltd", null, null, null, null,
            new AddressModel(null, null, "Mysuru", "Karnataka", null, "IN"), null, null, null, null, 30, null, null, null, null, null)));
        var vendor = await Read<VendorDto>(await admin.PostAsJsonAsync("/api/v1/vendors", new VendorRequest($"V{s}", "Ledger Vendor", null, null, null, null,
            new AddressModel(null, null, "Bengaluru", "Karnataka", null, "IN"), null, null, null, null, null, null, null, null, tds, null, null, null)));
        var (material, _, _) = await CreateMaterialAsync(admin, s);
        // Sees only this company, so the vouchers are just the ones made here.
        var accountant = await factory.CreateUserClientAsync(admin, [Permissions.Accounting.Export], false, [company.Id]);
        var outsider = await factory.CreateUserClientAsync(admin, [Permissions.Reports.View]);

        var invoice = await Read<InvoiceDto>(await admin.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(new DateOnly(2026, 9, 5), null, company.Id, null, customer.Id,
            null, null, null, [], null, null, [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1, 10_000, null, gst18)], null)));
        foreach (var action in new[] { "submit", "approve", "post" })
        {
            var r = await admin.PostAsJsonAsync($"/api/v1/invoices/{invoice.Id}/{action}", new ActionRequest(null, null));
            if (r.IsSuccessStatusCode) invoice = await Read<InvoiceDto>(r);
        }

        Assert.Equal(InvoiceStatus.Posted, invoice.Status);
        await Read<ReceiptDto>(await admin.PostAsJsonAsync("/api/v1/receipts", new ReceiptRequest(new DateOnly(2026, 9, 20), company.Id, null, customer.Id, null,
            PaymentMode.Bank, "UTR1", null, null, 8_000, null, [new AllocationRequest(invoice.Id, 8_000)])));
        var bill = await Read<ExpenseDto>(await admin.PostAsJsonAsync("/api/v1/expenses", new ExpenseRequest(new DateOnly(2026, 9, 12), company.Id, PayeeType.Vendor, null,
            vendor.Id, null, null, null, "LV/1", null, [new ExpenseLineRequest(await IdOf(admin, "/api/v1/expense-categories", "OFFICE"), "Printers", null, 20_000, gst18)],
            null, null)));
        foreach (var action in new[] { "submit", "approve" })
        {
            await Read<ExpenseDto>(await admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/{action}", new ClaimActionRequest(null, null)));
        }

        await Read<ExpenseDto>(await admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/pay",
            new ClaimActionRequest(null, null, new DateOnly(2026, 9, 15), PayoutMode.Bank, "UTR9", 10_000)));

        const string period = "from=2026-09-01&to=2026-09-30";
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"/api/v1/accounting/vouchers?{period}")).StatusCode);
        var vouchers = (await accountant.GetFromJsonAsync<List<VoucherDto>>($"/api/v1/accounting/vouchers?{period}"))!;
        Assert.Equal(["invoice", "expense", "vendor-payment", "receipt"], vouchers.Select(v => v.SourceType));
        Assert.All(vouchers, v => Assert.True(v.Balanced, v.DocumentNo));
        Assert.All(vouchers, v => Assert.False(v.Mapped));

        // Invoice: Dr customer 11,800; Cr sales 10,000, CGST 900, SGST 900.
        var sale = vouchers[0];
        Assert.Equal(11_800m, sale.Debit);
        Assert.Equal(11_800m, sale.Lines.Single(l => l.Type == MappingTypes.Customer).Debit);
        Assert.Equal(10_000m, sale.Lines.Single(l => l.Key == "sales").Credit);
        Assert.Equal(1_800m, sale.Lines.Where(l => l.Type == MappingTypes.Tax).Sum(l => l.Credit));

        // Vendor bill: Dr office 20,000 + input GST 3,600; Cr vendor 23,200, TDS 400.
        var purchase = vouchers[1];
        Assert.Equal(23_600m, purchase.Debit);
        Assert.Equal(23_200m, purchase.Lines.Single(l => l.Type == MappingTypes.Vendor).Credit);
        Assert.Equal(400m, purchase.Lines.Single(l => l.Type == MappingTypes.Tax && l.Credit > 0).Credit);

        // Nothing goes out while any ledger is unmapped.
        var blocked = await Problem(await accountant.PostAsJsonAsync("/api/v1/accounting/exports", new ExportRequest(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30))),
            HttpStatusCode.UnprocessableEntity);
        Assert.Contains("Ledger Buyer Pvt Ltd", blocked);

        Assert.Equal(HttpStatusCode.BadRequest, (await accountant.PutAsJsonAsync("/api/v1/accounting/mappings/customer",
            new List<MappingItem> { new("not-a-customer", "X") })).StatusCode);
        foreach (var type in new[] { MappingTypes.Customer, MappingTypes.Vendor, MappingTypes.Tax, MappingTypes.ExpenseCategory, MappingTypes.PaymentMode, MappingTypes.General })
        {
            var rows = (await accountant.GetFromJsonAsync<List<MappingRow>>($"/api/v1/accounting/mappings/{type}"))!;
            Assert.Equal(HttpStatusCode.NoContent, (await accountant.PutAsJsonAsync($"/api/v1/accounting/mappings/{type}",
                rows.Select(r => new MappingItem(r.Key, $"{r.Name} A/c")).ToList())).StatusCode);
        }

        var customers = (await accountant.GetFromJsonAsync<List<MappingRow>>("/api/v1/accounting/mappings/customer"))!;
        Assert.Equal("Ledger Buyer Pvt Ltd A/c", customers.Single(r => r.Key == customer.Id.ToString()).Ledger);
        var summary = (await accountant.GetFromJsonAsync<List<MappingSummary>>("/api/v1/accounting/mappings"))!;
        Assert.Equal(2, summary.Single(m => m.Type == MappingTypes.General).Mapped);

        var export = await Read<ExportDto>(await accountant.PostAsJsonAsync("/api/v1/accounting/exports",
            new ExportRequest(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30))));
        Assert.Equal(4, export.Documents);
        Assert.Equal(11_800m + 23_600m + 10_000m + 8_000m, export.TotalDebit);
        Assert.StartsWith("ACC-2026-", export.ExportNo);

        // Each document goes once: a second export of the same period has nothing left.
        await Problem(await accountant.PostAsJsonAsync("/api/v1/accounting/exports", new ExportRequest(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30))),
            HttpStatusCode.Conflict);
        Assert.Empty((await accountant.GetFromJsonAsync<List<VoucherDto>>($"/api/v1/accounting/vouchers?{period}&pending=true"))!);

        // The file is the batch as exported, even if a mapping changes later.
        await accountant.PutAsJsonAsync("/api/v1/accounting/mappings/customer", new List<MappingItem> { new(customer.Id.ToString(), "Renamed A/c") });
        var csv = await accountant.GetStringAsync($"/api/v1/accounting/exports/{export.Id}/file");
        Assert.Contains("Ledger Buyer Pvt Ltd A/c", csv);
        Assert.DoesNotContain("Renamed A/c", csv);
        Assert.Contains(export.ExportNo, csv);

        // Trace from the invoice to the batch and the accounting system's voucher number.
        var entry = Assert.Single((await accountant.GetFromJsonAsync<List<EntryDto>>($"/api/v1/accounting/entries?sourceId={invoice.Id}"))!);
        Assert.Equal(export.ExportNo, entry.ExportNo);
        Assert.Equal(HttpStatusCode.NoContent, (await accountant.PutAsJsonAsync($"/api/v1/accounting/entries/{entry.Id}/reference",
            new ReferenceRequest("SALES/0042"))).StatusCode);
        entry = Assert.Single((await accountant.GetFromJsonAsync<List<EntryDto>>("/api/v1/accounting/entries?search=SALES/0042"))!);
        Assert.Equal(invoice.Id, entry.SourceId);
        Assert.NotNull(entry.ReferencedAt);
        var exports = (await accountant.GetFromJsonAsync<List<ExportDto>>("/api/v1/accounting/exports"))!;
        Assert.Equal(1, exports.Single(x => x.Id == export.Id).Referenced);
        var listed = (await accountant.GetFromJsonAsync<List<VoucherDto>>($"/api/v1/accounting/vouchers?{period}"))!;
        Assert.Equal("SALES/0042", listed.Single(v => v.SourceId == invoice.Id).ExternalReference);
    }

    [Fact]
    public async Task Saved_views_are_personal_unless_shared()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var page = $"test-{Unique()}";
        var analyst = await factory.CreateUserClientAsync(admin, [Permissions.Reports.View]);
        var other = await factory.CreateUserClientAsync(admin, [Permissions.Sales.View]);

        var mine = await Read<SavedViewDto>(await analyst.PostAsJsonAsync("/api/v1/saved-views", new SavedViewRequest(page, "My month", "?from=2026-11-01", false)));
        Assert.Equal("from=2026-11-01", mine.Query);
        var team = await Read<SavedViewDto>(await analyst.PostAsJsonAsync("/api/v1/saved-views", new SavedViewRequest(page, "Team view", "company=x", true)));
        // Same name replaces rather than duplicates.
        await Read<SavedViewDto>(await analyst.PostAsJsonAsync("/api/v1/saved-views", new SavedViewRequest(page, "My month", "from=2026-12-01", false)));
        Assert.Equal(["My month", "Team view"], (await analyst.GetFromJsonAsync<List<SavedViewDto>>($"/api/v1/saved-views?page={page}"))!.Select(v => v.Name));

        var seen = (await other.GetFromJsonAsync<List<SavedViewDto>>($"/api/v1/saved-views?page={page}"))!;
        var shared = Assert.Single(seen);
        Assert.Equal("Team view", shared.Name);
        Assert.False(shared.Mine);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/v1/saved-views/{team.Id}")).StatusCode);
        Assert.Contains("shared", await Problem(await other.PostAsJsonAsync("/api/v1/saved-views", new SavedViewRequest(page, "Mine", "", true)),
            HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await analyst.DeleteAsync($"/api/v1/saved-views/{team.Id}")).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<List<SavedViewDto>>($"/api/v1/saved-views?page={page}"))!);
    }
}
