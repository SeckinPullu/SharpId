using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Loads the server keys at startup, retrying while the database is not ready, and refreshes them every hour.</summary>
internal sealed class ServerKeyLoader(
    ServerKeyRefresher refresher,
    ServerKeyRing ring,
    TimeProvider timeProvider,
    ILogger<ServerKeyLoader> logger) : IHostedService, IDisposable
{
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>Well inside the publication window, so every replica publishes a new signing key long before it signs.</summary>
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);

    private readonly CancellationTokenSource _stopping = new();
    private Task? _running;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Runs after the migration service, so the first attempt usually succeeds before requests arrive.
        await TryLoadAsync(attempt: 1, cancellationToken);

        _running = RunAsync(_stopping.Token);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();

        if (_running is not null)
        {
            await _running.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    // Cancels without disposing, like BackgroundService: a second StopAsync may arrive after disposal.
    public void Dispose() => _stopping.Cancel();

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 2; !ring.IsLoaded; attempt++)
        {
            if (!await DelayAsync(RetryDelay, stoppingToken))
            {
                return;
            }

            await TryLoadAsync(attempt, stoppingToken);
        }

        while (await DelayAsync(RefreshInterval, stoppingToken))
        {
            await TryRefreshAsync(stoppingToken);
        }
    }

    private async Task TryLoadAsync(int attempt, CancellationToken cancellationToken)
    {
        try
        {
            await refresher.RefreshAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The database may be unreachable or still missing its migrations.
            logger.LogWarning(exception, "Loading server keys failed on attempt {Attempt}; SharpId answers 503 until it succeeds", attempt);
        }
    }

    private async Task TryRefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await refresher.RefreshAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Refreshing server keys failed; the keys already loaded stay in use");
        }
    }

    private async Task<bool> DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, timeProvider, cancellationToken);

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
