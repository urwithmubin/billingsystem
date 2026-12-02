using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.Workflow.Endpoints;
using Platform.Modules.Workflow.Services;
using Platform.SharedKernel.Modules;

namespace Platform.Modules.Workflow;

public sealed class WorkflowModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration) => services.AddScoped<ApprovalEngine>();

    public void MapEndpoints(IEndpointRouteBuilder api) => WorkflowEndpoints.Map(api);
}
