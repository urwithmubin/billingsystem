using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Core.Endpoints;
using Platform.Modules.Sales.Domain;
using Platform.Modules.Sales.Endpoints;
using Platform.Modules.Sales.Services;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

/// <summary>Quotes, sales orders, delivery challans and e-way bills.</summary>
[Collection(ApiCollection.Name)]
public sealed class SalesDocumentTests(PlatformFactory factory)
{
    private static readonly DateOnly Day = DateOnly.FromDateTime(DateTime.UtcNow);

    private sealed record Setup(HttpClient Admin, string Suffix, Guid Company, Guid Customer, string CustomerCode, Guid Material, string MaterialCode, Guid Pcs, Guid Box, Guid Gst18);

    private async Task<Setup> ArrangeAsync()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await Read<CompanyDto>(await admin.PostAsJsonAsync("/api/v1/companies", new CompanyRequest($"D{s}", $"Seller {s} Pvt Ltd", null, "29AAACS1234A1Z5", null, Inr,
            null, null, new AddressDto("4 Peenya", null, "Bengaluru", "Karnataka", "560058", "IN"), null, null, null, null, null)));
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"B{s}", $"Buyer {s} Ltd", null, null, "27AABCB5678B1Z2", null,
            new AddressModel("9 FC Road", null, "Pune", "Maharashtra", "411004", "IN"), new AddressModel("Gate 2, Chakan", null, "Pune", "Maharashtra", "410501", "IN"),
            null, "buyer@example.test", null, 30, null, null, null, null, null)));
        var (material, pcs, box) = await CreateMaterialAsync(admin, s);
        return new Setup(admin, s, company.Id, customer.Id, $"B{s}", material.Id, $"M{s}", pcs, box, await IdOf(admin, "/api/v1/tax-categories", "GST18"));
    }

    private static SalesLineRequest Line(Setup x, decimal qty = 10, decimal rate = 1000, decimal? discount = null, Guid? uom = null) =>
        new(x.Material, null, null, uom, qty, rate, discount, x.Gst18);

    private static QuoteRequest Quote(Setup x, params SalesLineRequest[] lines) => new(Day, Day.AddDays(15), "RFQ 1", null, x.Company, null, x.Customer, null, null, null,
        "Thank you", null, null, lines.Length > 0 ? [.. lines] : [Line(x)], null);

    private static CustomerOrderRequest Order(Setup x, Guid? quoteId = null, params SalesLineRequest[] lines) => new(CustomerOrderType.SalesOrder, null, Day, x.Company, x.Customer,
        null, null, null, 0, null, null, lines.Length > 0 ? [.. lines] : [Line(x)], null, QuoteId: quoteId);

    private static ChallanRequest Challan(Setup x, Guid? orderId, params SalesLineRequest[] lines) => new(Day, ChallanType.Supply, null, orderId, x.Company, null, x.Customer, null, null,
        null, TransportMode.Road, "Fast Movers", "ka 01-ab 1234", null, null, null, [.. lines], null);

    private static InvoiceRequest Invoice(Setup x, Guid? quoteId = null, List<Guid>? challans = null, Guid? orderId = null, decimal qty = 10, decimal rate = 1000) =>
        new(Day, null, x.Company, null, x.Customer, orderId, null, null, [], null, null,
            [new InvoiceLineRequest(InvoiceItemKind.Material, x.Material, null, null, null, null, qty, rate, null, x.Gst18)], null, quoteId, challans);

    private static async Task<T> Post<T>(HttpClient c, string path, object body) => await Read<T>(await c.PostAsJsonAsync($"/api/v1/{path}", body));

    private static async Task<InvoiceDto> PostInvoiceAsync(HttpClient c, InvoiceRequest r)
    {
        var i = await Post<InvoiceDto>(c, "invoices", r);
        i = await Post<InvoiceDto>(c, $"invoices/{i.Id}/submit", new ActionRequest(null, null));
        if (i.Status == InvoiceStatus.Submitted) i = await Post<InvoiceDto>(c, $"invoices/{i.Id}/approve", new ActionRequest(null, null));
        return await Post<InvoiceDto>(c, $"invoices/{i.Id}/post", new ActionRequest(null, null));
    }

    [Fact]
    public async Task Quote_is_priced_like_an_invoice_and_becomes_an_order_once()
    {
        var x = await ArrangeAsync();
        var quote = await Post<QuoteDto>(x.Admin, "quotes", Quote(x, Line(x, 10, 1000, 10)));
        Assert.StartsWith("QT/", quote.QuoteNo);
        Assert.Equal(QuoteStatus.Draft, quote.Status);
        Assert.Equal((9000m, 1000m, 1620m, 10620m), (quote.TaxableTotal, quote.DiscountTotal, quote.AdditionTotal, quote.GrossTotal));
        Assert.Equal("IGST18", Assert.Single(quote.TaxLines).Code);
        Assert.Equal("410501", quote.ShippingAddress!.PostalCode);

        Assert.Contains("sent or accepted", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/customer-orders", Order(x, quote.Id)), HttpStatusCode.UnprocessableEntity));
        await Post<QuoteDto>(x.Admin, $"quotes/{quote.Id}/sent", new ActionRequest(null, null));
        quote = await Post<QuoteDto>(x.Admin, $"quotes/{quote.Id}/accept", new ActionRequest(null, null));
        await Problem(await x.Admin.PutAsJsonAsync($"/api/v1/quotes/{quote.Id}", Quote(x)), HttpStatusCode.BadRequest);

        var order = await Post<CustomerOrderDto>(x.Admin, "customer-orders", Order(x, quote.Id, Line(x, 10, 1000, 10)));
        Assert.Equal(9000m, order.ApprovedValue);
        Assert.Equal(quote.QuoteNo, order.Quote!.Number);
        Assert.Equal(QuoteStatus.Ordered, (await x.Admin.GetFromJsonAsync<QuoteDto>($"/api/v1/quotes/{quote.Id}"))!.Status);
        Assert.Contains("already been used", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, quote.Id)), HttpStatusCode.UnprocessableEntity));

        // Cancelling the order frees the quote; an invoice can then use it, and deleting that draft frees it again.
        await Post<CustomerOrderDto>(x.Admin, $"customer-orders/{order.Id}/cancel", new ActionRequest("Changed mind", null));
        var invoice = await Post<InvoiceDto>(x.Admin, "invoices", Invoice(x, quote.Id));
        Assert.Equal(quote.QuoteNo, invoice.Quote!.Number);
        Assert.Equal(QuoteStatus.Invoiced, (await x.Admin.GetFromJsonAsync<QuoteDto>($"/api/v1/quotes/{quote.Id}"))!.Status);
        Assert.Equal(HttpStatusCode.NoContent, (await x.Admin.DeleteAsync($"/api/v1/invoices/{invoice.Id}")).StatusCode);
        Assert.Equal(QuoteStatus.Accepted, (await x.Admin.GetFromJsonAsync<QuoteDto>($"/api/v1/quotes/{quote.Id}"))!.Status);
    }

    [Fact]
    public async Task Quote_list_filters_sorts_exports_and_reports_expired()
    {
        var x = await ArrangeAsync();
        var small = await Post<QuoteDto>(x.Admin, "quotes", Quote(x, Line(x, 1, 100)));
        var old = await Post<QuoteDto>(x.Admin, "quotes", Quote(x, Line(x, 5, 1000)) with { QuoteDate = Day.AddDays(-40), ValidUntil = Day.AddDays(-10) });
        await Post<QuoteDto>(x.Admin, $"quotes/{old.Id}/sent", new ActionRequest(null, null));

        async Task<List<QuoteSummaryDto>> List(string query) =>
            [.. (await x.Admin.GetFromJsonAsync<PagedResult<QuoteSummaryDto>>($"/api/v1/quotes?customerId={x.Customer}&{query}"))!.Items];
        Assert.Equal([small.Id, old.Id], (await List("")).Select(q => q.Id));
        Assert.Equal([old.Id, small.Id], (await List("sort=amount&desc=true")).Select(q => q.Id));
        Assert.Equal(QuoteStatus.Expired, Assert.Single(await List("status=7")).Status);
        Assert.Empty(await List("status=2"));
        Assert.Equal(small.Id, Assert.Single(await List($"ids={small.Id}")).Id);

        var csv = await x.Admin.GetStringAsync($"/api/v1/quotes?customerId={x.Customer}&format=csv");
        Assert.Contains(small.QuoteNo, csv);
        Assert.Contains("Expired", csv);
        Assert.Equal(HttpStatusCode.OK, (await x.Admin.GetAsync($"/api/v1/quotes?customerId={x.Customer}&format=xlsx")).StatusCode);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await x.Admin.DeleteAsync($"/api/v1/quotes/{old.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await x.Admin.DeleteAsync($"/api/v1/quotes/{small.Id}")).StatusCode);
    }

    [Fact]
    public async Task Custom_fields_are_checked_and_kept_while_in_use()
    {
        // Settings belong to the tenant, so this test has its own.
        var code = $"Q{Unique()}";
        await factory.CreateTenantAsync(code, "a@q.test");
        var admin = await factory.CreateSignedInClientAsync(code, "a@q.test");
        var x = await ArrangeInAsync(admin);

        var settings = await Read<QuoteSettingsDto>(await admin.PutAsJsonAsync("/api/v1/quotes/settings/custom-fields", new List<CustomFieldModel>
        {
            new(null, "Site", CustomFieldType.Text, null, true, true, true, true),
            new(null, "Priority", CustomFieldType.Choice, ["High", "Low"], false, false, false, true),
        }));
        var (site, priority) = (settings.CustomFields[0].Id.ToString()!, settings.CustomFields[1].Id.ToString()!);
        Assert.Contains("Site is required", await Problem(await admin.PostAsJsonAsync("/api/v1/quotes", Quote(x)), HttpStatusCode.BadRequest));
        Assert.Contains("must be one of", await Problem(await admin.PostAsJsonAsync("/api/v1/quotes",
            Quote(x) with { CustomFields = new() { [site] = "Hosur", [priority] = "Medium" } }), HttpStatusCode.BadRequest));
        var quote = await Post<QuoteDto>(admin, "quotes", Quote(x) with { CustomFields = new() { [site] = "Hosur", [priority] = "High" } });
        Assert.Equal("Hosur", quote.CustomFields[site]);

        Assert.Contains("Switch it off", await Problem(await admin.PutAsJsonAsync("/api/v1/quotes/settings/custom-fields",
            new List<CustomFieldModel> { settings.CustomFields[1] }), HttpStatusCode.BadRequest));
        await Read<QuoteSettingsDto>(await admin.PutAsJsonAsync("/api/v1/quotes/settings/custom-fields",
            new List<CustomFieldModel> { settings.CustomFields[0] with { IsActive = false }, settings.CustomFields[1] }));
        quote = await Read<QuoteDto>(await admin.PutAsJsonAsync($"/api/v1/quotes/{quote.Id}", Quote(x)));
        Assert.Equal("Hosur", quote.CustomFields[site]);
        Assert.False(quote.CustomFields.ContainsKey(priority));

        var preferences = await Read<QuoteSettingsDto>(await admin.PutAsJsonAsync("/api/v1/quotes/settings/preferences", new QuotePreferencesDto(10, "50% advance", null)));
        Assert.Equal((10, "50% advance"), (preferences.Preferences.ValidityDays, preferences.Preferences.Terms));

        // Another tenant sees none of it.
        var other = await (await factory.CreateSignedInClientAsync()).GetFromJsonAsync<QuoteSettingsDto>("/api/v1/quotes/settings");
        Assert.DoesNotContain(other!.CustomFields, f => f.Label == "Site");
        Assert.Equal(HttpStatusCode.NotFound, (await (await factory.CreateSignedInClientAsync()).GetAsync($"/api/v1/quotes/{quote.Id}")).StatusCode);
    }

    private static async Task<Setup> ArrangeInAsync(HttpClient admin)
    {
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"D{s}");
        var customer = await Read<CustomerDto>(await admin.PostAsJsonAsync("/api/v1/customers", new CustomerRequest($"B{s}", "Buyer Ltd", null, null, null, null,
            new AddressModel(null, null, "Pune", "Maharashtra", null, "IN"), null, null, null, null, 30, null, null, null, null, null)));
        var (material, pcs, box) = await CreateMaterialAsync(admin, s);
        return new Setup(admin, s, company.Id, customer.Id, $"B{s}", material.Id, $"M{s}", pcs, box, await IdOf(admin, "/api/v1/tax-categories", "GST18"));
    }

    [Fact]
    public async Task Import_groups_rows_into_quotes_checks_first_and_skips_known_numbers()
    {
        var x = await ArrangeAsync();
        const string header = "Quote number,Quote date,Status,Customer code,Company code,Item code,Quantity,Rate,Discount %,Tax category\n";
        async Task<ImportResult> Upload(string rows, bool dryRun)
        {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(Encoding.UTF8.GetBytes(header + rows));
            file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            form.Add(file, "file", "quotes.csv");
            return await Read<ImportResult>(await x.Admin.PostAsync($"/api/v1/quotes/import?dryRun={dryRun}", form));
        }

        string Row(string number, string item, string qty) => $"{number},2026-10-29,Sent,{x.CustomerCode},D{x.Suffix},{item},{qty},100,,GST18\n";
        var bad = await Upload(Row($"Z-{x.Suffix}", x.MaterialCode, "1") + Row($"Z-{x.Suffix}", "NOPE", "0"), false);
        Assert.False(bad.Applied);
        Assert.Contains(bad.Errors, e => e is { Line: 3, Field: "Item code" });

        var good = Row($"Z-{x.Suffix}", x.MaterialCode, "2") + Row($"Z-{x.Suffix}", x.MaterialCode, "3") + Row("", x.MaterialCode, "4");
        var check = await Upload(good, true);
        Assert.Equal((2, 0, false), (check.Created, check.Errors.Count, check.Applied));
        Assert.Empty((await x.Admin.GetFromJsonAsync<PagedResult<QuoteSummaryDto>>($"/api/v1/quotes?customerId={x.Customer}"))!.Items);

        Assert.True((await Upload(good, false)).Applied);
        var saved = (await x.Admin.GetFromJsonAsync<PagedResult<QuoteSummaryDto>>($"/api/v1/quotes?customerId={x.Customer}&sort=amount"))!.Items;
        Assert.Equal([472m, 590m], saved.Select(q => q.GrossTotal));
        Assert.StartsWith("QT/", saved[0].QuoteNo);
        Assert.Equal($"Z-{x.Suffix}", saved[1].QuoteNo);

        Assert.Equal((1, 1), (await Upload(good, true)) is var again ? (again.Created, again.Skipped) : default);
        var zero = await Upload(Row("", x.MaterialCode, "0"), true);
        Assert.Contains(zero.Errors, e => e is { Line: 2, Field: "Quantity" });
    }

    [Fact]
    public async Task Order_is_delivered_by_challans_up_to_its_quantity_and_billed_from_them()
    {
        var x = await ArrangeAsync();
        var order = await Post<CustomerOrderDto>(x.Admin, "customer-orders", Order(x, null, Line(x, 3, 10_000, null, x.Box)));
        order = await Post<CustomerOrderDto>(x.Admin, $"customer-orders/{order.Id}/activate", new ActionRequest(null, null));
        Assert.StartsWith("SO/", order.OrderNo);

        // 3 boxes of 10: 12 pieces, then 20 are too many.
        var first = await Post<ChallanDto>(x.Admin, "delivery-challans", Challan(x, order.Id, Line(x, 12, 1000)));
        Assert.Null(first.ChallanNo);
        first = await Post<ChallanDto>(x.Admin, $"delivery-challans/{first.Id}/issue", new ChallanActionRequest(null, null, null));
        Assert.StartsWith("DC/", first.ChallanNo);
        var second = await Post<ChallanDto>(x.Admin, "delivery-challans", Challan(x, order.Id, Line(x, 20, 1000)));
        Assert.Contains("only 18 left", await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/delivery-challans/{second.Id}/issue", new ChallanActionRequest(null, null, null)),
            HttpStatusCode.UnprocessableEntity));
        order = (await x.Admin.GetFromJsonAsync<CustomerOrderDto>($"/api/v1/customer-orders/{order.Id}"))!;
        Assert.Equal(1.2m, order.Lines[0].DeliveredQuantity);
        await Problem(await x.Admin.PutAsJsonAsync($"/api/v1/customer-orders/{order.Id}", Order(x, null, Line(x, 1, 10_000, null, x.Box))), HttpStatusCode.BadRequest);
        Assert.Contains("Delivery challans exist", await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/customer-orders/{order.Id}/cancel", new ActionRequest("x", null)),
            HttpStatusCode.UnprocessableEntity));

        await Post<ChallanDto>(x.Admin, $"delivery-challans/{first.Id}/deliver", new ChallanActionRequest(null, null, null));
        var invoice = await Post<InvoiceDto>(x.Admin, "invoices", Invoice(x, null, [first.Id], order.Id, 12));
        Assert.Equal(first.ChallanNo, Assert.Single(invoice.Challans!).Number);
        first = (await x.Admin.GetFromJsonAsync<ChallanDto>($"/api/v1/delivery-challans/{first.Id}"))!;
        Assert.Equal(ChallanStatus.Invoiced, first.Status);
        Assert.Contains("already been invoiced", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, null, [first.Id])), HttpStatusCode.UnprocessableEntity));
        Assert.Contains("draft challan cannot", (await Problem(await x.Admin.PostAsJsonAsync("/api/v1/invoices", Invoice(x, null, [second.Id])), HttpStatusCode.UnprocessableEntity)).ToLowerInvariant());

        await Post<InvoiceDto>(x.Admin, $"invoices/{invoice.Id}/cancel", new ActionRequest("Wrong", null));
        Assert.Equal(ChallanStatus.Delivered, (await x.Admin.GetFromJsonAsync<ChallanDto>($"/api/v1/delivery-challans/{first.Id}"))!.Status);
        await Post<ChallanDto>(x.Admin, $"delivery-challans/{first.Id}/return", new ChallanActionRequest("Refused at gate", null, null));
        Assert.Equal(0m, (await x.Admin.GetFromJsonAsync<CustomerOrderDto>($"/api/v1/customer-orders/{order.Id}"))!.Lines[0].DeliveredQuantity);
        await Post<ChallanDto>(x.Admin, $"delivery-challans/{second.Id}/issue", new ChallanActionRequest(null, null, null));
    }

    [Fact]
    public async Task Eway_bill_lists_what_is_missing_then_makes_the_portal_file_and_keeps_the_number()
    {
        var x = await ArrangeAsync();
        var challan = await Post<ChallanDto>(x.Admin, "delivery-challans", Challan(x, null, Line(x, 100, 1000)));
        challan = await Post<ChallanDto>(x.Admin, $"delivery-challans/{challan.Id}/issue", new ChallanActionRequest(null, null, null));
        async Task<bool> Due() => (await x.Admin.GetFromJsonAsync<JsonElement>($"/api/v1/eway-bills/sources?due=true&search={x.Suffix}")).GetProperty("total").GetInt32() == 1;
        Assert.True(await Due());

        EwayBillRequest Request(int km) => new(null, challan.Id, null, null, null, null, null, km, null, null, null, false, null, null, null);
        var bill = await Post<EwayBillDto>(x.Admin, "eway-bills", Request(0));
        Assert.Equal("KA01AB1234", bill.VehicleNo);
        Assert.Contains("distance", Assert.Single(bill.Missing));
        Assert.False(await Due());
        Assert.Contains("already has", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/eway-bills", Request(0)), HttpStatusCode.UnprocessableEntity));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await x.Admin.GetAsync($"/api/v1/eway-bills/{bill.Id}/file")).StatusCode);

        bill = await Read<EwayBillDto>(await x.Admin.PutAsJsonAsync($"/api/v1/eway-bills/{bill.Id}", Request(840) with { TransportMode = TransportMode.Road, VehicleNo = "KA01AB1234" }));
        Assert.Empty(bill.Missing);
        var file = await x.Admin.GetFromJsonAsync<JsonElement>($"/api/v1/eway-bills/{bill.Id}/file");
        var row = file.GetProperty("billLists")[0];
        Assert.Equal("CHL", row.GetProperty("docType").GetString());
        Assert.Equal(challan.ChallanNo, row.GetProperty("docNo").GetString());
        Assert.Equal(2, row.GetProperty("transType").GetInt32()); // bill to one address, ship to another
        Assert.Equal((29, 27, 410501), (row.GetProperty("fromStateCode").GetInt32(), row.GetProperty("toStateCode").GetInt32(), row.GetProperty("toPincode").GetInt32()));
        Assert.Equal((100_000m, 18_000m, 118_000m), (row.GetProperty("totalValue").GetDecimal(), row.GetProperty("igstValue").GetDecimal(), row.GetProperty("totInvValue").GetDecimal()));
        Assert.Equal(18m, row.GetProperty("itemList")[0].GetProperty("igstRate").GetDecimal());

        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/eway-bills/{bill.Id}/number", new EwayBillNumberRequest("123", Day, null, null)), HttpStatusCode.BadRequest);
        var number = $"1{Random.Shared.NextInt64(10_000_000_000, 99_999_999_999)}";
        bill = await Post<EwayBillDto>(x.Admin, $"eway-bills/{bill.Id}/number", new EwayBillNumberRequest(number, Day, null, null));
        Assert.Equal((EwayBillStatus.Generated, Day.AddDays(5)), (bill.Status, bill.ValidUntil));
        Assert.Contains("e-way bill", await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/delivery-challans/{challan.Id}/cancel", new ChallanActionRequest("x", null, null)),
            HttpStatusCode.UnprocessableEntity));
        Assert.Contains((await x.Admin.GetFromJsonAsync<PagedResult<EwayBillSummaryDto>>($"/api/v1/eway-bills?search={number}"))!.Items, e => e.CustomerName.Contains(x.Suffix));

        await Post<EwayBillDto>(x.Admin, $"eway-bills/{bill.Id}/cancel", new ActionRequest("Vehicle broke down", null));
        Assert.True(await Due());
        await Post<EwayBillDto>(x.Admin, "eway-bills", Request(840));
    }

    [Fact]
    public async Task Eway_bill_of_an_invoice_counts_services_as_other_value()
    {
        var x = await ArrangeAsync();
        var amc = await IdOf(x.Admin, "/api/v1/services", "AMC");
        var request = Invoice(x, qty: 60) with
        {
            Lines = [.. Invoice(x, qty: 60).Lines!, new InvoiceLineRequest(InvoiceItemKind.Service, null, amc, null, null, null, 1, 1000, null, x.Gst18)],
        };
        var invoice = await PostInvoiceAsync(x.Admin, request);
        var bill = await Post<EwayBillDto>(x.Admin, "eway-bills", new EwayBillRequest(invoice.Id, null, null, null, null, null, TransportMode.Road, 100, null, null, "KA01AB1", false, null, null, null));
        Assert.Empty(bill.Missing);
        var row = (await x.Admin.GetFromJsonAsync<JsonElement>($"/api/v1/eway-bills/{bill.Id}/file")).GetProperty("billLists")[0];
        Assert.Equal((60_000m, 1_180m, 71_980m), (row.GetProperty("totalValue").GetDecimal(), row.GetProperty("OthValue").GetDecimal(), row.GetProperty("totInvValue").GetDecimal()));
        Assert.Equal(1, row.GetProperty("itemList").GetArrayLength());
        Assert.Equal(bill.Id, (await x.Admin.GetFromJsonAsync<InvoiceDto>($"/api/v1/invoices/{invoice.Id}"))!.EwayBill!.Id);
    }

    [Fact]
    public async Task Company_access_and_permissions_apply_to_the_new_documents()
    {
        var x = await ArrangeAsync();
        var quote = await Post<QuoteDto>(x.Admin, "quotes", Quote(x));
        var challan = await Post<ChallanDto>(x.Admin, "delivery-challans", Challan(x, null, Line(x)));
        var elsewhere = await CreateCompanyAsync(x.Admin, $"E{x.Suffix}");
        var viewer = await factory.CreateUserClientAsync(x.Admin, [Permissions.Sales.View], true);
        var outsider = await factory.CreateUserClientAsync(x.Admin, [Permissions.Sales.View, Permissions.Sales.OrdersManage], false, [elsewhere.Id]);

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/v1/quotes/{quote.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/v1/quotes", Quote(x))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/v1/quotes/{quote.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync($"/api/v1/delivery-challans/{challan.Id}/issue", new ChallanActionRequest(null, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await outsider.PostAsJsonAsync("/api/v1/quotes", Quote(x))).StatusCode);
    }

    [Theory]
    [InlineData(1, false, 1)]
    [InlineData(200, false, 1)]
    [InlineData(201, false, 2)]
    [InlineData(1000, false, 5)]
    [InlineData(45, true, 3)]
    public void Eway_bill_validity_follows_the_distance(int km, bool overDimensional, int days) =>
        Assert.Equal(Day.AddDays(days), EwayBillRules.ValidUntil(Day, km, overDimensional));
}
