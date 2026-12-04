using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Masters.Services;
using Platform.SharedKernel.Modules;

namespace Platform.Modules.Masters;

public sealed class MastersModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<TaxCalculator>();
        services.AddScoped<UomConverter>();
        services.AddScoped<ITenantSeed, MastersTenantSeed>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api) => MasterEndpoints.Map(api);
}
