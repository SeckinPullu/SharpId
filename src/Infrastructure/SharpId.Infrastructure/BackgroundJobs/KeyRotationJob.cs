using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Options;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>Creates the successors of ageing server keys, deletes keys retired long enough, and reloads the key ring.</summary>
internal sealed class KeyRotationJob(
    IServiceScopeFactory scopeFactory,
    ServerKeyRefresher refresher,
    IOptions<TokenOptions> tokens,
    TimeProvider timeProvider,
    ILogger<KeyRotationJob> logger) : IBackgroundJob
{
    public const string JobName = "key-rotation";

    public string Name => JobName;

    public TimeSpan Interval => TimeSpan.FromDays(1);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await RotateAsync(cancellationToken);

        // Other replicas pick the change up at their next hourly refresh.
        await refresher.RefreshAsync(cancellationToken);
    }

    private async Task RotateAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IServerKeyRepository>();
        var keys = await repository.ListAsync(cancellationToken);
        var schedule = ServerKeySchedule.ForRefreshTokenLifetime(tokens.Value.RefreshTokenLifetime);
        var now = timeProvider.GetUtcNow();
        var changed = false;

        foreach (var purpose in refresher.PurposesManaged())
        {
            if (ServerKeySchedule.NeedsSuccessor(keys, purpose, now))
            {
                var successor = ServerKeyMaterial.Generate(purpose, ServerKeyRefresher.NextGeneration(keys, purpose));
                await repository.AddAsync(successor, cancellationToken);
                logger.LogInformation("Created {Purpose} key generation {Generation}", purpose, successor.Generation);
                changed = true;
            }

            foreach (var expired in schedule.Expired(keys, purpose, now))
            {
                repository.Remove(expired);
                logger.LogInformation("Deleting retired {Purpose} key generation {Generation}", purpose, expired.Generation);
                changed = true;
            }
        }

        if (changed)
        {
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
        }
    }
}
