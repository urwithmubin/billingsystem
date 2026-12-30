using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Expenses.Endpoints;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Reports.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class RegisterTests(PlatformFactory factory)
{
    [Fact]
    public async Task Registers_statements_tax_summary_and_dashboards_add_up()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"T{s}");
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");
        var tds = await IdOf(admin, "/api/v1/tax-deductions", "TDS194J2");
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"C{s}", "Statement Buyer Pvt Ltd", null, null, null, null,
            new AddressModel(null, null, "Mysuru", "Karnataka", null, "IN"), null, null, null, null, 30, null, null, null, null, null)));
        var vendor = await Read<VendorDto>(await admin.PostAsJsonAsync("/api/v1/vendors", new VendorRequest($"V{s}", "Statement Vendor", null, null, null, null,
            new AddressModel(null, null, "Bengaluru", "Karnataka", null, "IN"), null, null, null, null, null, null, null, null, tds, null, null, null)));
        var (material, _, _) = await CreateMaterialAsync(admin, s);
        // A user who sees only this company, so tenant-wide totals stay deterministic.
        var viewer = await factory.CreateUserClientAsync(admin, [Permissions.Reports.View, Permissions.Sales.View, Permissions.Expenses.View], false, [company.Id]);

        async Task<InvoiceDto> Posted(DateOnly date, decimal rate)
        {
            var inv = await Read<InvoiceDto>(await admin.PostAsJsonAsync("/api/v1/invoices", new InvoiceRequest(date, null, company.Id, null, customer.Id, null, null, null, [], null, null,
                [new InvoiceLineRequest(InvoiceItemKind.Material, material.Id, null, null, null, null, 1, rate, null, gst18)], null)));
            foreach (var action in new[] { "submit", "approve", "post" })
            {
                var r = await admin.PostAsJsonAsync($"/api/v1/invoices/{inv.Id}/{action}", new ActionRequest(null, null));
                if (r.IsSuccessStatusCode) inv = await Read<InvoiceDto>(r);
            }

            Assert.Equal(InvoiceStatus.Posted, inv.Status);
            return inv;
        }

        var first = await Posted(new DateOnly(2026, 10, 5), 10_000);   // 11,800
        var second = await Posted(new DateOnly(2026, 10, 20), 5_000);  // 5,900
        await Read<ReceiptDto>(await admin.PostAsJsonAsync("/api/v1/receipts", new ReceiptRequest(new DateOnly(2026, 10, 25), company.Id, null, customer.Id, null,
            PaymentMode.Bank, "UTR1", null, null, 8_000, null, [new AllocationRequest(first.Id, 8_000)])));
        var note = await Read<CreditNoteDto>(await admin.PostAsJsonAsync("/api/v1/credit-notes",
            new CreditNoteRequest(second.Id, new DateOnly(2026, 10, 28), "Discount agreed", [new CreditNoteLineRequest(1, null, 1_000)], null)));
        await Read<CreditNoteDto>(await admin.PostAsJsonAsync($"/api/v1/credit-notes/{note.Id}/post", new ActionRequest(null, null)));

        // Invoice register.
        var register = await viewer.GetFromJsonAsync<List<InvoiceRegisterRow>>($"/api/v1/reports/invoice-register?customerId={customer.Id}");
        Assert.Equal(2, register!.Count);
        Assert.Equal(900m, register[0].Cgst);
        Assert.Equal(900m, register[0].Sgst);
        Assert.Equal(0m, register[0].Igst);
        Assert.Equal(3_800m, register[0].Outstanding);
        Assert.Equal(1_180m, register[1].Credited);
        Assert.Equal(4_720m, register[1].Outstanding);

        // Customer statement: invoice 1 is brought forward.
        var statement = await viewer.GetFromJsonAsync<StatementDto>($"/api/v1/reports/customer-statement?customerId={customer.Id}&from=2026-10-10&to=2026-10-31");
        Assert.Equal(11_800m, statement!.Opening);
        Assert.Equal(["Opening", "Invoice", "Receipt", "Credit note"], statement.Lines.Select(l => l.Type));
        Assert.Equal([11_800m, 17_700m, 9_700m, 8_520m], statement.Lines.Select(l => l.Balance));
        Assert.Equal(8_520m, statement.Closing);
        Assert.Equal("Mysuru", statement.Party!.Address.City);
        Assert.Equal(company.Id, Assert.Single(statement.CompanyIds));

        // Vendor bill with TDS, paid in part.
        var bill = await Read<ExpenseDto>(await admin.PostAsJsonAsync("/api/v1/expenses", new ExpenseRequest(new DateOnly(2026, 10, 12), company.Id, PayeeType.Vendor, null, vendor.Id,
            null, null, null, "SV/9", null, [new ExpenseLineRequest(await IdOf(admin, "/api/v1/expense-categories", "OFFICE"), "Printers", null, 20_000, gst18)], null, null)));
        Assert.Equal(23_200m, bill.NetTotal);
        foreach (var action in new[] { "submit", "approve" })
        {
            await Read<ExpenseDto>(await admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/{action}", new ClaimActionRequest(null, null)));
        }

        await Read<ExpenseDto>(await admin.PostAsJsonAsync($"/api/v1/expenses/{bill.Header.Id}/pay",
            new ClaimActionRequest(null, null, new DateOnly(2026, 10, 15), PayoutMode.Bank, "UTR9", 10_000)));
        var vendorStatement = await viewer.GetFromJsonAsync<StatementDto>($"/api/v1/reports/vendor-statement?vendorId={vendor.Id}");
        Assert.Equal([23_200m, 13_200m], vendorStatement!.Lines.Select(l => l.Balance));
        Assert.Equal("Statement Vendor", vendorStatement.Party!.Name);
        Assert.Equal("Statement Vendor", bill.Vendor!.Name);

        var expenses = await viewer.GetFromJsonAsync<List<ExpenseRegisterRow>>($"/api/v1/reports/expense-register?vendorId={vendor.Id}");
        var expenseRow = Assert.Single(expenses!);
        Assert.Equal(10_000m, expenseRow.Paid);
        Assert.Equal(13_200m, expenseRow.Balance);

        // Tax summary for October: output GST net of the credit note, input GST, TDS on the vendor.
        var tax = await viewer.GetFromJsonAsync<List<TaxSummaryRow>>("/api/v1/reports/tax-summary?from=2026-10-01&to=2026-10-31");
        decimal Section(string prefix) => tax!.Where(t => t.Section.StartsWith(prefix)).Sum(t => t.Amount);
        Assert.Equal(2_520m, Section("Output"));   // (900+450-90) × 2
        Assert.Equal(3_600m, Section("Input"));
        Assert.Equal(400m, Section("Deducted from vendors"));
        Assert.Equal(0m, Section("Deducted by customers"));
        Assert.Equal(14_000m, tax!.Where(t => t.Section.StartsWith("Output") && t.Code.StartsWith("CGST")).Sum(t => t.BaseAmount));

        // Excel download: a real workbook with readable headers.
        var xlsx = await viewer.GetAsync($"/api/v1/reports/invoice-register?customerId={customer.Id}&format=xlsx");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
        using (var zip = new ZipArchive(await xlsx.Content.ReadAsStreamAsync()))
        {
            var sheet = await new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEndAsync();
            Assert.Contains("Invoice no", sheet);
            Assert.Contains(first.InvoiceNo!, sheet);
        }

        var csv = await viewer.GetStringAsync($"/api/v1/reports/receipt-register?customerId={customer.Id}&format=csv");
        Assert.Contains("UTR1", csv);

        // Finance dashboard tiles for this company only.
        var finance = await viewer.GetFromJsonAsync<FinanceDashboardDto>("/api/v1/dashboard/finance");
        var open = Assert.Single(finance!.Invoices, t => t.Key == "open");
        Assert.Equal(2, open.Count);
        Assert.Equal(8_520m, open.Amount);
        Assert.Equal(13_200m, Assert.Single(finance.Payables, t => t.Key == "vendor-due").Amount);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/v1/dashboard/store")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/v1/reports/employee-claims?format=xlsx")).StatusCode);

        // Reports need reports.view; another company's user sees nothing of this customer.
        var outsider = await factory.CreateUserClientAsync(admin, [Permissions.Masters.View]);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync("/api/v1/reports/tax-summary")).StatusCode);
        var otherCompany = await CreateCompanyAsync(admin, $"U{s}");
        var otherViewer = await factory.CreateUserClientAsync(admin, [Permissions.Reports.View], false, [otherCompany.Id]);
        Assert.Empty((await otherViewer.GetFromJsonAsync<List<InvoiceRegisterRow>>($"/api/v1/reports/invoice-register?customerId={customer.Id}"))!);
    }

    [Fact]
    public async Task Orders_close_to_expiry_raise_a_notification()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"X{s}");
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"X{s}", "Expiring PO Ltd", null, null, null, null,
            new AddressModel(null, null, "Pune", "Maharashtra", null, "IN"), null, null, null, null, 30, null, null, null, null, null)));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var order = await Read<CustomerOrderDto>(await admin.PostAsJsonAsync("/api/v1/customer-orders", new CustomerOrderRequest(CustomerOrderType.PurchaseOrder,
            $"PO-{s}", today.AddDays(-30), company.Id, customer.Id, null, null, today.AddDays(5), 100_000, true, null, null, null)));
        await Read<CustomerOrderDto>(await admin.PostAsJsonAsync($"/api/v1/customer-orders/{order.Id}/activate", new ActionRequest(null, null)));

        var sales = await factory.CreateUserClientAsync(admin, [Permissions.Sales.View], false, [company.Id]);
        var notes = await sales.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications");
        Assert.Contains(notes!, n => n.Kind == "order-expiry" && n.Title.Contains(customer.Code));

        var store = await factory.CreateUserClientAsync(admin, [Permissions.Store.View], false, [company.Id]);
        Assert.DoesNotContain((await store.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications"))!, n => n.Kind == "order-expiry");
    }
}
