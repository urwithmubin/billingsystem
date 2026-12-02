using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Store.Endpoints;
using Platform.Modules.Store.Services;
using Platform.Modules.Core.Attachments;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Store;

public sealed class StoreModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<StockLedger>();
        services.AddScoped<StockDocumentService>();
        services.AddAttachmentRule("StockDocument", [Permissions.Store.View, Permissions.Store.Manage], [Permissions.Store.Manage]);
    }

    public void MapEndpoints(IEndpointRouteBuilder api) => StoreEndpoints.Map(api);
}
