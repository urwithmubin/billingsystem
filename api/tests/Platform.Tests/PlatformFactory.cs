using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Auth.Services;

namespace Platform.Tests;

/// <summary>
/// Runs the real API against a throw-away PostgreSQL database (row-level security needs real PostgreSQL).
/// Set TEST_DATABASE_URL to a server where the user may create databases; the default matches docker-compose.
/// </summary>
public sealed class PlatformFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminPassword = "Test@123456";

    private static readonly string ServerConnection =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL")
        ?? "Host=localhost;Port=5432;Database=postgres;Username=billing;Password=billing";

    private readonly string databaseName = $"billing_test_{Guid.NewGuid():N}";

    private string ConnectionString => new NpgsqlConnectionStringBuilder(ServerConnection) { Database = databaseName }.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Platform", ConnectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Database:SeedDemoData", "true");
        builder.UseSetting("Seed:AdminEmail", "admin@demo.local");
        builder.UseSetting("Seed:AdminPassword", AdminPassword);
        builder.UseSetting("Jwt:SigningKey", "test-signing-key-0123456789-0123456789-abcdef");
        builder.UseSetting("RateLimiting:AuthPermitsPerMinute", "1000");
        builder.UseSetting("Platform:AdminEmail", "root@platform.local");
        builder.UseSetting("Platform:AdminPassword", AdminPassword);
        builder.UseSetting("Email:PollSeconds", "1");
        builder.UseSetting("Email:AllowPrivateHosts", "true");
        builder.UseSetting("WhatsApp:ApiUrl", FakeWhatsApp.Url);
        builder.UseSetting("Diagnostics:QueryHeaders", "true");
        builder.UseSetting("Storage:Path", Path.Combine(Path.GetTempPath(), "platform-tests-files"));
    }

    public async Task InitializeAsync()
    {
        await using var connection = new NpgsqlConnection(ServerConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE {databaseName}", connection);
        await command.ExecuteNonQueryAsync();
        _ = Server; // starts the host: migrates and seeds
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(ServerConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS {databaseName} WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }

    public NpgsqlConnection OpenRawConnection()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        return connection;
    }

    /// <summary>Creates another tenant with its own admin through the same provisioning code the product uses.</summary>
    public async Task<string> CreateTenantAsync(string code, string adminEmail)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TenantProvisioner>().ProvisionAsync(code, $"{code} Ltd", adminEmail, "Admin", AdminPassword, CancellationToken.None);
        return code;
    }

    public async Task<AuthResponse> LoginAsync(string tenantCode = "DEMO", string email = "admin@demo.local", string password = AdminPassword)
    {
        var response = await CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(tenantCode, email, password));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    public async Task<HttpClient> CreateSignedInClientAsync(string tenantCode = "DEMO", string email = "admin@demo.local", string password = AdminPassword)
    {
        var auth = await LoginAsync(tenantCode, email, password);
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<PlatformFactory>
{
    public const string Name = "api";
}
