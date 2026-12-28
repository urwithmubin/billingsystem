using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Core.Attachments;
using Platform.Modules.Finance.Endpoints;
using Platform.Modules.Finance.Services;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Finance;

public sealed class FinanceModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ChartOfAccounts>();
        services.AddScoped<Books>();
        services.AddScoped<FinancialStatements>();
        services.AddScoped<VoucherService>();
        services.AddAttachmentRule(VoucherService.AuditEntity, [Permissions.Finance.View, Permissions.Finance.VouchersManage], [Permissions.Finance.VouchersManage]);
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        AccountEndpoints.Map(api);
        VoucherEndpoints.Map(api);
        BooksEndpoints.Map(api);
        ReconciliationEndpoints.Map(api);
        YearEndpoints.Map(api);
    }
}
