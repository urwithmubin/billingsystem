using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Workflow.Services;

/// <summary>
/// Every few minutes, escalates approvals that have waited longer than their level allows, tenant by tenant
/// (each in its own scope so row-level security applies). <c>Workflow:EscalationEnabled</c> turns it off;
/// <c>Workflow:EscalationPollMinutes</c> sets the interval.
/// </summary>
public sealed class ApprovalEscalationService(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ApprovalEscalationService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Workflow:EscalationEnabled", true)) return;
        var interval = TimeSpan.FromMinutes(Math.Max(1, configuration.GetValue("Workflow:EscalationPollMinutes", 5)));
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Approval escalation pass failed.");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }

    /// <summary>One pass over every active tenant. Returns how many approvals were escalated.</summary>
    public Task<int> RunOnceAsync(CancellationToken ct) => TenantJobs.ForEachTenantAsync(scopes, async (services, token) =>
    {
        var count = await services.GetRequiredService<ApprovalEngine>().EscalateDueAsync(token);
        if (count > 0)
        {
            await services.GetRequiredService<PlatformDbContext>().SaveChangesAsync(token);
            logger.LogInformation("Escalated {Count} approvals.", count);
        }

        return count;
    }, ct);
}
