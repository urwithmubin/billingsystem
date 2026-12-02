using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Core.Endpoints;
using Platform.SharedKernel.Http;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class CompanyTests(PlatformFactory factory)
{
    private static readonly Guid Inr = Guid.Parse("00000000-0000-7000-8000-000000000356");

    private static CompanyRequest NewCompany(string code) =>
        new(code, $"{code} Private Limited", null, "29ABCDE1234F1Z5", null, Inr, "Asia/Kolkata", null,
            new AddressDto(null, null, "Mysuru", "Karnataka", null, "IN"), null, null, null, null, null);

    [Fact]
    public async Task Create_company_then_branch_then_financial_year()
    {
        var client = await factory.CreateSignedInClientAsync();

        var created = await client.PostAsJsonAsync("/api/v1/companies", NewCompany("acme"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var company = (await created.Content.ReadFromJsonAsync<CompanyDto>())!;
        Assert.Equal("ACME", company.Code);
        Assert.Equal("INR", company.BaseCurrencyCode);

        var branch = await client.PostAsJsonAsync($"/api/v1/companies/{company.Id}/branches", new BranchRequest("blr", "Bengaluru", null, null, null, null));
        Assert.Equal(HttpStatusCode.Created, branch.StatusCode);

        var fy = await client.PostAsJsonAsync($"/api/v1/companies/{company.Id}/financial-years",
            new FinancialYearRequest("2026-27", new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31)));
        Assert.Equal(HttpStatusCode.Created, fy.StatusCode);

        var overlap = await client.PostAsJsonAsync($"/api/v1/companies/{company.Id}/financial-years",
            new FinancialYearRequest("X", new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31)));
        Assert.Equal(HttpStatusCode.BadRequest, overlap.StatusCode);
    }

    [Fact]
    public async Task Duplicate_company_code_is_rejected_case_insensitively()
    {
        var client = await factory.CreateSignedInClientAsync();
        await client.PostAsJsonAsync("/api/v1/companies", NewCompany("DUP1"));

        var response = await client.PostAsJsonAsync("/api/v1/companies", NewCompany("dup1"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("already uses this code", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Missing_fields_return_a_validation_problem()
    {
        var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync("/api/v1/companies", NewCompany("") with { LegalName = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("code", body);
        Assert.Contains("legalName", body);
    }

    [Fact]
    public async Task Stale_update_returns_409()
    {
        var client = await factory.CreateSignedInClientAsync();
        var company = (await (await client.PostAsJsonAsync("/api/v1/companies", NewCompany("STALE"))).Content.ReadFromJsonAsync<CompanyDto>())!;
        var request = NewCompany("STALE") with { RowVersion = company.RowVersion };

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/companies/{company.Id}", request with { LegalName = "First" })).StatusCode);
        var stale = await client.PutAsJsonAsync($"/api/v1/companies/{company.Id}", request with { LegalName = "Second" });

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
    }

    [Fact]
    public async Task List_supports_search_and_paging()
    {
        var client = await factory.CreateSignedInClientAsync();
        await client.PostAsJsonAsync("/api/v1/companies", NewCompany("FINDME"));

        var page = await client.GetFromJsonAsync<PagedResult<CompanyDto>>("/api/v1/companies?search=findme&pageSize=5");

        Assert.Equal(5, page!.PageSize);
        Assert.Single(page.Items, c => c.Code == "FINDME");
    }
}
