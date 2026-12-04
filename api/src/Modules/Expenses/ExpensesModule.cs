using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Core.Attachments;
using Platform.Modules.Expenses.Endpoints;
using Platform.Modules.Expenses.Services;
using Platform.SharedKernel.Modules;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Expenses;

public sealed class ExpensesModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ClaimService>();
        services.AddScoped<Platform.SharedKernel.Modules.ITenantSeed, ExpensesTenantSeed>();
        string[] readers = [Permissions.Expenses.View, Permissions.Expenses.Manage, Permissions.Expenses.Approve, Permissions.Expenses.Pay];
        foreach (var entity in new[] { "Expense", "TravelRequest", "Advance", "Reimbursement" })
        {
            services.AddAttachmentRule(entity, readers, [Permissions.Expenses.Manage, Permissions.Expenses.Pay]);
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api) => ExpenseEndpoints.Map(api);
}
