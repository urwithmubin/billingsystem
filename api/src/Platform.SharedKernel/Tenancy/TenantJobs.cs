using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Platform.SharedKernel.Persistence;

namespace Platform.SharedKernel.Tenancy;

/// <summary>Helpers for background jobs that work tenant by tenant under row-level security.</summary>
public static class TenantJobs
{
    public static async Task<List<Guid>> ActiveTenantsAsync(IServiceScopeFactory scopes, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Database
            .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM core.tenants WHERE status = 1").ToListAsync(ct);
    }

    /// <summary>Runs <paramref name="work"/> once per active tenant, each in its own DI scope with the tenant set.</summary>
    public static async Task<int> ForEachTenantAsync(IServiceScopeFactory scopes, Func<IServiceProvider, CancellationToken, Task<int>> work, CancellationToken ct)
    {
        var total = 0;
        foreach (var tenantId in await ActiveTenantsAsync(scopes, ct))
        {
            using var tenant = TenantScope.Begin(tenantId);
            using var scope = scopes.CreateScope();
            total += await work(scope.ServiceProvider, ct);
        }

        return total;
    }
}
