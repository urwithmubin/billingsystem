using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Core.Subscriptions;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class SubscriptionTests(PlatformFactory factory)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Fact]
    public async Task Plans_switch_modules_enforce_limits_and_turn_read_only_after_grace()
    {
        var root = await factory.CreateSignedInClientAsync("PLATFORM", "root@platform.local");
        var demoAdmin = await factory.CreateSignedInClientAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await demoAdmin.GetAsync("/api/v1/platform/plans")).StatusCode);

        // The demo tenant has no plan: unlimited.
        Assert.Equal(SubscriptionState.Unlimited, (await demoAdmin.GetFromJsonAsync<SubscriptionDto>("/api/v1/subscription"))!.State);

        var plans = (await root.GetFromJsonAsync<List<PlanDto>>("/api/v1/platform/plans"))!;
        Assert.Equal(["TRIAL", "BASIC", "PROFESSIONAL", "ENTERPRISE"], plans.Select(p => p.Code));
        var basic = plans.Single(p => p.Code == "BASIC");

        var code = $"S{Unique()}";
        var created = await Read<TenantDto>(await root.PostAsJsonAsync("/api/v1/platform/tenants",
            new CreateTenantRequest(code, "Subscriber Pvt Ltd", "owner@sub.local", "Owner", "LongEnough@123")));
        Assert.Equal("Trial", created.PlanName);
        Assert.Equal(SubscriptionState.Trial, created.Subscription);
        Assert.Equal(Today.AddDays(30), created.SubscriptionEndsOn);

        var login = await Read<AuthResponse>(await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(code, "owner@sub.local", "LongEnough@123")));
        var owner = factory.CreateClient();
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var sub = (await owner.GetFromJsonAsync<SubscriptionDto>("/api/v1/subscription"))!;
        Assert.Equal(SubscriptionState.Trial, sub.State);
        Assert.Contains(sub.Usage, u => u.Key == "users" && u.Used == 1 && u.Limit == 5);
        Assert.All(sub.Features, f => Assert.True(f.Included));

        async Task SetPlan(Guid? planId, DateOnly? endsOn, int grace = 15) =>
            Assert.Equal(HttpStatusCode.OK, (await root.PutAsJsonAsync($"/api/v1/platform/tenants/{created.Id}/subscription", new TenantSubscriptionRequest(planId, endsOn, grace))).StatusCode);

        // Basic has no store or people modules, and one company.
        await SetPlan(basic.Id, Today.AddDays(365));
        sub = (await owner.GetFromJsonAsync<SubscriptionDto>("/api/v1/subscription"))!;
        Assert.False(sub.Features.Single(f => f.Code == Features.Store).Included);
        var blocked = await owner.GetAsync("/api/v1/stock-balances");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Contains("does not include store", await blocked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/v1/timesheets")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/invoices")).StatusCode);

        await CreateCompanyAsync(owner, $"C{Unique()}");
        var second = await owner.PostAsJsonAsync("/api/v1/companies", new { code = "C2", legalName = "Second Co" });
        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);
        Assert.Contains("plan-limit", await second.Content.ReadAsStringAsync());

        // Ended 5 days ago with 15 days' grace: still fully usable.
        await SetPlan(basic.Id, Today.AddDays(-5));
        Assert.Equal(SubscriptionState.Grace, (await owner.GetFromJsonAsync<SubscriptionDto>("/api/v1/subscription"))!.State);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/customers")).StatusCode);

        // Past the grace period: read-only. Viewing works, changes are refused, sign-in and account settings still work.
        await SetPlan(basic.Id, Today.AddDays(-20));
        var after = (await owner.GetFromJsonAsync<SubscriptionDto>("/api/v1/subscription"))!;
        Assert.Equal(SubscriptionState.ReadOnly, after.State);
        Assert.Equal(Today.AddDays(-5), after.GraceEndsOn);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/customers")).StatusCode);
        var write = await owner.PostAsJsonAsync("/api/v1/customers", new { });
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Contains("read-only", await write.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(code, "owner@sub.local", "LongEnough@123"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/auth/mfa")).StatusCode);

        // Renewed on Enterprise: everything again.
        await SetPlan(plans.Single(p => p.Code == "ENTERPRISE").Id, Today.AddDays(365));
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/stock-balances")).StatusCode);
        var list = (await root.GetFromJsonAsync<List<TenantDto>>("/api/v1/platform/tenants"))!;
        Assert.Contains(list, t => t.Id == created.Id && t.PlanName == "Enterprise" && t.Subscription == SubscriptionState.Active);

        // Plan edits are validated.
        Assert.Contains("features", await Problem(await root.PutAsJsonAsync($"/api/v1/platform/plans/{basic.Id}",
            new PlanRequest("Basic", null, ["teleport"], 10, 1, 25, 2048, 300, 365, true)), HttpStatusCode.BadRequest));
    }
}
