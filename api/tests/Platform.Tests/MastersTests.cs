using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Masters.Services;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Tenancy;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class MastersTests(PlatformFactory factory)
{
    private static string Unique() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<Guid> IdOf(HttpClient client, string path, string code)
    {
        var page = await client.GetFromJsonAsync<PagedResult<System.Text.Json.JsonElement>>($"{path}?search={code}&pageSize=200");
        return page!.Items.Single(i => i.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task New_tenant_has_standard_units_gst_and_tds()
    {
        var client = await factory.CreateSignedInClientAsync();

        var uoms = await client.GetFromJsonAsync<PagedResult<UomDto>>("/api/v1/uoms?pageSize=200");
        var categories = await client.GetFromJsonAsync<PagedResult<TaxCategoryDto>>("/api/v1/tax-categories?pageSize=200");
        var deductions = await client.GetFromJsonAsync<PagedResult<TaxDeductionDto>>("/api/v1/tax-deductions?pageSize=200");

        Assert.Contains(uoms!.Items, u => u.Code == "PCS");
        var gst18 = categories!.Items.Single(c => c.Code == "GST18");
        Assert.Equal(["CGST9", "IGST18", "SGST9"], gst18.Components.Select(c => c.TaxCode!).Order());
        Assert.Contains(deductions!.Items, d => d.Code == "TDS194J10" && d.Rate == 10);
    }

    [Fact]
    public async Task Material_hierarchy_with_brands_and_conversion()
    {
        var client = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var pcs = await IdOf(client, "/api/v1/uoms", "PCS");
        var box = await IdOf(client, "/api/v1/uoms", "BOX");
        var type = await Read<NamedDto>(await client.PostAsJsonAsync("/api/v1/material-types", new NamedRequest($"T{s}", "Monitor", null, null, null)));
        var subtype = await Read<NamedDto>(await client.PostAsJsonAsync("/api/v1/material-subtypes", new NamedRequest($"ST{s}", "LED Monitor", type.Id, null, null)));
        var brandA = await Read<BrandDto>(await client.PostAsJsonAsync("/api/v1/brands", new BrandRequest($"BA{s}", "Dell", null, "US", null, null)));
        var brandB = await Read<BrandDto>(await client.PostAsJsonAsync("/api/v1/brands", new BrandRequest($"BB{s}", "LG", null, "KR", null, null)));

        var material = await Read<MaterialDto>(await client.PostAsJsonAsync("/api/v1/materials", new MaterialRequest(
            $"M{s}", "24-inch monitor", null, subtype.Id, pcs, "85285200", null, true, null, null, null, 5, 9000,
            [new MaterialBrandModel(brandA.Id, true), new MaterialBrandModel(brandB.Id, false)], null, null)));

        Assert.Equal("Monitor", material.MaterialTypeName);
        Assert.Equal(2, material.Brands.Count);
        Assert.Equal(brandA.Id, material.Brands.Single(b => b.IsPreferred).BrandId);

        var wrongTarget = await client.PostAsJsonAsync("/api/v1/uom-conversions", new ConversionRequest(material.Id, pcs, box, 10));
        Assert.Equal(HttpStatusCode.BadRequest, wrongTarget.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/uom-conversions", new ConversionRequest(material.Id, box, pcs, 10))).StatusCode);

        var tenantId = (await factory.LoginAsync()).User.TenantId;
        await using var scope = factory.Services.CreateAsyncScope();
        using var tenant = TenantScope.Begin(tenantId);
        var converter = scope.ServiceProvider.GetRequiredService<UomConverter>();
        Assert.Equal(30m, await converter.ToBaseAsync(material.Id, box, 3, CancellationToken.None));
        Assert.Equal(7m, await converter.ToBaseAsync(material.Id, pcs, 7, CancellationToken.None));
        var ltr = await IdOf(client, "/api/v1/uoms", "LTR");
        await Assert.ThrowsAsync<UomConversionException>(() => converter.ToBaseAsync(material.Id, ltr, 1, CancellationToken.None));
    }

    [Fact]
    public async Task Material_requires_valid_subtype_and_unit_and_only_one_preferred_brand()
    {
        var client = await factory.CreateSignedInClientAsync();
        var brand = await Read<BrandDto>(await client.PostAsJsonAsync("/api/v1/brands", new BrandRequest($"B{Unique()}", "X", null, null, null, null)));

        var response = await client.PostAsJsonAsync("/api/v1/materials", new MaterialRequest(
            $"M{Unique()}", "Bad", null, Guid.NewGuid(), Guid.NewGuid(), null, null, null, null, null, null, null, null,
            [new MaterialBrandModel(brand.Id, true), new MaterialBrandModel(Guid.NewGuid(), true)], null, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("materialSubtypeId", body);
        Assert.Contains("baseUomId", body);
        Assert.Contains("Only one brand can be preferred", body);
    }

    [Fact]
    public async Task Customer_vendor_and_project_round_trip_and_codes_are_unique()
    {
        var client = await factory.CreateSignedInClientAsync();
        var s = Unique();
        var customer = await Read<CustomerDto>(await client.PostAsJsonAsync("/api/v1/customers", new CustomerRequest(
            $"c{s}", "Initech Ltd", null, "Corporate", "29ABCDE1234F1Z5", null, new AddressModel(null, null, "Mysuru", "Karnataka", null, "IN"),
            null, null, "a@initech.local", null, 30, 100000, null, null, null, null)));
        Assert.Equal($"C{s}", customer.Code);
        Assert.Equal("Karnataka", customer.ShippingAddress.State);

        var duplicate = await client.PostAsJsonAsync("/api/v1/customers", new CustomerRequest(
            $"C{s}", "Other", null, null, null, null, null, null, null, null, null, null, null, null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        var vendor = await Read<VendorDto>(await client.PostAsJsonAsync("/api/v1/vendors", new VendorRequest(
            $"V{s}", "Fixit Services", null, VendorType.ServiceProvider, null, null, null, null, null, null, 15, null, null, null, null, null,
            [new VendorDocumentModel("Insurance", "POL-1", new DateOnly(2026, 12, 20))], null, null)));
        Assert.Single(vendor.Documents);
        var expiring = await client.GetStringAsync("/api/v1/vendor-documents/expiring?days=3650");
        Assert.Contains("POL-1", expiring);

        var companies = await client.GetFromJsonAsync<PagedResult<Platform.Modules.Core.Endpoints.CompanyDto>>("/api/v1/companies");
        var project = await Read<ProjectDto>(await client.PostAsJsonAsync("/api/v1/projects", new ProjectRequest(
            $"P{s}", "Initech rollout", companies!.Items[0].Id, customer.Id, null, null, null, new DateOnly(2026, 4, 1), null, 50000, null, null, null)));
        Assert.Equal("Initech Ltd", project.CustomerName);
        Assert.Equal(ProjectStatus.Active, project.ProjectStatus);
    }

    [Fact]
    public async Task Project_dates_are_validated()
    {
        var client = await factory.CreateSignedInClientAsync();
        var companies = await client.GetFromJsonAsync<PagedResult<Platform.Modules.Core.Endpoints.CompanyDto>>("/api/v1/companies");
        var response = await client.PostAsJsonAsync("/api/v1/projects", new ProjectRequest(
            $"P{Unique()}", "Backwards", companies!.Items[0].Id, null, null, null, null, new DateOnly(2026, 4, 1), new DateOnly(2026, 3, 1), null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("endDate", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Tax_calculator_splits_intra_state_and_applies_deductions()
    {
        var client = await factory.CreateSignedInClientAsync();
        var gst18 = await IdOf(client, "/api/v1/tax-categories", "GST18");
        var tds = await IdOf(client, "/api/v1/tax-deductions", "TDS194J10");
        var tenantId = (await factory.LoginAsync()).User.TenantId;

        await using var scope = factory.Services.CreateAsyncScope();
        using var tenant = TenantScope.Begin(tenantId);
        var calculator = scope.ServiceProvider.GetRequiredService<TaxCalculator>();
        var lines = new[] { new TaxLineInput(1, 1000.50m, gst18), new TaxLineInput(2, 200m, null) };

        var intra = await calculator.CalculateAsync(new DateOnly(2026, 6, 1), SupplyType.IntraState, TaxApplicability.Sales, lines, [tds], CancellationToken.None);
        Assert.Equal(["CGST9", "SGST9"], intra.Additions.Select(a => a.Code));
        Assert.All(intra.Additions, a => Assert.Equal(90.05m, a.Amount));
        Assert.Equal(120.05m, intra.TotalDeductions);

        var inter = await calculator.CalculateAsync(new DateOnly(2026, 6, 1), SupplyType.InterState, TaxApplicability.Sales, lines, [], CancellationToken.None);
        Assert.Equal(180.09m, Assert.Single(inter.Additions).Amount);

        await Assert.ThrowsAsync<TaxCalculationException>(() =>
            calculator.CalculateAsync(new DateOnly(2010, 1, 1), SupplyType.InterState, TaxApplicability.Sales, lines, [], CancellationToken.None));
        Assert.Equal(SupplyType.IntraState, TaxCalculator.DetermineSupplyType("Karnataka", " karnataka"));
        Assert.Equal(SupplyType.InterState, TaxCalculator.DetermineSupplyType("Karnataka", "Maharashtra"));
    }

    [Fact]
    public async Task Masters_are_isolated_between_tenants()
    {
        var code = $"T{Unique()}";
        await factory.CreateTenantAsync(code, $"admin@{code}.local");
        var other = await factory.CreateSignedInClientAsync(code, $"admin@{code}.local");
        var demo = await factory.CreateSignedInClientAsync();
        var customer = await Read<CustomerDto>(await demo.PostAsJsonAsync("/api/v1/customers", new CustomerRequest(
            $"ISO{Unique()}", "Private Customer", null, null, null, null, null, null, null, null, null, null, null, null, null, null, null)));

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/customers/{customer.Id}")).StatusCode);
        var list = await other.GetFromJsonAsync<PagedResult<CustomerDto>>("/api/v1/customers?pageSize=200");
        Assert.DoesNotContain(list!.Items, c => c.Id == customer.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync($"/api/v1/customers/{customer.Id}", new CustomerRequest(
            "HACK", "Hacked", null, null, null, null, null, null, null, null, null, null, null, null, null, null, null))).StatusCode);
    }
}
