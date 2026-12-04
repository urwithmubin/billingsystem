using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Reports.Accounting;
using Platform.Modules.Reports.Endpoints;
using Platform.Modules.Reports.Services;
using Platform.SharedKernel.Modules;

namespace Platform.Modules.Reports;

public sealed class ReportsModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ProjectFinance>();
        services.AddScoped<ReportRunner>();
        services.AddScoped<VoucherBuilder>();
        services.AddScoped<ReportScheduleService>();
        services.AddSingleton<ReportScheduleJob>();
        services.AddHostedService(sp => sp.GetRequiredService<ReportScheduleJob>());
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        ReportEndpoints.Map(api);
        DashboardEndpoints.Map(api);
        ScheduleEndpoints.Map(api);
        SavedViewEndpoints.Map(api);
        AccountingEndpoints.Map(api);
    }
}
