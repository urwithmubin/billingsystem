using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Modules.People.Endpoints;
using Platform.Modules.People.Services;
using Platform.SharedKernel.Modules;

namespace Platform.Modules.People;

public sealed class PeopleModule : IModule
{
    public void AddServices(IServiceCollection services, IConfiguration configuration) => services.AddScoped<EmployeeCostCalculator>();

    public void MapEndpoints(IEndpointRouteBuilder api) => PeopleEndpoints.Map(api);
}
