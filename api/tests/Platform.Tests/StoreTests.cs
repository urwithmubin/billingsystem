using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Store.Domain;
using Platform.Modules.Store.Endpoints;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class StoreTests(PlatformFactory factory)
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    private sealed record Setup(HttpClient Admin, string Suffix, Guid CompanyId, StoreDto Main, StoreDto Site, Guid ProjectId, Guid VendorId, MaterialDto Material, Guid Pcs, Guid Box);

    private async Task<Setup> ArrangeAsync(bool allowNegative = false)
    {
        var admin = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var company = await CreateCompanyAsync(admin, $"C{s}");
        var main = await Read<StoreDto>(await admin.PostAsJsonAsync("/api/v1/stores",
            new StoreRequest($"MAIN{s}", "Main store", company.Id, null, null, allowNegative, [new LocationModel(null, "R1", "Rack 1")], null, null)));
        var site = await Read<StoreDto>(await admin.PostAsJsonAsync("/api/v1/stores",
            new StoreRequest($"SITE{s}", "Site store", company.Id, null, null, false, null, null, null)));
        var project = await Read<ProjectDto>(await admin.PostAsJsonAsync("/api/v1/projects",
            new ProjectRequest($"P{s}", "Office fit-out", company.Id, null, null, null, null, null, null, null, null, null, null)));
        var vendor = await Read<VendorDto>(await admin.PostAsJsonAsync("/api/v1/vendors",
            new VendorRequest($"V{s}", "Cable Traders", null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null)));
        var (material, pcs, box) = await CreateMaterialAsync(admin, s, reorderLevel: 50);
        return new Setup(admin, s, company.Id, main, site, project.Id, vendor.Id, material, pcs, box);
    }

    private static StockDocumentRequest Doc(StockDocumentType type, Setup x, params StockLineRequest[] lines) =>
        new(type, Day, x.Main.Id, type == StockDocumentType.Transfer ? x.Site.Id : null,
            type is StockDocumentType.Issue or StockDocumentType.ReturnFromProject ? x.ProjectId : null,
            type is StockDocumentType.Receipt or StockDocumentType.ReturnToVendor ? x.VendorId : null, null, null, [.. lines], null);

    private static StockLineRequest Line(Setup x, decimal qty, decimal? cost = null, Guid? uom = null) =>
        new(x.Material.Id, uom ?? x.Pcs, qty, cost, null, null, null, null, null);

    private static async Task<StockDocumentDto> CreateAndPost(HttpClient client, StockDocumentRequest request)
    {
        var draft = await Read<StockDocumentDto>(await client.PostAsJsonAsync("/api/v1/stock-documents", request));
        return await Read<StockDocumentDto>(await client.PostAsJsonAsync($"/api/v1/stock-documents/{draft.Id}/post", new DocumentActionRequest(null, null)));
    }

    private static async Task<StockBalanceDto?> Balance(HttpClient client, Setup x, Guid warehouseId) =>
        (await client.GetFromJsonAsync<PagedResult<StockBalanceDto>>($"/api/v1/stock-balances?warehouseId={warehouseId}&materialId={x.Material.Id}&includeZero=true"))!
            .Items.SingleOrDefault(b => b.LocationId == null && b.BatchNo == null);

    [Fact]
    public async Task Receipts_and_issues_keep_moving_average_cost_and_refuse_overissue()
    {
        var x = await ArrangeAsync();

        // 2 boxes at 1,000 a box = 20 pieces at 100.
        var opening = await CreateAndPost(x.Admin, Doc(StockDocumentType.Opening, x, Line(x, 2, 1000, x.Box)));
        Assert.Equal(StockDocumentStatus.Posted, opening.Status);
        Assert.Equal(20m, opening.Lines.Single().BaseQuantity);
        Assert.Equal(100m, opening.Movements.Single().UnitCost);

        var receipt = await CreateAndPost(x.Admin, Doc(StockDocumentType.Receipt, x, Line(x, 10, 130)));
        Assert.StartsWith("GRN/2026-27/", receipt.DocumentNo);
        var afterReceipt = await Balance(x.Admin, x, x.Main.Id);
        Assert.Equal(30m, afterReceipt!.Quantity);
        Assert.Equal(110m, afterReceipt.AverageCost);
        Assert.Equal(3300m, afterReceipt.Value);

        var issue = await CreateAndPost(x.Admin, Doc(StockDocumentType.Issue, x, Line(x, 5)));
        Assert.StartsWith("ISS/2026-27/", issue.DocumentNo);
        var movement = issue.Movements.Single();
        Assert.Equal(-5m, movement.Quantity);
        Assert.Equal(110m, movement.UnitCost);
        Assert.Equal(-550m, movement.Value);
        Assert.Equal(25m, movement.BalanceAfter);
        Assert.Equal(x.ProjectId, movement.ProjectId);
        Assert.Equal(x.Main.Code, issue.Store.Code);
        Assert.NotNull(issue.ProjectName);
        Assert.NotNull(receipt.Vendor);

        var tooMuch = await x.Admin.PostAsJsonAsync("/api/v1/stock-documents", Doc(StockDocumentType.Issue, x, Line(x, 100)));
        var draft = await Read<StockDocumentDto>(tooMuch);
        var refused = await x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{draft.Id}/post", new DocumentActionRequest(null, null));
        Assert.Contains("Not enough stock", await Problem(refused, HttpStatusCode.UnprocessableEntity));
        Assert.Equal(25m, (await Balance(x.Admin, x, x.Main.Id))!.Quantity);
        var stillDraft = await x.Admin.GetFromJsonAsync<StockDocumentDto>($"/api/v1/stock-documents/{draft.Id}");
        Assert.Equal(StockDocumentStatus.Draft, stillDraft!.Status);
        Assert.Null(stillDraft.DocumentNo);

        var consumption = await x.Admin.GetFromJsonAsync<List<ProjectConsumptionDto>>($"/api/v1/reports/project-material-consumption?projectId={x.ProjectId}");
        var row = Assert.Single(consumption!);
        Assert.Equal(5m, row.NetQuantity);
        Assert.Equal(550m, row.NetValue);

        var low = await x.Admin.GetFromJsonAsync<List<LowStockDto>>("/api/v1/stock-balances/low-stock");
        Assert.Equal(25m, low!.Single(l => l.MaterialId == x.Material.Id).Shortfall);
    }

    [Fact]
    public async Task Concurrent_issues_cannot_oversell()
    {
        var x = await ArrangeAsync();
        await CreateAndPost(x.Admin, Doc(StockDocumentType.Receipt, x, Line(x, 10, 10)));
        var drafts = new List<StockDocumentDto>();
        for (var i = 0; i < 4; i++)
        {
            drafts.Add(await Read<StockDocumentDto>(await x.Admin.PostAsJsonAsync("/api/v1/stock-documents", Doc(StockDocumentType.Issue, x, Line(x, 4)))));
        }

        var results = await Task.WhenAll(drafts.Select(d => x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{d.Id}/post", new DocumentActionRequest(null, null))));

        Assert.Equal(2, results.Count(r => r.IsSuccessStatusCode));
        Assert.Equal(2m, (await Balance(x.Admin, x, x.Main.Id))!.Quantity);
    }

    [Fact]
    public async Task Stores_can_allow_negative_stock()
    {
        var x = await ArrangeAsync(allowNegative: true);
        await CreateAndPost(x.Admin, Doc(StockDocumentType.Issue, x, Line(x, 3)));
        Assert.Equal(-3m, (await Balance(x.Admin, x, x.Main.Id))!.Quantity);
    }

    [Fact]
    public async Task Documents_are_validated_by_type()
    {
        var x = await ArrangeAsync();
        var noProject = Doc(StockDocumentType.Issue, x, Line(x, 1)) with { ProjectId = null };
        Assert.Contains("projectId", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/stock-documents", noProject), HttpStatusCode.BadRequest));

        var noCost = Doc(StockDocumentType.Receipt, x, Line(x, 1));
        Assert.Contains("unitCost", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/stock-documents", noCost), HttpStatusCode.BadRequest));

        var ltr = await IdOf(x.Admin, "/api/v1/uoms", "LTR");
        var badUnit = Doc(StockDocumentType.Receipt, x, Line(x, 1, 10, ltr));
        Assert.Contains("uomId", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/stock-documents", badUnit), HttpStatusCode.BadRequest));

        var noLines = Doc(StockDocumentType.Receipt, x);
        Assert.Contains("lines", await Problem(await x.Admin.PostAsJsonAsync("/api/v1/stock-documents", noLines), HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Transfers_move_value_and_cancelling_reverses_the_ledger()
    {
        var x = await ArrangeAsync();
        await CreateAndPost(x.Admin, Doc(StockDocumentType.Receipt, x, Line(x, 10, 50)));
        var transfer = await CreateAndPost(x.Admin, Doc(StockDocumentType.Transfer, x, Line(x, 4)));

        Assert.Equal(6m, (await Balance(x.Admin, x, x.Main.Id))!.Quantity);
        var site = await Balance(x.Admin, x, x.Site.Id);
        Assert.Equal(4m, site!.Quantity);
        Assert.Equal(200m, site.Value);

        // Cancelling the receipt would take Main below zero because 4 of its 10 left by transfer.
        var receipt = (await x.Admin.GetFromJsonAsync<PagedResult<StockDocumentSummaryDto>>($"/api/v1/stock-documents?type=Receipt&warehouseId={x.Main.Id}"))!.Items.Single();
        var blocked = await x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{receipt.Id}/cancel", new DocumentActionRequest("Wrong vendor", null));
        await Problem(blocked, HttpStatusCode.UnprocessableEntity);

        var noReason = await x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{transfer.Id}/cancel", new DocumentActionRequest(null, null));
        await Problem(noReason, HttpStatusCode.UnprocessableEntity);

        var cancelled = await Read<StockDocumentDto>(await x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{transfer.Id}/cancel", new DocumentActionRequest("Sent to wrong site", null)));
        Assert.Equal(StockDocumentStatus.Cancelled, cancelled.Status);
        Assert.Equal(4, cancelled.Movements.Count);
        Assert.Equal(0m, cancelled.Movements.Sum(m => m.Quantity));
        Assert.Equal(0m, cancelled.Movements.Sum(m => m.Value));
        Assert.Equal(10m, (await Balance(x.Admin, x, x.Main.Id))!.Quantity);
        Assert.Equal(0m, (await Balance(x.Admin, x, x.Site.Id))!.Quantity);

        var again = await x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{transfer.Id}/cancel", new DocumentActionRequest("Again", null));
        await Problem(again, HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Adjustments_and_counts_need_approval_by_an_approver()
    {
        var x = await ArrangeAsync();
        await CreateAndPost(x.Admin, Doc(StockDocumentType.Receipt, x, Line(x, 20, 10)));

        var adjustment = await Read<StockDocumentDto>(await x.Admin.PostAsJsonAsync("/api/v1/stock-documents", Doc(StockDocumentType.Adjustment, x, Line(x, -3))));
        await Problem(await x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{adjustment.Id}/post", new DocumentActionRequest(null, null)), HttpStatusCode.UnprocessableEntity);

        var clerk = await factory.CreateUserClientAsync(x.Admin, [Permissions.Store.View, Permissions.Store.Manage]);
        var submitted = await Read<StockDocumentDto>(await clerk.PostAsJsonAsync($"/api/v1/stock-documents/{adjustment.Id}/submit", new DocumentActionRequest(null, null)));
        Assert.Equal(StockDocumentStatus.Submitted, submitted.Status);
        Assert.StartsWith("ADJ/2026-27/", submitted.DocumentNo);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"/api/v1/stock-documents/{adjustment.Id}/approve", new DocumentActionRequest(null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await clerk.PutAsJsonAsync($"/api/v1/stock-documents/{adjustment.Id}", Doc(StockDocumentType.Adjustment, x, Line(x, -1)))).StatusCode);

        await Read<StockDocumentDto>(await x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{adjustment.Id}/approve", new DocumentActionRequest("Damaged in transit", null)));
        var posted = await Read<StockDocumentDto>(await clerk.PostAsJsonAsync($"/api/v1/stock-documents/{adjustment.Id}/post", new DocumentActionRequest(null, null)));
        Assert.Equal(StockDocumentStatus.Posted, posted.Status);
        Assert.Equal(17m, (await Balance(x.Admin, x, x.Main.Id))!.Quantity);

        // A count of 15 against 17 on hand posts a variance of −2.
        var count = await Read<StockDocumentDto>(await x.Admin.PostAsJsonAsync("/api/v1/stock-documents", Doc(StockDocumentType.Count, x, Line(x, 15))));
        foreach (var step in new[] { "submit", "approve", "post" })
        {
            await Read<StockDocumentDto>(await x.Admin.PostAsJsonAsync($"/api/v1/stock-documents/{count.Id}/{step}", new DocumentActionRequest(null, null)));
        }

        var counted = await x.Admin.GetFromJsonAsync<StockDocumentDto>($"/api/v1/stock-documents/{count.Id}");
        Assert.Equal(-2m, counted!.Movements.Single().Quantity);
        Assert.Equal(15m, (await Balance(x.Admin, x, x.Main.Id))!.Quantity);
    }

    [Fact]
    public async Task Stock_ledger_rows_cannot_be_changed()
    {
        var x = await ArrangeAsync();
        await CreateAndPost(x.Admin, Doc(StockDocumentType.Receipt, x, Line(x, 1, 10)));
        var tenantId = (await factory.LoginAsync()).User.TenantId;

        await using var connection = factory.OpenRawConnection();
        await using (var set = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{tenantId}', false)", connection))
        {
            await set.ExecuteScalarAsync();
        }

        await using var update = new NpgsqlCommand($"UPDATE store.stock_movements SET quantity = 999 WHERE material_id = '{x.Material.Id}'", connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
        Assert.Contains("immutable", error.MessageText);
    }

    [Fact]
    public async Task Company_restricted_users_cannot_see_other_companies_stock_documents()
    {
        var x = await ArrangeAsync();
        var receipt = await CreateAndPost(x.Admin, Doc(StockDocumentType.Receipt, x, Line(x, 1, 10)));
        var other = await CreateCompanyAsync(x.Admin, $"O{x.Suffix}");
        var outsider = await factory.CreateUserClientAsync(x.Admin, [Permissions.Store.View, Permissions.Store.Manage], allCompanies: false, companyIds: [other.Id]);

        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/v1/stock-documents/{receipt.Id}")).StatusCode);
        var list = await outsider.GetFromJsonAsync<PagedResult<StockDocumentSummaryDto>>($"/api/v1/stock-documents?warehouseId={x.Main.Id}");
        Assert.Empty(list!.Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await outsider.PostAsJsonAsync("/api/v1/stock-documents", Doc(StockDocumentType.Receipt, x, Line(x, 1, 10)))).StatusCode);
    }
}
