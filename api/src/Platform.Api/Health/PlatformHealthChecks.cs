using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Platform.SharedKernel.Jobs;
using Platform.SharedKernel.Persistence;

namespace Platform.Api.Health;

/// <summary>
/// Liveness and readiness (operations runbook in docs/operations.md):
/// <c>/health/live</c> answers while the process runs; <c>/health/ready</c> (and <c>/health</c>) checks the database,
/// pending migrations, file storage and the background jobs. Unhealthy is 503; Degraded still answers 200 so a load
/// balancer keeps the instance while the details show what needs a look.
/// </summary>
public static class PlatformHealthChecks
{
    public static IServiceCollection AddPlatformHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
            .AddCheck<StorageHealthCheck>("storage", tags: ["ready"])
            .AddCheck<JobsHealthCheck>("jobs", tags: ["ready"]);
        return services;
    }

    public static void MapPlatformHealthChecks(this IEndpointRouteBuilder app)
    {
        var ready = new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready"), ResponseWriter = WriteAsync };
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false, ResponseWriter = WriteAsync }).AllowAnonymous();
        app.MapHealthChecks("/health/ready", ready).AllowAnonymous();
        app.MapHealthChecks("/health", ready).AllowAnonymous();
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static Task WriteAsync(HttpContext http, HealthReport report)
    {
        http.Response.ContentType = "application/json";
        http.Response.Headers.CacheControl = "no-store";
        return http.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            status = report.Status.ToString(),
            durationMs = (int)report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.ToDictionary(e => e.Key, e => new { status = e.Value.Status.ToString(), description = e.Value.Description, data = e.Value.Data }),
        }, Json));
    }
}

internal sealed class DatabaseHealthCheck(PlatformDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            if (!await db.Database.CanConnectAsync(ct)) return HealthCheckResult.Unhealthy("Cannot connect to PostgreSQL.");
            var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
            return pending.Count == 0
                ? HealthCheckResult.Healthy("Connected; schema up to date.")
                : HealthCheckResult.Degraded($"{pending.Count} migration(s) not applied: {string.Join(", ", pending.Take(3))}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Database check failed.", ex);
        }
    }
}

/// <summary>The attachment folder must exist and be writable.</summary>
internal sealed class StorageHealthCheck(IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        // Same default as the attachment store.
        var path = configuration["Storage:Path"] ?? Path.Combine(AppContext.BaseDirectory, "data", "files");
        try
        {
            Directory.CreateDirectory(path);
            var probe = Path.Combine(path, $".health-{Guid.NewGuid():N}");
            await File.WriteAllTextAsync(probe, "ok", ct);
            File.Delete(probe);
            return HealthCheckResult.Healthy("File storage writable.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return HealthCheckResult.Unhealthy("File storage is not writable.", ex);
        }
    }
}

/// <summary>
/// Degraded when a job has failed three passes in a row or has not completed a pass for three intervals.
/// Jobs that are switched off in configuration do not report and are not checked.
/// </summary>
internal sealed class JobsHealthCheck(JobMonitor monitor, TimeProvider clock) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var problems = new List<string>();
        var data = new Dictionary<string, object>();
        foreach (var job in monitor.All)
        {
            data[job.Name] = new { lastSuccessAt = job.LastSuccessAt, failures = job.ConsecutiveFailures, skipped = job.LastPassSkipped };
            var since = job.LastSuccessAt ?? job.StartedAt;
            var allowed = job.Interval * 3 + TimeSpan.FromMinutes(2);
            if (job.ConsecutiveFailures >= 3) problems.Add($"{job.Name} failed {job.ConsecutiveFailures} times in a row");
            else if (job.Interval > TimeSpan.Zero && now - since > allowed) problems.Add($"{job.Name} has not completed a pass since {since:u}");
        }

        return Task.FromResult(problems.Count == 0
            ? HealthCheckResult.Healthy($"{data.Count} background job(s) running.", data)
            : HealthCheckResult.Degraded(string.Join("; ", problems) + ".", data: data));
    }
}
