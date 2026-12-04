using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Core.Endpoints;
using Platform.Modules.Core.Numbering;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Modules;

namespace Platform.Modules.Core;

public sealed class CoreModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<INumberGenerator, NumberGenerator>();
        services.AddScoped<Services.DocumentPeriods>();
        services.AddSingleton<Attachments.IFileStore, Attachments.LocalFileStore>();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        CoreEndpoints.Map(api);
        PlatformEndpoints.Map(api);
        Attachments.AttachmentEndpoints.Map(api);
    }
}
