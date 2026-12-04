using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.SharedKernel.Persistence;

namespace Platform.SharedKernel.Jobs;

public sealed record JobStatus(
    string Name, TimeSpan Interval, DateTimeOffset StartedAt, DateTimeOffset? LastRunAt, DateTimeOffset? LastSuccessAt, DateTimeOffset? LastFailureAt,
    int ConsecutiveFailures, bool LastPassSkipped);

/// <summary>What each background job last did, for the readiness check and the logs.</summary>
public sealed class JobMonitor(TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, JobStatus> jobs = new();

    public IReadOnlyCollection<JobStatus> All => [.. jobs.Values.OrderBy(j => j.Name)];

    public void Started(string name, TimeSpan interval) =>
        jobs[name] = new JobStatus(name, interval, clock.GetUtcNow(), null, null, null, 0, false);

    public void Succeeded(string name, bool skipped = false) => Update(name, j => j with
    {
        LastRunAt = clock.GetUtcNow(), LastSuccessAt = clock.GetUtcNow(), ConsecutiveFailures = 0, LastPassSkipped = skipped,
    });

    public void Failed(string name) => Update(name, j => j with
    {
        LastRunAt = clock.GetUtcNow(), LastFailureAt = clock.GetUtcNow(), ConsecutiveFailures = j.ConsecutiveFailures + 1, LastPassSkipped = false,
    });

    private void Update(string name, Func<JobStatus, JobStatus> change) =>
        jobs.AddOrUpdate(name, _ => change(new JobStatus(name, TimeSpan.Zero, clock.GetUtcNow(), null, null, null, 0, false)), (_, j) => change(j));
}

/// <summary>
/// The polling loop shared by the background jobs: waits <c>firstDelay</c>, then runs a pass every <c>interval</c>,
/// logging and recording failures without stopping. With <c>exclusive</c>, a pass takes a PostgreSQL advisory lock
/// named after the job first, so when several API instances run, only one does the pass and the others skip it.
/// </summary>
public static class JobLoop
{
    public static async Task RunAsync(IServiceProvider services, string name, TimeSpan firstDelay, TimeSpan interval, bool exclusive,
        Func<CancellationToken, Task> pass, ILogger logger, CancellationToken stoppingToken)
    {
        var monitor = services.GetRequiredService<JobMonitor>();
        monitor.Started(name, interval);
        try
        {
            await Task.Delay(firstDelay, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var ran = exclusive ? await ExclusiveAsync(services, name, pass, stoppingToken) : await RunPass(pass, stoppingToken);
                    monitor.Succeeded(name, skipped: !ran);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    monitor.Failed(name);
                    logger.LogWarning(ex, "Background job {Job} pass failed.", name);
                }

                await Task.Delay(interval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private static async Task<bool> RunPass(Func<CancellationToken, Task> pass, CancellationToken ct)
    {
        await pass(ct);
        return true;
    }

    /// <summary>Runs <paramref name="pass"/> only if this instance gets the job's advisory lock; returns false when another instance holds it.</summary>
    public static async Task<bool> ExclusiveAsync(IServiceProvider services, string name, Func<CancellationToken, Task> pass, CancellationToken ct)
    {
        using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var key = $"job:{name}";
            var locked = await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock(hashtext({key})) AS \"Value\"").SingleAsync(ct);
            if (!locked) return false;
            try
            {
                await pass(ct);
                return true;
            }
            finally
            {
                await db.Database.SqlQuery<bool>($"SELECT pg_advisory_unlock(hashtext({key})) AS \"Value\"").SingleAsync(CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
