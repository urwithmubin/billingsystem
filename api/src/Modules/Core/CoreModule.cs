using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Core.Endpoints;
using Platform.SharedKernel.Modules;

namespace Platform.Modules.Core;

public sealed class CoreModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public void MapEndpoints(IEndpointRouteBuilder api) => CoreEndpoints.Map(api);
}
