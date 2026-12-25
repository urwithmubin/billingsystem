using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Platform.Modules.Core.Endpoints;
using Platform.SharedKernel.Http;

namespace Platform.Tests;

/// <summary>PRD section 40: tenant isolation is tested for every tenant-owned endpoint.</summary>
[Collection(ApiCollection.Name)]
public sealed class TenantIsolationTests(PlatformFactory factory)
{
    private static readonly Guid Inr = Guid.Parse("00000000-0000-7000-8000-000000000356");

    private async Task<(HttpClient A, HttpClient B, CompanyDto CompanyOfA, BranchDto BranchOfA)> ArrangeAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        await factory.CreateTenantAsync($"B{suffix}", $"b{suffix}@b.local");
        var a = await factory.CreateSignedInClientAsync();
        var b = await factory.CreateSignedInClientAsync($"B{suffix}", $"b{suffix}@b.local");

        var company = (await (await a.PostAsJsonAsync("/api/v1/companies",
            new CompanyRequest($"ISO{suffix}", "Isolated Pvt Ltd", null, null, null, Inr, null, null, null, null, null, null, null, null)))
            .Content.ReadFromJsonAsync<CompanyDto>())!;
        var branch = (await (await a.PostAsJsonAsync($"/api/v1/companies/{company.Id}/branches",
            new BranchRequest("HO", "Head Office", null, null, null, null))).Content.ReadFromJsonAsync<BranchDto>())!;
        return (a, b, company, branch);
    }

    [Fact]
    public async Task Another_tenant_cannot_list_read_or_change_the_data()
    {
        var (_, b, company, branch) = await ArrangeAsync();

        var list = await b.GetFromJsonAsync<PagedResult<CompanyDto>>("/api/v1/companies");
        Assert.DoesNotContain(list!.Items, c => c.Id == company.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/companies/{company.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/companies/{company.Id}/branches")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/companies/{company.Id}/financial-years")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/companies/{company.Id}/bank-accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/v1/companies/{company.Id}/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PutAsJsonAsync($"/api/v1/branches/{branch.Id}",
            new BranchRequest("HACK", "Hacked", null, null, null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsJsonAsync($"/api/v1/companies/{company.Id}/branches",
            new BranchRequest("HACK", "Hacked", null, null, null, null))).StatusCode);
    }

    [Fact]
    public async Task Same_company_code_is_allowed_in_different_tenants()
    {
        var (_, b, company, _) = await ArrangeAsync();

        var response = await b.PostAsJsonAsync("/api/v1/companies",
            new CompanyRequest(company.Code, "Other Pvt Ltd", null, null, null, Inr, null, null, null, null, null, null, null, null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Row_level_security_hides_rows_even_from_raw_sql()
    {
        await ArrangeAsync();
        await using var connection = factory.OpenRawConnection();

        await using (var noTenant = new NpgsqlCommand("SELECT count(*) FROM core.companies", connection))
        {
            Assert.Equal(0L, await noTenant.ExecuteScalarAsync());
        }

        await using (var setOther = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{Guid.NewGuid()}', false)", connection))
        {
            await setOther.ExecuteScalarAsync();
        }

        await using var otherTenant = new NpgsqlCommand("SELECT count(*) FROM core.companies", connection);
        Assert.Equal(0L, await otherTenant.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Row_level_security_blocks_inserts_for_another_tenant()
    {
        await ArrangeAsync();
        await using var connection = factory.OpenRawConnection();
        await using var insert = new NpgsqlCommand(
            "INSERT INTO core.companies (id, tenant_id, code, legal_name, base_currency_id, time_zone, date_format, status, created_at) " +
            $"SELECT gen_random_uuid(), id, 'X', 'X', '{Inr}', 'UTC', 'dd-MM-yyyy', 1, now() FROM core.tenants LIMIT 1",
            connection);

        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
