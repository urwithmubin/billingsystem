using System.Net;
using System.Net.Http.Json;
using Platform.Modules.Auth.Endpoints;

namespace Platform.Tests;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(PlatformFactory factory)
{
    [Fact]
    public async Task Login_with_valid_credentials_returns_tokens_and_user()
    {
        var auth = await factory.LoginAsync();

        Assert.False(string.IsNullOrEmpty(auth.AccessToken));
        Assert.False(string.IsNullOrEmpty(auth.RefreshToken));
        Assert.Equal("DEMO", auth.User.TenantCode);
        Assert.True(auth.User.IsTenantAdmin);
    }

    [Theory]
    [InlineData("DEMO", "admin@demo.local", "wrong-password1")]
    [InlineData("DEMO", "nobody@demo.local", PlatformFactory.AdminPassword)]
    [InlineData("NOPE", "admin@demo.local", PlatformFactory.AdminPassword)]
    public async Task Login_failures_all_return_the_same_401(string tenant, string email, string password)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(tenant, email, password));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Invalid sign-in details.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Account_locks_after_five_wrong_passwords()
    {
        await factory.CreateTenantAsync("LOCK", "lock@lock.local");
        var client = factory.CreateClient();
        for (var i = 0; i < 5; i++)
        {
            await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("LOCK", "lock@lock.local", "wrong-password1"));
        }

        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("LOCK", "lock@lock.local", PlatformFactory.AdminPassword));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Protected_endpoints_reject_anonymous_calls()
    {
        var response = await factory.CreateClient().GetAsync("/api/v1/companies");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_reuse_revokes_the_session()
    {
        var client = factory.CreateClient();
        var first = await factory.LoginAsync();

        var rotated = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(first.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var second = (await rotated.Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);

        var reuse = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(first.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        var afterReuse = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(second.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var client = factory.CreateClient();
        var auth = await factory.LoginAsync();

        await client.PostAsJsonAsync("/api/v1/auth/logout", new RefreshRequest(auth.RefreshToken));
        var response = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(auth.RefreshToken));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
