using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Platform.Modules.Core.Endpoints;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Security;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class CompanyTests(PlatformFactory factory)
{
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

    [Fact]
    public async Task A_company_can_have_several_bank_accounts_for_receipts_payments_or_both()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var company = await CreateCompanyAsync(admin, $"BK{Unique()}");
        var other = await CreateCompanyAsync(admin, $"BK{Unique()}");
        var url = $"/api/v1/companies/{company.Id}/bank-accounts";
        var request = new BankAccountRequest("HDFC Bank", " ", "Acme Pvt Ltd", "5010 0123 4567", "hdfc0001234", true, false, null, null);

        var first = await Read<BankAccountDto>(await admin.PostAsJsonAsync(url, request));
        Assert.Equal("501001234567", first.AccountNo);
        Assert.Equal("HDFC0001234", first.Ifsc);
        Assert.Null(first.BranchName);
        await Read<BankAccountDto>(await admin.PostAsJsonAsync(url, request with { BankName = "ICICI Bank", AccountNo = "000205001234", UseForPayments = true }));

        // The same number is refused for this company, however it is typed, but another company may share it.
        Assert.Contains("accountNo", await Problem(await admin.PostAsJsonAsync(url, request with { AccountNo = "501001234567" }), HttpStatusCode.BadRequest));
        await Read<BankAccountDto>(await admin.PostAsJsonAsync($"/api/v1/companies/{other.Id}/bank-accounts", request));
        Assert.Contains("useForReceipts", await Problem(await admin.PostAsJsonAsync(url, request with { AccountNo = "1", UseForReceipts = false }), HttpStatusCode.BadRequest));

        var changed = request with { UseForReceipts = false, UseForPayments = true, Status = RecordStatus.Inactive, RowVersion = first.RowVersion };
        var updated = await Read<BankAccountDto>(await admin.PutAsJsonAsync($"/api/v1/bank-accounts/{first.Id}", changed));
        Assert.Equal((false, true, RecordStatus.Inactive), (updated.UseForReceipts, updated.UseForPayments, updated.Status));
        await Problem(await admin.PutAsJsonAsync($"/api/v1/bank-accounts/{first.Id}", changed), HttpStatusCode.Conflict);

        Assert.Equal(["HDFC Bank", "ICICI Bank"], (await admin.GetFromJsonAsync<List<BankAccountDto>>(url))!.Select(b => b.BankName));
    }

    [Fact]
    public async Task Bank_accounts_need_company_permissions_and_access()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var company = await CreateCompanyAsync(admin, $"BP{Unique()}");
        var other = await CreateCompanyAsync(admin, $"BP{Unique()}");
        var request = new BankAccountRequest("HDFC Bank", null, "Acme", "123456", null, true, false, null, null);
        var account = await Read<BankAccountDto>(await admin.PostAsJsonAsync($"/api/v1/companies/{company.Id}/bank-accounts", request));

        var viewer = await factory.CreateUserClientAsync(admin, [Permissions.Setup.CompaniesView]);
        Assert.Single((await viewer.GetFromJsonAsync<List<BankAccountDto>>($"/api/v1/companies/{company.Id}/bank-accounts"))!);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync($"/api/v1/bank-accounts/{account.Id}", request)).StatusCode);

        var elsewhere = await factory.CreateUserClientAsync(admin, [Permissions.Setup.CompaniesManage], false, [other.Id]);
        Assert.Equal(HttpStatusCode.NotFound, (await elsewhere.GetAsync($"/api/v1/companies/{company.Id}/bank-accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await elsewhere.PutAsJsonAsync($"/api/v1/bank-accounts/{account.Id}", request)).StatusCode);
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 4, 5, 6];

    private static Task<HttpResponseMessage> PutLogo(HttpClient client, Guid companyId, byte[] bytes, string name)
    {
        var part = new ByteArrayContent(bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return client.PutAsync($"/api/v1/companies/{companyId}/logo", new MultipartFormDataContent { { part, "file", name } });
    }

    [Fact]
    public async Task Company_logo_can_be_uploaded_replaced_and_removed()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var company = await CreateCompanyAsync(admin, $"LG{Unique()}");
        var url = $"/api/v1/companies/{company.Id}/logo";
        async Task<bool> HasLogo() => (await admin.GetFromJsonAsync<List<LetterheadDto>>("/api/v1/companies/letterheads"))!.Single(l => l.CompanyId == company.Id).HasLogo;

        Assert.Equal(HttpStatusCode.NoContent, (await admin.GetAsync(url)).StatusCode);
        Assert.False(await HasLogo());

        Assert.Equal(HttpStatusCode.NoContent, (await PutLogo(admin, company.Id, Png, "logo.png")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLogo(admin, company.Id, Jpeg, "new.png")).StatusCode);
        var logo = await admin.GetAsync(url);
        Assert.Equal("image/jpeg", logo.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Jpeg, await logo.Content.ReadAsByteArrayAsync());
        Assert.True(await HasLogo());

        // The content decides, not the file name.
        Assert.Contains("PNG or JPG", await Problem(await PutLogo(admin, company.Id, "<svg/>"u8.ToArray(), "logo.png"), HttpStatusCode.BadRequest));
        Assert.Contains("2 MB", await Problem(await PutLogo(admin, company.Id, new byte[2 * 1024 * 1024 + 1], "big.png"), HttpStatusCode.BadRequest));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Anyone_who_can_see_the_company_can_read_its_logo_but_not_change_it()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var company = await CreateCompanyAsync(admin, $"LG{Unique()}");
        var other = await CreateCompanyAsync(admin, $"LG{Unique()}");
        await PutLogo(admin, company.Id, Png, "logo.png");

        var sales = await factory.CreateUserClientAsync(admin, [Permissions.Sales.View], false, [company.Id]);
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync($"/api/v1/companies/{company.Id}/logo")).StatusCode);
        var letterhead = Assert.Single((await sales.GetFromJsonAsync<List<LetterheadDto>>("/api/v1/companies/letterheads"))!);
        Assert.Equal((company.Id, "Bengaluru", true), (letterhead.CompanyId, letterhead.Address.City, letterhead.Active));
        Assert.Equal(HttpStatusCode.Forbidden, (await PutLogo(sales, company.Id, Png, "logo.png")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.DeleteAsync($"/api/v1/companies/{company.Id}/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sales.GetAsync($"/api/v1/companies/{other.Id}/logo")).StatusCode);
    }
}
