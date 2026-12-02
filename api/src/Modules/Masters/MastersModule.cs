using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Masters.Endpoints;
using Platform.Modules.Masters.Services;
using Platform.Modules.Core.Attachments;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Masters;

public sealed class MastersModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<TaxCalculator>();
        services.AddScoped<UomConverter>();
        services.AddScoped<ITenantSeed, MastersTenantSeed>();
        services.AddAttachmentRule("Vendor", [Permissions.Masters.View, Permissions.Masters.Manage], [Permissions.Masters.Manage]);
        services.AddAttachmentRule("Customer", [Permissions.Masters.View, Permissions.Masters.Manage], [Permissions.Masters.Manage]);
    }

    public void MapEndpoints(IEndpointRouteBuilder api) => MasterEndpoints.Map(api);
}
