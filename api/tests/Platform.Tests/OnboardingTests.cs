using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Platform.Modules.Auth.Onboarding;
using Platform.Modules.Core.Subscriptions;
using static Platform.Tests.TestHelpers;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class OnboardingTests(PlatformFactory factory)
{
    private async Task<string?> LatestEmailAsync(string to, string category)
    {
        await using var db = factory.OpenRawConnection();
        await using var cmd = new Npgsql.NpgsqlCommand(
            $"SELECT body FROM core.email_outbox WHERE lower(\"to\") = lower('{to}') AND category = '{category}' ORDER BY created_at DESC LIMIT 1", db);
        return (string?)await cmd.ExecuteScalarAsync();
    }

    [Fact]
    public async Task Self_service_trial_is_created_only_after_the_e_mail_is_confirmed()
    {
        var anonymous = factory.CreateClient();
        var code = $"S{Unique()}";
        var email = $"owner-{code.ToLowerInvariant()}@example.com";
        SignupRequest Request(string c, string password = "Trial@123456") => new("Sunrise Consulting LLP", c, "Asha Rao", email, password);

        var taken = await Problem(await anonymous.PostAsJsonAsync("/api/v1/auth/signup", Request("DEMO")), HttpStatusCode.BadRequest);
        Assert.Contains("code", taken);
        Assert.Contains("password", await Problem(await anonymous.PostAsJsonAsync("/api/v1/auth/signup", Request(code, "short")), HttpStatusCode.BadRequest));

        Assert.Equal(HttpStatusCode.Accepted, (await anonymous.PostAsJsonAsync("/api/v1/auth/signup", Request(code))).StatusCode);
        // Nothing exists yet, and someone else cannot grab the code meanwhile.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/v1/auth/login",
            new Platform.Modules.Auth.Endpoints.LoginRequest(code, email, "Trial@123456"))).StatusCode);
        var squatter = new SignupRequest("Other", code, "Someone", "someone@example.com", "Trial@123456");
        Assert.Contains("taken", await Problem(await anonymous.PostAsJsonAsync("/api/v1/auth/signup", squatter), HttpStatusCode.BadRequest));

        var body = await LatestEmailAsync(email, "onboarding.verify");
        var token = Uri.UnescapeDataString(Regex.Match(body!, @"signup/verify\?token=(\S+)").Groups[1].Value);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.PostAsJsonAsync("/api/v1/auth/signup/verify", new SignupVerifyRequest("nope"))).StatusCode);
        var done = await Read<SignupCompleted>(await anonymous.PostAsJsonAsync("/api/v1/auth/signup/verify", new SignupVerifyRequest(token)));
        Assert.Equal(code, done.TenantCode);
        Assert.Equal("Trial", done.PlanName);
        Assert.NotNull(done.TrialEndsOn);
        // Opening the link again shows the same result instead of failing.
        Assert.Equal(code, (await Read<SignupCompleted>(await anonymous.PostAsJsonAsync("/api/v1/auth/signup/verify", new SignupVerifyRequest(token)))).TenantCode);
        Assert.NotNull(await LatestEmailAsync("root@platform.local", "onboarding.new_tenant"));

        var owner = await factory.CreateSignedInClientAsync(code, email, "Trial@123456");
        var sub = (await owner.GetFromJsonAsync<SubscriptionDto>("/api/v1/subscription"))!;
        Assert.Equal(SubscriptionState.Trial, sub.State);
        Assert.Equal("TRIAL", sub.PlanCode);
    }

    [Fact]
    public async Task Tenant_admins_request_a_plan_and_platform_admins_decide()
    {
        var root = await factory.CreateSignedInClientAsync("PLATFORM", "root@platform.local");
        var code = $"U{Unique()}";
        var adminEmail = $"admin-{code.ToLowerInvariant()}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await root.PostAsJsonAsync("/api/v1/platform/tenants",
            new Platform.Modules.Auth.Endpoints.CreateTenantRequest(code, "Upgrade Co", adminEmail, "Upgrade Admin", PlatformFactory.AdminPassword))).StatusCode);
        var admin = await factory.CreateSignedInClientAsync(code, adminEmail);

        var plans = (await admin.GetFromJsonAsync<List<PlanOptionDto>>("/api/v1/subscription/plans"))!;
        Assert.True(plans.Single(p => p.Code == "TRIAL").Current);
        var pro = plans.Single(p => p.Code == "PROFESSIONAL");
        var basic = plans.Single(p => p.Code == "BASIC");

        var first = await Read<UpgradeRequestDto>(await admin.PostAsJsonAsync("/api/v1/subscription/upgrade-requests", new UpgradeRequestBody(basic.Id, null)));
        await Problem(await admin.PostAsJsonAsync("/api/v1/subscription/upgrade-requests", new UpgradeRequestBody(pro.Id, null)), HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/v1/subscription/upgrade-requests/{first.Id}/cancel", null)).StatusCode);
        var request = await Read<UpgradeRequestDto>(await admin.PostAsJsonAsync("/api/v1/subscription/upgrade-requests",
            new UpgradeRequestBody(pro.Id, "We are adding two more companies.")));
        Assert.Equal("Trial", request.FromPlanName);
        Assert.NotNull(await LatestEmailAsync("root@platform.local", "onboarding.upgrade_requested"));

        // Only platform admins see and decide requests.
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/v1/platform/upgrade-requests")).StatusCode);
        var pending = (await root.GetFromJsonAsync<List<UpgradeRequestDto>>("/api/v1/platform/upgrade-requests"))!;
        Assert.Contains(pending, x => x.Id == request.Id && x.TenantCode == code);
        Assert.DoesNotContain(pending, x => x.Id == first.Id);
        Assert.Contains("note", await Problem(await root.PostAsJsonAsync($"/api/v1/platform/upgrade-requests/{request.Id}/decline", new UpgradeDecision(null, null)),
            HttpStatusCode.BadRequest));

        var approved = await Read<UpgradeRequestDto>(await root.PostAsJsonAsync($"/api/v1/platform/upgrade-requests/{request.Id}/approve", new UpgradeDecision(null, "Welcome aboard")));
        Assert.Equal(UpgradeRequestStatus.Approved, approved.Status);
        await Problem(await root.PostAsJsonAsync($"/api/v1/platform/upgrade-requests/{request.Id}/approve", new UpgradeDecision(null, null)), HttpStatusCode.Conflict);
        Assert.Contains("Professional", await LatestEmailAsync(adminEmail, "onboarding.upgrade_approved"));

        var sub = (await admin.GetFromJsonAsync<SubscriptionDto>("/api/v1/subscription"))!;
        Assert.Equal("PROFESSIONAL", sub.PlanCode);
        Assert.Equal(SubscriptionState.Active, sub.State);
        Assert.Equal(UpgradeRequestStatus.Approved, (await admin.GetFromJsonAsync<List<UpgradeRequestDto>>("/api/v1/subscription/upgrade-requests"))![0].Status);
    }
}
