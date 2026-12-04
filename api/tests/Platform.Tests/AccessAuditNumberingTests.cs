using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Core.Endpoints;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class AccessAuditNumberingTests(PlatformFactory factory)
{
    private static readonly Guid Inr = Guid.Parse("00000000-0000-7000-8000-000000000356");

    private static string Unique() => Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private async Task<HttpClient> CreateUserClientAsync(HttpClient admin, IReadOnlyList<string> permissions, bool allCompanies = true, IReadOnlyList<Guid>? companyIds = null)
    {
        var suffix = Unique();
        var role = (await (await admin.PostAsJsonAsync("/api/v1/roles", new RoleRequest($"Role {suffix}", null, permissions, null)))
            .Content.ReadFromJsonAsync<RoleDto>())!;
        var email = $"user{suffix}@demo.local";
        var created = await admin.PostAsJsonAsync("/api/v1/users",
            new CreateUserRequest(email, $"User {suffix}", PlatformFactory.AdminPassword, false, allCompanies, [role.Id], companyIds));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return await factory.CreateSignedInClientAsync("DEMO", email);
    }

    [Fact]
    public async Task Users_without_permission_get_403_and_read_only_users_cannot_write()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var nobody = await CreateUserClientAsync(admin, []);
        var reader = await CreateUserClientAsync(admin, [Permissions.Setup.CompaniesView]);

        Assert.Equal(HttpStatusCode.Forbidden, (await nobody.GetAsync("/api/v1/companies")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/v1/companies")).StatusCode);
        var write = await reader.PostAsJsonAsync("/api/v1/companies",
            new CompanyRequest("NOPE", "Nope", null, null, null, Inr, null, null, null, null, null, null, null, null));
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync("/api/v1/users")).StatusCode);
    }

    [Fact]
    public async Task Company_restricted_user_only_sees_granted_companies()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var suffix = Unique();
        var granted = (await (await admin.PostAsJsonAsync("/api/v1/companies",
            new CompanyRequest($"G{suffix}", "Granted", null, null, null, Inr, null, null, null, null, null, null, null, null))).Content.ReadFromJsonAsync<CompanyDto>())!;
        var other = (await (await admin.PostAsJsonAsync("/api/v1/companies",
            new CompanyRequest($"O{suffix}", "Other", null, null, null, Inr, null, null, null, null, null, null, null, null))).Content.ReadFromJsonAsync<CompanyDto>())!;

        var user = await CreateUserClientAsync(admin, [Permissions.Setup.CompaniesView], allCompanies: false, companyIds: [granted.Id]);

        var list = await user.GetFromJsonAsync<PagedResult<CompanyDto>>("/api/v1/companies?pageSize=200");
        Assert.Equal([granted.Id], list!.Items.Select(c => c.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync($"/api/v1/companies/{other.Id}")).StatusCode);
    }

    [Fact]
    public async Task New_tenants_get_standard_roles_and_my_permissions_reflects_roles()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var roles = await admin.GetFromJsonAsync<List<RoleDto>>("/api/v1/roles");
        Assert.Contains(roles!, r => r.Name == "Finance Manager" && r.IsSystem);

        var mine = await admin.GetFromJsonAsync<MyAccess>("/api/v1/auth/me/permissions");
        Assert.True(mine!.IsTenantAdmin);
        Assert.Equal(Permissions.All.Count, mine.Permissions.Count);
    }

    [Fact]
    public async Task Deactivating_a_user_ends_their_sessions()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var suffix = Unique();
        var email = $"gone{suffix}@demo.local";
        var created = (await (await admin.PostAsJsonAsync("/api/v1/users",
            new CreateUserRequest(email, "Gone", PlatformFactory.AdminPassword, false, true, [], null))).Content.ReadFromJsonAsync<UserListItem>())!;
        var session = await factory.LoginAsync("DEMO", email);
        var current = (await admin.GetFromJsonAsync<PagedResult<UserListItem>>($"/api/v1/users?search={email}"))!.Items.Single();

        var update = await admin.PutAsJsonAsync($"/api/v1/users/{created.Id}",
            new UpdateUserRequest("Gone", Platform.Modules.Auth.Domain.UserStatus.Inactive, false, true, [], null, current.RowVersion));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var refresh = await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(session.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task Changes_are_audited_with_old_and_new_values()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var code = $"AUD{Unique()}";
        var company = (await (await admin.PostAsJsonAsync("/api/v1/companies",
            new CompanyRequest(code, "Before", null, null, null, Inr, null, null, null, null, null, null, null, null))).Content.ReadFromJsonAsync<CompanyDto>())!;
        await admin.PutAsJsonAsync($"/api/v1/companies/{company.Id}",
            new CompanyRequest(code, "After", null, null, null, Inr, null, null, new AddressDto(null, null, "Pune", null, null, null), null, null, null, null, company.RowVersion));

        var events = await admin.GetFromJsonAsync<PagedResult<AuditEventDto>>($"/api/v1/audit-events?entityId={company.Id}");

        Assert.Equal(["UPDATE", "CREATE"], events!.Items.Select(e => e.Action));
        var changes = JsonDocument.Parse(events.Items[0].Changes!).RootElement;
        Assert.Equal("Before", changes.GetProperty("LegalName").GetProperty("old").GetString());
        Assert.Equal("After", changes.GetProperty("LegalName").GetProperty("new").GetString());
        Assert.Equal("Pune", changes.GetProperty("Address.City").GetProperty("new").GetString());
        Assert.NotNull(events.Items[0].UserId);
    }

    [Fact]
    public async Task Audit_rows_cannot_be_changed_even_with_raw_sql()
    {
        var admin = await factory.CreateSignedInClientAsync();
        var events = await admin.GetFromJsonAsync<PagedResult<AuditEventDto>>("/api/v1/audit-events?pageSize=1");
        var tenantId = (await factory.LoginAsync()).User.TenantId;

        await using var connection = factory.OpenRawConnection();
        await using (var set = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{tenantId}', false)", connection))
        {
            await set.ExecuteScalarAsync();
        }

        await using var delete = new NpgsqlCommand($"DELETE FROM audit.audit_events WHERE id = '{events!.Items[0].Id}'", connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
        Assert.Contains("immutable", error.MessageText);
    }

    [Fact]
    public async Task Numbers_are_unique_and_gapless_under_concurrency()
    {
        var tenantId = (await factory.LoginAsync()).User.TenantId;
        var context = new NumberingContext(new DateOnly(2026, 5, 1), BranchCode: $"C{Unique()}", FinancialYearCode: "2026-27");

        var numbers = await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var tenant = TenantScope.Begin(tenantId);
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            var number = await scope.ServiceProvider.GetRequiredService<INumberGenerator>().NextAsync(DocumentTypes.Invoice, context);
            await tx.CommitAsync();
            return number;
        }));

        var expected = Enumerable.Range(1, 40).Select(i => $"INV/2026-27/{context.BranchCode}/{i:00000}");
        Assert.Equal(expected.Order(), numbers.Order());
    }

    [Fact]
    public async Task Rolled_back_numbers_are_reused_and_rule_changes_validate()
    {
        var tenantId = (await factory.LoginAsync()).User.TenantId;
        var context = new NumberingContext(new DateOnly(2026, 5, 1), FinancialYearCode: $"R{Unique()}");

        async Task<string> Next(bool commit)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var tenant = TenantScope.Begin(tenantId);
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            var number = await scope.ServiceProvider.GetRequiredService<INumberGenerator>().NextAsync(DocumentTypes.Expense, context);
            if (commit) await tx.CommitAsync(); else await tx.RollbackAsync();
            return number;
        }

        Assert.EndsWith("/00001", await Next(commit: false));
        Assert.EndsWith("/00001", await Next(commit: true));
        Assert.EndsWith("/00002", await Next(commit: true));

        var admin = await factory.CreateSignedInClientAsync();
        var rules = await admin.GetFromJsonAsync<List<NumberingRuleDto>>("/api/v1/numbering-rules");
        var invoice = rules!.Single(r => r.DocumentType == "INV");
        Assert.Equal("INV/2026-27/HO/00001", invoice.Example);
        var bad = await admin.PutAsJsonAsync($"/api/v1/numbering-rules/{invoice.Id}", new NumberingRuleRequest("INV/{FY}/{WHAT}", 5, null));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }
}
