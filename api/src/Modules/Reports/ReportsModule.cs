using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Reports.Endpoints;
using Platform.Modules.Reports.Services;
using Platform.SharedKernel.Modules;

namespace Platform.Modules.Reports;

public sealed class ReportsModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration) => services.AddScoped<ProjectFinance>();

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        ReportEndpoints.Map(api);
        DashboardEndpoints.Map(api);
    }
}
