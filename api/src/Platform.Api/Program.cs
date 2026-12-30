using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Platform.Api.Health;
using Platform.Api.Infrastructure;
using Platform.Modules.Auth;
using Platform.Modules.Auth.Services;
using Platform.Modules.Core;
using Platform.Modules.Masters;
using Platform.Modules.People;
using Platform.Modules.Expenses;
using Platform.Modules.Finance;
using Platform.Modules.Reports;
using Platform.Modules.Store;
using Platform.Modules.Sales;
using Platform.Modules.Workflow;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, logger) => logger.ReadFrom.Configuration(context.Configuration).Enrich.FromLogContext().WriteTo.Console());

// Modules register in dependency order.
IModule[] modules = [new CoreModule(), new AuthModule(), new MastersModule(), new StoreModule(), new WorkflowModule(), new SalesModule(), new PeopleModule(), new ExpensesModule(), new FinanceModule(), new ReportsModule()];
var catalog = new ModuleCatalog(modules);
builder.Services.AddSingleton(catalog);
foreach (var module in modules)
{
    module.AddServices(builder.Services, builder.Configuration);
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Platform.SharedKernel.Jobs.JobMonitor>();
builder.Services.AddPlatformHealthChecks();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, HttpTenantContext>();
builder.Services.AddScoped<TenantConnectionInterceptor>();
builder.Services.AddSingleton<QueryCounter>();
builder.Services.AddScoped<IAuditLog, AuditLog>();

var connectionString = builder.Configuration.GetConnectionString("Platform")
    ?? throw new InvalidOperationException("ConnectionStrings:Platform is not configured.");
builder.Services.AddDbContext<PlatformDbContext>((sp, options) => options
    .UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(typeof(Program).Assembly.GetName().Name).MigrationsHistoryTable("__ef_migrations", "system"))
    .UseSnakeCaseNamingConvention()
    .AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>(), sp.GetRequiredService<QueryCounter>()));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
    {
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Value.Issuer,
            ValidAudience = jwt.Value.Audience,
            IssuerSigningKey = TokenService.CreateKey(jwt.Value.SigningKey),
            ValidateIssuerSigningKey = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "name",
        };
    });

// Secure by default: every endpoint needs a signed-in user with a tenant unless it opts out with AllowAnonymous.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim(PlatformClaims.TenantId).Build());

var authPermitsPerMinute = builder.Configuration.GetValue("RateLimiting:AuthPermitsPerMinute", 10);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermitsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("auth-refresh", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermitsPerMinute * 6, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DatabaseExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()));
builder.Services.AddScoped<DevelopmentSeeder>();

var app = builder.Build();

app.UseQueryDiagnostics();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseRequestConnection();

app.MapOpenApi().AllowAnonymous();
app.MapPlatformHealthChecks();

var api = app.MapGroup("/api/v1").AddEndpointFilter<Platform.Modules.Core.Subscriptions.SubscriptionFilter>();
foreach (var module in modules)
{
    module.MapEndpoints(api);
}

await app.Services.InitializeDatabaseAsync(app.Configuration);
await app.RunAsync();

public partial class Program;
