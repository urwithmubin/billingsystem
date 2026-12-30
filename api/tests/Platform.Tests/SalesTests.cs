using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Core.Endpoints;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Workflow.Domain;
using Platform.Modules.Workflow.Endpoints;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class SalesTests(PlatformFactory factory)
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    private sealed record Setup(HttpClient Admin, string Suffix, Guid CompanyId, Guid LocalCustomer, Guid OtherStateCustomer, Guid MaterialId, Guid Gst18, Guid Tds2);

    private async Task<Setup> ArrangeAsync(bool requiresPo = false)
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"C{s}");
        var tds2 = await IdOf(admin, "/api/v1/tax-deductions", "TDS194J2");
        var local = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"L{s}", "Local Buyer Pvt Ltd", null, null, "29AAAAA0000A1Z5", null,
            new AddressModel(null, null, "Mysuru", "Karnataka", null, "IN"), null, null, null, null, 30, null, null, tds2, null, null, requiresPo)));
        var other = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"O{s}", "Mumbai Buyer Ltd", null, null, null, null,
            new AddressModel(null, null, "Mumbai", "Maharashtra", null, "IN"), null, null, null, null, 15, null, null, null, null, null)));
        var (material, _, _) = await CreateMaterialAsync(admin, s);
        var gst18 = await IdOf(admin, "/api/v1/tax-categories", "GST18");
        return new Setup(admin, s, company.Id, local.Id, other.Id, material.Id, gst18, tds2);
    }

    private static InvoiceRequest Invoice(Setup x, Guid customerId, decimal qty = 2, decimal rate = 1000, decimal discount = 10, Guid? orderId = null, Guid? taxCategory = null) =>
        new(Day, null, x.CompanyId, null, customerId, orderId, null, null, null, null, null,
            [new InvoiceLineRequest(InvoiceItemKind.Material, x.MaterialId, null, null, null, null, qty, rate, discount, taxCategory ?? x.Gst18)], null);

    private static async Task<InvoiceDto> Act(HttpClient client, Guid id, string action, string? remarks = null) =>
        await Read<InvoiceDto>(await client.PostAsJsonAsync($"/api/v1/invoices/{id}/{action}", new ActionRequest(remarks, null)));

    private static async Task<InvoiceDto> CreatePosted(HttpClient client, InvoiceRequest request)
    {
        var draft = await Read<InvoiceDto>(await client.PostAsJsonAsync("/api/v1/invoices", request));
        var submitted = await Act(client, draft.Id, "submit");
        if (submitted.Status == InvoiceStatus.Submitted) submitted = await Act(client, draft.Id, "approve");
        return await Act(client, draft.Id, "post");
    }

    [Fact]
    public async Task Invoice_taxes_follow_place_of_supply_and_customer_deduction()
    {
        var x = await ArrangeAsync();

        var local = await Read<InvoiceDto>(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.LocalCustomer)));
        Assert.Equal(InvoiceStatus.Draft, local.Status);
        Assert.Null(local.InvoiceNo);
        Assert.Equal(SupplyType.IntraState, local.SupplyType);
        Assert.Equal(2000m, local.Subtotal);
        Assert.Equal(200m, local.DiscountTotal);
        Assert.Equal(1800m, local.TaxableTotal);
        Assert.Equal(["CGST9", "SGST9"], local.TaxLines.Where(t => t.Kind == TaxLineKind.Addition).Select(t => t.Code).Order());
        Assert.Equal(324m, local.AdditionTotal);
        Assert.Equal(2124m, local.GrossTotal);
        var tds = Assert.Single(local.TaxLines, t => t.Kind == TaxLineKind.Deduction);
        Assert.Equal(36m, tds.Amount);
        Assert.Equal(2088m, local.NetTotal);
        Assert.Equal(Day.AddDays(30), local.DueDate);

        var interstate = await Read<InvoiceDto>(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.OtherStateCustomer)));
        Assert.Equal(SupplyType.InterState, interstate.SupplyType);
        Assert.Equal("IGST18", Assert.Single(interstate.TaxLines).Code);
        Assert.Equal(2124m, interstate.NetTotal);

        var posted = await CreatePosted(x.Admin, Invoice(x, x.LocalCustomer));
        Assert.StartsWith("INV/2026-27/", posted.InvoiceNo);
        Assert.Equal(InvoiceStatus.Posted, posted.Status);
        Assert.Equal(2088m, posted.Outstanding);
    }

    [Fact]
    public async Task Invoice_lists_the_companys_active_receipt_accounts()
    {
        var x = await ArrangeAsync();
        async Task Add(string number, bool receipts, bool payments, RecordStatus status = RecordStatus.Active) =>
            await Read<BankAccountDto>(await x.Admin.PostAsJsonAsync($"/api/v1/companies/{x.CompanyId}/bank-accounts",
                new BankAccountRequest("HDFC Bank", "MG Road", "Acme Pvt Ltd", number, "HDFC0001234", receipts, payments, status, null)));
        await Add("1001", true, false);
        await Add("1002", false, true);
        await Add("1003", true, true);
        await Add("1004", true, false, RecordStatus.Inactive);

        var invoice = await CreatePosted(x.Admin, Invoice(x, x.LocalCustomer));

        Assert.Equal(["1001", "1003"], invoice.BankAccounts!.Select(b => b.AccountNo));
    }

    [Fact]
    public async Task Sales_documents_carry_what_their_prints_need()
    {
        var x = await ArrangeAsync();
        var delivery = new AddressModel("Plot 9", null, "Hubballi", "Karnataka", "580020", "IN");
        var billing = new AddressModel("12 Palace Road", "Near Clock Tower", "Mysuru", "Karnataka", "570001", "IN");
        var request = new CustomerRequest($"P{x.Suffix}", "Print Buyer Ltd", null, null, "29AAAAA0000A1Z5", "AAAAA0000A", billing, delivery, "Asha", "asha@buyer.test", "080 1234",
            30, null, null, null, null, null);
        var customer = await Read<CustomerDto>(await x.Admin.PostAsJsonAsync("/api/v1/customers", request));
        var invoice = await CreatePosted(x.Admin, Invoice(x, customer.Id));
        var note = await Read<CreditNoteDto>(await x.Admin.PostAsJsonAsync("/api/v1/credit-notes",
            new CreditNoteRequest(invoice.Id, Day, "Returned", [new CreditNoteLineRequest(1, 1, null)], null)));
        var receipt = await Read<ReceiptDto>(await x.Admin.PostAsJsonAsync("/api/v1/receipts", new ReceiptRequest(Day, x.CompanyId, null, customer.Id, null,
            PaymentMode.Bank, "UTR1", null, null, 100, null, null)));

        // The customer moves and changes contact: old invoices keep the billed name and address, with the new contact.
        await Read<CustomerDto>(await x.Admin.PutAsJsonAsync($"/api/v1/customers/{customer.Id}", request with
        {
            LegalName = "Renamed Ltd", BillingAddress = billing with { Line1 = "1 New Road" }, ContactName = "Ravi", RowVersion = customer.RowVersion,
        }));

        // Someone who may only see sales can still print, although the customer master is closed to them.
        var viewer = await factory.CreateUserClientAsync(x.Admin, [Permissions.Sales.View], false, [x.CompanyId]);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/v1/customers/{customer.Id}")).StatusCode);
        var printed = (await viewer.GetFromJsonAsync<InvoiceDto>($"/api/v1/invoices/{invoice.Id}"))!.Customer!;
        Assert.Equal(("Print Buyer Ltd", billing, delivery, "Ravi", "AAAAA0000A"), (printed.Name, printed.Address, printed.ShippingAddress, printed.ContactName, printed.Pan));

        var credit = (await viewer.GetFromJsonAsync<CreditNoteDto>($"/api/v1/credit-notes/{note.Id}"))!;
        Assert.Equal((printed.Name, printed.Address, "Karnataka"), (credit.Customer!.Name, credit.Customer.Address, credit.PlaceOfSupply));
        Assert.Equal("PCS", Assert.Single(credit.Lines).UomCode);
        Assert.Equal("Renamed Ltd", (await viewer.GetFromJsonAsync<ReceiptDto>($"/api/v1/receipts/{receipt.Id}"))!.Customer!.Name);
    }

    [Fact]
    public async Task Credit_notes_reverse_gst_at_invoice_rates_and_reduce_outstanding()
    {
        var x = await ArrangeAsync();
        var invoice = await CreatePosted(x.Admin, Invoice(x, x.LocalCustomer)); // taxable 1800, CGST/SGST 9% each, TDS 2%, net 2088

        // Draft invoices cannot be credited.
        var draft = await Read<InvoiceDto>(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.LocalCustomer)));
        await Problem(await x.Admin.PostAsJsonAsync("/api/v1/credit-notes",
            new CreditNoteRequest(draft.Id, Day, "Returned", [new CreditNoteLineRequest(1, 1, null)], null)), HttpStatusCode.BadRequest);

        var note = await Read<CreditNoteDto>(await x.Admin.PostAsJsonAsync("/api/v1/credit-notes",
            new CreditNoteRequest(invoice.Id, Day.AddDays(2), "One unit returned damaged", [new CreditNoteLineRequest(1, 1, null)], null)));
        Assert.Equal(CreditNoteStatus.Draft, note.Status);
        Assert.Null(note.CreditNoteNo);
        Assert.Equal(900m, note.TaxableTotal);
        Assert.Equal(["CGST9", "SGST9"], note.TaxLines.Where(t => t.Kind == TaxLineKind.Addition).Select(t => t.Code).Order());
        Assert.Equal(162m, note.AdditionTotal);
        Assert.Equal(18m, note.DeductionTotal);
        Assert.Equal(1044m, note.NetTotal);

        // A second draft cannot credit more than is left on the line.
        Assert.Contains("amount", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/credit-notes",
            new CreditNoteRequest(invoice.Id, Day.AddDays(2), "Price fix", [new CreditNoteLineRequest(1, null, 901)], null)), HttpStatusCode.BadRequest));

        var posted = await Read<CreditNoteDto>(await x.Admin.PostAsJsonAsync($"/api/v1/credit-notes/{note.Id}/post", new ActionRequest(null, null)));
        Assert.Equal(CreditNoteStatus.Posted, posted.Status);
        Assert.StartsWith("CN/2026-27/", posted.CreditNoteNo);

        var after = await x.Admin.GetFromJsonAsync<InvoiceDto>($"/api/v1/invoices/{invoice.Id}");
        Assert.Equal(1044m, after!.CreditedAmount);
        Assert.Equal(1044m, after.Outstanding);
        Assert.Equal(InvoiceStatus.PartiallyPaid, after.Status);
        Assert.Equal(posted.CreditNoteNo, Assert.Single(after.CreditNotes!).CreditNoteNo);

        // The invoice cannot be cancelled while a posted credit note stands against it.
        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/invoices/{invoice.Id}/cancel", new ActionRequest("Wrong customer", null)), HttpStatusCode.UnprocessableEntity);

        var cancelled = await Read<CreditNoteDto>(await x.Admin.PostAsJsonAsync($"/api/v1/credit-notes/{note.Id}/cancel", new ActionRequest("Raised in error", null)));
        Assert.Equal(CreditNoteStatus.Cancelled, cancelled.Status);
        var restored = await x.Admin.GetFromJsonAsync<InvoiceDto>($"/api/v1/invoices/{invoice.Id}");
        Assert.Equal(2088m, restored!.Outstanding);
        Assert.Equal(InvoiceStatus.Posted, restored.Status);

        // A clerk without approve rights can draft but not post.
        var clerk = await factory.CreateUserClientAsync(x.Admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage]);
        var clerkNote = await Read<CreditNoteDto>(await clerk.PostAsJsonAsync("/api/v1/credit-notes",
            new CreditNoteRequest(invoice.Id, Day.AddDays(3), "Rate correction", [new CreditNoteLineRequest(1, null, 100)], null)));
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"/api/v1/credit-notes/{clerkNote.Id}/post", new ActionRequest(null, null))).StatusCode);
    }

    [Fact]
    public async Task Invoices_are_validated()
    {
        var x = await ArrangeAsync(requiresPo: true);
        Assert.Contains("customerOrderId", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.LocalCustomer)), HttpStatusCode.BadRequest));
        Assert.Contains("quantity", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.OtherStateCustomer, qty: 0)), HttpStatusCode.BadRequest));
        var noLines = Invoice(x, x.OtherStateCustomer) with { Lines = [] };
        Assert.Contains("lines", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/invoices", noLines), HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Approval_levels_route_by_amount_and_block_self_approval()
    {
        var x = await ArrangeAsync();
        var (clerk, _) = await factory.CreateUserWithRoleAsync(x.Admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage]);
        var (manager, managerRole) = await factory.CreateUserWithRoleAsync(x.Admin, [Permissions.Sales.View, Permissions.Sales.InvoicesApprove]);
        var (director, directorRole) = await factory.CreateUserWithRoleAsync(x.Admin, [Permissions.Sales.View, Permissions.Sales.InvoicesApprove]);
        var levels = new List<ApprovalLevelModel> { new(1, "Sales manager", 0, managerRole, null), new(2, "Director", 100_000, directorRole, null) };
        Assert.Equal(HttpStatusCode.NoContent, (await x.Admin.PutAsJsonAsync("/api/v1/approval-levels/Invoice", levels)).StatusCode);
        try
        {
            // Small invoice: one level.
            var small = await Read<InvoiceDto>(await clerk.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.OtherStateCustomer)));
            Assert.Equal(1, (await Act(clerk, small.Id, "submit")).PendingApprovalLevel);
            Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"/api/v1/invoices/{small.Id}/approve", new ActionRequest(null, null))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await director.PostAsJsonAsync($"/api/v1/invoices/{small.Id}/approve", new ActionRequest(null, null))).StatusCode);
            var inbox = await manager.GetFromJsonAsync<List<ApprovalTaskDto>>("/api/v1/approvals/inbox");
            Assert.Contains(inbox!, t => t.DocumentId == small.Id && t.Kind == ApprovalKind.Invoice);
            Assert.Equal(InvoiceStatus.Approved, (await Act(manager, small.Id, "approve")).Status);

            // Large invoice: manager then director; returning sends it back to draft.
            var large = await Read<InvoiceDto>(await clerk.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.OtherStateCustomer, qty: 100, rate: 2000, discount: 0)));
            await Act(clerk, large.Id, "submit");
            var afterManager = await Act(manager, large.Id, "approve");
            Assert.Equal(InvoiceStatus.Submitted, afterManager.Status);
            Assert.Equal(2, afterManager.PendingApprovalLevel);
            await Problem(await director.PostAsJsonAsync($"/api/v1/invoices/{large.Id}/return", new ActionRequest(null, null)), HttpStatusCode.UnprocessableEntity);
            Assert.Equal(InvoiceStatus.Draft, (await Act(director, large.Id, "return", "Wrong rate")).Status);
            await Act(clerk, large.Id, "submit");
            await Act(manager, large.Id, "approve");
            Assert.Equal(InvoiceStatus.Approved, (await Act(director, large.Id, "approve")).Status);

            var history = await x.Admin.GetFromJsonAsync<List<ApprovalHistoryDto>>($"/api/v1/approvals/history/Invoice/{large.Id}");
            Assert.Equal([ApprovalStepAction.Submitted, ApprovalStepAction.Approved, ApprovalStepAction.Returned, ApprovalStepAction.Submitted,
                ApprovalStepAction.Approved, ApprovalStepAction.Approved], history!.Select(h => h.Action));
        }
        finally
        {
            await x.Admin.PutAsJsonAsync("/api/v1/approval-levels/Invoice", new List<ApprovalLevelModel>());
        }
    }

    [Fact]
    public async Task Purchase_order_value_and_validity_limit_billing()
    {
        var x = await ArrangeAsync();
        var order = await Read<CustomerOrderDto>(await x.Admin.PostAsJsonAsync("/api/v1/customer-orders", new CustomerOrderRequest(
            CustomerOrderType.PurchaseOrder, "ACME/PO/77", Day, x.CompanyId, x.OtherStateCustomer, null, new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31),
            10_000, true, null, [new SalesLineRequest(x.MaterialId, null, "Patch cords", null, 10, 1000)], null)));
        Assert.Equal(CustomerOrderStatus.Draft, order.Status);
        Assert.Contains("customerOrderId", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.OtherStateCustomer, orderId: order.Id)), HttpStatusCode.BadRequest));

        order = await Read<CustomerOrderDto>(await x.Admin.PostAsJsonAsync($"/api/v1/customer-orders/{order.Id}/activate", new ActionRequest(null, null)));
        Assert.StartsWith("PO/2026-27/", order.OrderNo);

        await CreatePosted(x.Admin, Invoice(x, x.OtherStateCustomer, qty: 8, rate: 1000, discount: 0, orderId: order.Id));
        order = (await x.Admin.GetFromJsonAsync<CustomerOrderDto>($"/api/v1/customer-orders/{order.Id}"))!;
        Assert.Equal(8000m, order.BilledAmount);
        Assert.Equal(2000m, order.RemainingValue);

        var biller = await factory.CreateUserClientAsync(x.Admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesApprove]);
        var over = await Read<InvoiceDto>(await biller.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.OtherStateCustomer, qty: 3, rate: 1000, discount: 0, orderId: order.Id)));
        Assert.Contains("left on", await Problem(await biller.PostAsJsonAsync($"/api/v1/invoices/{over.Id}/submit", new ActionRequest(null, null)), HttpStatusCode.UnprocessableEntity));

        var overBiller = await factory.CreateUserClientAsync(x.Admin, [Permissions.Sales.View, Permissions.Sales.InvoicesManage, Permissions.Sales.InvoicesApprove, Permissions.Sales.OverBill]);
        await Act(overBiller, over.Id, "submit");
        await Act(x.Admin, over.Id, "approve");
        Assert.Equal(InvoiceStatus.Posted, (await Act(overBiller, over.Id, "post")).Status);

        var expired = Invoice(x, x.OtherStateCustomer, qty: 1, orderId: order.Id) with { InvoiceDate = new DateOnly(2027, 4, 2) };
        await CreateCompanyFyAsync(x.Admin, x.CompanyId, 2027);
        var late = await Read<InvoiceDto>(await x.Admin.PostAsJsonAsync("/api/v1/invoices", expired));
        Assert.Contains("expired", await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/invoices/{late.Id}/submit", new ActionRequest(null, null)), HttpStatusCode.UnprocessableEntity));

        // Cancelling a posted invoice gives its value back to the order.
        var first = (await x.Admin.GetFromJsonAsync<PagedResult<InvoiceSummaryDto>>($"/api/v1/invoices?customerOrderId={order.Id}&status=Posted"))!.Items;
        await Act(x.Admin, first.Single(i => i.TaxableTotal == 8000m).Id, "cancel", "Raised in error");
        order = (await x.Admin.GetFromJsonAsync<CustomerOrderDto>($"/api/v1/customer-orders/{order.Id}"))!;
        Assert.Equal(3000m, order.BilledAmount);
    }

    [Fact]
    public async Task Receipts_allocate_partially_and_cancelling_restores_outstanding()
    {
        var x = await ArrangeAsync();
        var invoice = await CreatePosted(x.Admin, Invoice(x, x.OtherStateCustomer)); // net 2,124
        var other = await CreatePosted(x.Admin, Invoice(x, x.OtherStateCustomer, qty: 1, discount: 0)); // net 1,180

        var first = await Read<ReceiptDto>(await x.Admin.PostAsJsonAsync("/api/v1/receipts", new ReceiptRequest(Day, x.CompanyId, null, x.OtherStateCustomer, null,
            PaymentMode.Bank, "UTR123", null, null, 1000, null, [new AllocationRequest(invoice.Id, 1000)])));
        Assert.StartsWith("REC/2026-27/", first.ReceiptNo);
        Assert.Equal(0m, first.Unallocated);
        var afterFirst = (await x.Admin.GetFromJsonAsync<InvoiceDto>($"/api/v1/invoices/{invoice.Id}"))!;
        Assert.Equal(InvoiceStatus.PartiallyPaid, afterFirst.Status);
        Assert.Equal(1124m, afterFirst.Outstanding);

        // Advance (unallocated), then over-allocation is refused, then a valid split.
        var advance = await Read<ReceiptDto>(await x.Admin.PostAsJsonAsync("/api/v1/receipts", new ReceiptRequest(Day, x.CompanyId, null, x.OtherStateCustomer, null,
            PaymentMode.Cheque, "000451", Day, "HDFC", 3000, null, null)));
        Assert.Equal(3000m, advance.Unallocated);
        var tooMuch = await x.Admin.PostAsJsonAsync($"/api/v1/receipts/{advance.Id}/allocate", new AllocateRequest([new AllocationRequest(invoice.Id, 1500)], null));
        Assert.Contains("outstanding", await Problem(tooMuch, HttpStatusCode.UnprocessableEntity));
        var split = await Read<ReceiptDto>(await x.Admin.PostAsJsonAsync($"/api/v1/receipts/{advance.Id}/allocate",
            new AllocateRequest([new AllocationRequest(invoice.Id, 1124), new AllocationRequest(other.Id, 1180)], null)));
        Assert.Equal(696m, split.Unallocated);
        Assert.Equal(InvoiceStatus.Paid, (await x.Admin.GetFromJsonAsync<InvoiceDto>($"/api/v1/invoices/{invoice.Id}"))!.Status);

        var ageing = await x.Admin.GetFromJsonAsync<List<AgeingDto>>($"/api/v1/receivables/ageing?companyId={x.CompanyId}");
        var row = Assert.Single(ageing!);
        Assert.Equal(0m, row.Total);
        Assert.Equal(696m, row.Unallocated);

        // Posted invoices with receipts cannot be cancelled until the receipt is reversed.
        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/invoices/{other.Id}/cancel", new ActionRequest("Duplicate", null)), HttpStatusCode.UnprocessableEntity);
        var cancelled = await Read<ReceiptDto>(await x.Admin.PostAsJsonAsync($"/api/v1/receipts/{advance.Id}/cancel", new ActionRequest("Cheque bounced", null)));
        Assert.Equal(ReceiptStatus.Cancelled, cancelled.Status);
        Assert.All(cancelled.Allocations, a => Assert.True(a.IsReversed));
        var restored = (await x.Admin.GetFromJsonAsync<InvoiceDto>($"/api/v1/invoices/{invoice.Id}"))!;
        Assert.Equal(InvoiceStatus.PartiallyPaid, restored.Status);
        Assert.Equal(1124m, restored.Outstanding);
        Assert.Equal(2, restored.Allocations.Count);
        Assert.Equal(InvoiceStatus.Cancelled, (await Act(x.Admin, other.Id, "cancel", "Duplicate")).Status);
    }

    [Fact]
    public async Task Posted_invoices_keep_their_tax_rates_and_changed_rates_block_posting()
    {
        var x = await ArrangeAsync();
        var s = x.Suffix;
        var tax = await Read<TaxAdditionDto>(await x.Admin.PostAsJsonAsync("/api/v1/tax-additions",
            new TaxAdditionRequest($"VAT{s}", "VAT", 5, new DateOnly(2026, 1, 1), null, null, null, false, null, null)));
        var category = await Read<TaxCategoryDto>(await x.Admin.PostAsJsonAsync("/api/v1/tax-categories",
            new TaxCategoryRequest($"VC{s}", "VAT 5", [new TaxComponentModel(tax.Id, SupplyType.Any)], null, null)));

        var posted = await CreatePosted(x.Admin, Invoice(x, x.OtherStateCustomer, qty: 1, rate: 100, discount: 0, taxCategory: category.Id));
        var approved = await Read<InvoiceDto>(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, x.OtherStateCustomer, qty: 1, rate: 100, discount: 0, taxCategory: category.Id)));
        await Act(x.Admin, approved.Id, "submit");
        await Act(x.Admin, approved.Id, "approve");

        await Read<TaxAdditionDto>(await x.Admin.PutAsJsonAsync($"/api/v1/tax-additions/{tax.Id}",
            new TaxAdditionRequest($"VAT{s}", "VAT", 7, new DateOnly(2026, 1, 1), null, null, null, false, null, tax.RowVersion)));

        var reread = (await x.Admin.GetFromJsonAsync<InvoiceDto>($"/api/v1/invoices/{posted.Id}"))!;
        Assert.Equal(5m, Assert.Single(reread.TaxLines).Rate);
        Assert.Equal(105m, reread.NetTotal);
        Assert.Contains("Tax rates changed", await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/invoices/{approved.Id}/post", new ActionRequest(null, null)), HttpStatusCode.UnprocessableEntity));
    }

    private static async Task CreateCompanyFyAsync(HttpClient admin, Guid companyId, int startYear)
    {
        var response = await admin.PostAsJsonAsync($"/api/v1/companies/{companyId}/financial-years",
            new Platform.Modules.Core.Endpoints.FinancialYearRequest($"{startYear}-{(startYear + 1) % 100:00}", new DateOnly(startYear, 4, 1), new DateOnly(startYear + 1, 3, 31)));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }
}

[Collection(ApiCollection.Name)]
public sealed class AttachmentTests(PlatformFactory factory)
{
    [Fact]
    public async Task Files_can_be_attached_downloaded_and_removed_with_permission_checks()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var recordId = Guid.NewGuid();
        using var pdf = new MultipartFormDataContent
        {
            { new StringContent("Invoice"), "entityType" },
            { new StringContent(recordId.ToString()), "entityId" },
            { new ByteArrayContent("%PDF-1.4 test"u8.ToArray()), "file", "signed-po.pdf" },
        };
        var created = await Read<Platform.Modules.Core.Attachments.AttachmentDto>(await admin.PostAsync("/api/v1/attachments", pdf));
        Assert.Equal("application/pdf", created.ContentType);

        var list = await admin.GetFromJsonAsync<List<Platform.Modules.Core.Attachments.AttachmentDto>>($"/api/v1/attachments?entityType=Invoice&entityId={recordId}");
        Assert.Single(list!);
        Assert.Equal("%PDF-1.4 test", await admin.GetStringAsync($"/api/v1/attachments/{created.Id}/content"));

        using var exe = new MultipartFormDataContent
        {
            { new StringContent("Invoice"), "entityType" },
            { new StringContent(recordId.ToString()), "entityId" },
            { new ByteArrayContent([1, 2, 3]), "file", "tool.exe" },
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/v1/attachments", exe)).StatusCode);

        var storeOnly = await factory.CreateUserClientAsync(admin, [Permissions.Store.View]);
        Assert.Equal(HttpStatusCode.Forbidden, (await storeOnly.GetAsync($"/api/v1/attachments/{created.Id}/content")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/attachments/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/attachments/{created.Id}/content")).StatusCode);
    }
}
