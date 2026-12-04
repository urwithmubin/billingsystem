using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Auth.Endpoints;
using Platform.Modules.Auth.Services;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Auth;

public sealed class AuthModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.Section))
            .Validate(o => o.SigningKey.Length >= 32, "Jwt:SigningKey must be at least 32 characters.")
            .ValidateOnStart();
        services.Configure<LockoutOptions>(configuration.GetSection(LockoutOptions.Section));
        services.AddSingleton<TokenService>();
        services.AddSingleton<PasswordService>();
        services.AddSingleton<MfaService>();
        services.AddScoped<IAccessControl, AccessControl>();
        services.AddScoped<TenantProvisioner>();
        services.AddScoped<PlatformAdminSeeder>();
        services.AddScoped<Platform.SharedKernel.Notifications.IApproverDirectory, ApproverDirectory>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        AuthEndpoints.Map(api);
        UserAdminEndpoints.Map(api);
        AccountEndpoints.Map(api);
        PlatformAdminEndpoints.Map(api);
        Onboarding.OnboardingEndpoints.Map(api);
    }
}
