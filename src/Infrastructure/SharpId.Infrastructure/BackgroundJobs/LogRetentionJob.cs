using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>Deletes stored log events older than the retention, also while database logging is off.</summary>
internal sealed class LogRetentionJob(
    IServiceScopeFactory scopeFactory,
    IOptions<LoggingOptions> options,
    TimeProvider timeProvider,
    ILogger<LogRetentionJob> logger) : IBackgroundJob
{
    public const string JobName = "log-retention";

    internal const int BatchSize = 1_000;

    public string Name => JobName;

    public TimeSpan Interval => TimeSpan.FromDays(1);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var cutoff = timeProvider.GetUtcNow() - TimeSpan.FromDays(options.Value.RetentionDays);
        var removed = 0L;
        int count;

        do
        {
            count = await RemoveBatchAsync(cutoff, cancellationToken);
            removed += count;
        }
        while (count == BatchSize);

        logger.LogInformation("Deleted {Count} log entries older than {Cutoff}", removed, cutoff);
    }

    // A scope per batch keeps the change tracker small however many rows there are.
    private async Task<int> RemoveBatchAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<ILogEntryRepository>();
        var entries = await repository.ListOlderThanAsync(cutoff, BatchSize, cancellationToken);

        if (entries.Count == 0)
        {
            return 0;
        }

        foreach (var entry in entries)
        {
            repository.Remove(entry);
        }

        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);

        return entries.Count;
    }
}
