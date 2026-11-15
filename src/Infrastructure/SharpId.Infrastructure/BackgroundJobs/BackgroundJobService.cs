using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>Runs one job whenever it is due and this replica wins its lease, renewing the lease while the job runs.</summary>
internal sealed class BackgroundJobService(
    IBackgroundJob job,
    JobLeases leases,
    ServerKeyRing ring,
    BackgroundJobTimings timings,
    TimeProvider timeProvider,
    ILogger<BackgroundJobService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // The key ring loads only after the database answers, which spares jobs a burst of failures at startup.
            await ring.WhenLoaded.WaitAsync(stoppingToken);
            await Task.Delay(Jitter(), timeProvider, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                await TryRunAsync(stoppingToken);
                await Task.Delay(timings.PollInterval + Jitter(), timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task TryRunAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (!await leases.TryAcquireAsync(job.Name, stoppingToken))
            {
                return;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Checking the lease of background job {Job} failed", job.Name);

            return;
        }

        await RunHeldAsync(stoppingToken);
    }

    private async Task RunHeldAsync(CancellationToken stoppingToken)
    {
        using var running = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var lost = new StrongBox<bool>();
        var renewing = RenewWhileRunningAsync(running, lost);
        var started = Stopwatch.GetTimestamp();
        bool succeeded;

        try
        {
            await job.RunAsync(running.Token);
            succeeded = true;
            logger.LogInformation("Background job {Job} finished in {Elapsed}", job.Name, Stopwatch.GetElapsedTime(started));
        }
        catch (OperationCanceledException) when (running.IsCancellationRequested)
        {
            await running.CancelAsync();
            await renewing;

            if (lost.Value)
            {
                logger.LogWarning("Background job {Job} stopped because this replica lost its lease", job.Name);
            }
            else
            {
                // Host shutdown: give the lease back so another replica runs the job without waiting for the lock to expire.
                await GiveBackAsync(() => leases.TryReleaseAsync(job.Name, CancellationToken.None));
            }

            return;
        }
        catch (Exception exception)
        {
            succeeded = false;
            logger.LogWarning(exception, "Background job {Job} failed; it runs again in {RetryDelay}", job.Name, timings.RetryDelay);
        }

        await running.CancelAsync();
        await renewing;

        if (!lost.Value)
        {
            await GiveBackAsync(() => leases.TryCompleteAsync(
                job.Name, succeeded ? job.Interval : timings.RetryDelay, stoppingToken));
        }
    }

    private async Task RenewWhileRunningAsync(CancellationTokenSource running, StrongBox<bool> lost)
    {
        var lockedUntil = timeProvider.GetUtcNow() + timings.LockDuration;

        while (true)
        {
            try
            {
                await Task.Delay(timings.RenewInterval, timeProvider, running.Token);

                if (await leases.TryRenewAsync(job.Name, running.Token))
                {
                    lockedUntil = timeProvider.GetUtcNow() + timings.LockDuration;
                    continue;
                }

                lost.Value = true;
            }
            catch (OperationCanceledException) when (running.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // A brief database outage is survivable while the lock still holds.
                logger.LogWarning(exception, "Renewing the lease of background job {Job} failed", job.Name);
                lost.Value = timeProvider.GetUtcNow() >= lockedUntil;
            }

            if (lost.Value)
            {
                await running.CancelAsync();

                return;
            }
        }
    }

    private async Task GiveBackAsync(Func<Task<bool>> giveBack)
    {
        try
        {
            if (!await giveBack())
            {
                logger.LogWarning("Background job {Job} no longer held its lease when giving it back", job.Name);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The lock expires on its own, so another replica takes over after LockDuration.
            logger.LogWarning(exception, "Giving back the lease of background job {Job} failed", job.Name);
        }
    }

    private TimeSpan Jitter() => timings.PollJitter * Random.Shared.NextDouble();
}
