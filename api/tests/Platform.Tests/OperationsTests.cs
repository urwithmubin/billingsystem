using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.SharedKernel.Jobs;

namespace Platform.Tests;

public sealed class JobMonitorTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public void Advance(TimeSpan by) => Now += by;
    }

    [Fact]
    public void Tracks_successes_failures_and_skipped_passes()
    {
        var clock = new Clock(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
        var monitor = new JobMonitor(clock);
        monitor.Started("recurring-invoices", TimeSpan.FromMinutes(30));
        monitor.Failed("recurring-invoices");
        monitor.Failed("recurring-invoices");
        Assert.Equal(2, monitor.All.Single().ConsecutiveFailures);
        clock.Advance(TimeSpan.FromMinutes(1));
        monitor.Succeeded("recurring-invoices", skipped: true);
        var job = monitor.All.Single();
        Assert.Equal(0, job.ConsecutiveFailures);
        Assert.True(job.LastPassSkipped);
        Assert.Equal(clock.GetUtcNow(), job.LastSuccessAt);
    }
}

[Collection(ApiCollection.Name)]
public sealed class OperationsTests(PlatformFactory factory)
{
    [Fact]
    public async Task Liveness_and_readiness_report_each_check()
    {
        var client = factory.CreateClient();
        var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("Healthy", JsonDocument.Parse(await live.Content.ReadAsStringAsync()).RootElement.GetProperty("status").GetString());

        foreach (var path in new[] { "/health/ready", "/health" })
        {
            var ready = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            var checks = JsonDocument.Parse(await ready.Content.ReadAsStringAsync()).RootElement.GetProperty("checks");
            Assert.Equal("Healthy", checks.GetProperty("database").GetProperty("status").GetString());
            Assert.Equal("Healthy", checks.GetProperty("storage").GetProperty("status").GetString());
            Assert.True(checks.TryGetProperty("jobs", out _));
        }
    }

    [Fact]
    public async Task An_exclusive_pass_is_skipped_while_another_instance_holds_the_job_lock()
    {
        var ran = 0;
        Task Pass(CancellationToken _)
        {
            ran++;
            return Task.CompletedTask;
        }

        Assert.True(await JobLoop.ExclusiveAsync(factory.Services, "test-job", Pass, CancellationToken.None));

        // Another instance: a separate connection holding the same advisory lock.
        await using (var other = factory.OpenRawConnection())
        {
            await using (var cmd = new Npgsql.NpgsqlCommand("SELECT pg_advisory_lock(hashtext('job:test-job'))", other))
            {
                await cmd.ExecuteNonQueryAsync();
            }

            Assert.False(await JobLoop.ExclusiveAsync(factory.Services, "test-job", Pass, CancellationToken.None));
            await using var release = new Npgsql.NpgsqlCommand("SELECT pg_advisory_unlock(hashtext('job:test-job'))", other);
            await release.ExecuteNonQueryAsync();
        }

        // Once the other instance lets go, this one runs again.
        Assert.True(await JobLoop.ExclusiveAsync(factory.Services, "test-job", Pass, CancellationToken.None));
        Assert.Equal(2, ran);

        var monitor = factory.Services.GetRequiredService<JobMonitor>();
        Assert.Contains(monitor.All, j => j.Name == "email-dispatch");
    }
}
