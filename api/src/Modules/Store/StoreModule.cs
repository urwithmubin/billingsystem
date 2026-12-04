using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Store.Endpoints;
using Platform.Modules.Store.Services;
using Platform.SharedKernel.Modules;

namespace Platform.Modules.Store;

public sealed class StoreModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<StockLedger>();
        services.AddScoped<StockDocumentService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api) => StoreEndpoints.Map(api);
}
