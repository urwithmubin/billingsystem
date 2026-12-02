using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Core.Endpoints;
using Platform.Modules.Masters.Endpoints;
using Platform.SharedKernel.Http;

namespace Platform.Tests;

/// <summary>Shared helpers for API tests that build their own small data set per test.</summary>
internal static class TestHelpers
{
    public static readonly Guid Inr = Guid.Parse("00000000-0000-7000-8000-000000000356");

    public static string Unique() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    public static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public static async Task<string> Problem(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, got {(int)response.StatusCode}: {body}");
        return body;
    }

    public static async Task<Guid> IdOf(HttpClient client, string path, string code)
    {
        var page = await client.GetFromJsonAsync<PagedResult<JsonElement>>($"{path}?search={code}&pageSize=200");
        return page!.Items.Single(i => i.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
    }

    public static async Task<CompanyDto> CreateCompanyAsync(HttpClient admin, string code, int fyStartYear = 2026)
    {
        var company = await Read<CompanyDto>(await admin.PostAsJsonAsync("/api/v1/companies",
            new CompanyRequest(code, $"{code} Pvt Ltd", null, null, null, Inr, null, null,
                new AddressDto(null, null, "Bengaluru", "Karnataka", null, "IN"), null, null, null, null, null)));
        var fy = await admin.PostAsJsonAsync($"/api/v1/companies/{company.Id}/financial-years",
            new FinancialYearRequest($"{fyStartYear}-{(fyStartYear + 1) % 100:00}", new DateOnly(fyStartYear, 4, 1), new DateOnly(fyStartYear + 1, 3, 31)));
        Assert.True(fy.IsSuccessStatusCode, await fy.Content.ReadAsStringAsync());
        return company;
    }

    public static async Task<HttpClient> CreateUserClientAsync(this PlatformFactory factory, HttpClient admin, IReadOnlyList<string> permissions,
        bool allCompanies = true, IReadOnlyList<Guid>? companyIds = null) =>
        (await factory.CreateUserWithRoleAsync(admin, permissions, allCompanies, companyIds)).Client;

    public static async Task<(HttpClient Client, Guid RoleId)> CreateUserWithRoleAsync(this PlatformFactory factory, HttpClient admin, IReadOnlyList<string> permissions,
        bool allCompanies = true, IReadOnlyList<Guid>? companyIds = null)
    {
        var suffix = Unique();
        var role = await Read<RoleDto>(await admin.PostAsJsonAsync("/api/v1/roles", new RoleRequest($"Role {suffix}", null, permissions, null)));
        var email = $"user{suffix}@demo.local";
        var created = await admin.PostAsJsonAsync("/api/v1/users",
            new CreateUserRequest(email, $"User {suffix}", PlatformFactory.AdminPassword, false, allCompanies, [role.Id], companyIds));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await factory.CreateSignedInClientAsync("DEMO", email), role.Id);
    }

    /// <summary>A stock item with base unit PCS and 1 BOX = 10 PCS.</summary>
    public static async Task<(MaterialDto Material, Guid Pcs, Guid Box)> CreateMaterialAsync(HttpClient admin, string suffix, decimal? reorderLevel = null)
    {
        var pcs = await IdOf(admin, "/api/v1/uoms", "PCS");
        var box = await IdOf(admin, "/api/v1/uoms", "BOX");
        var type = await Read<NamedDto>(await admin.PostAsJsonAsync("/api/v1/material-types", new NamedRequest($"T{suffix}", "Cable", null, null, null)));
        var subtype = await Read<NamedDto>(await admin.PostAsJsonAsync("/api/v1/material-subtypes", new NamedRequest($"ST{suffix}", "Patch cord", type.Id, null, null)));
        var material = await Read<MaterialDto>(await admin.PostAsJsonAsync("/api/v1/materials", new MaterialRequest(
            $"M{suffix}", "Cat6 patch cord", null, subtype.Id, pcs, "85444299", null, true, null, null, null, reorderLevel, 150, null, null, null)));
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/api/v1/uom-conversions", new ConversionRequest(material.Id, box, pcs, 10))).StatusCode);
        return (material, pcs, box);
    }
}
