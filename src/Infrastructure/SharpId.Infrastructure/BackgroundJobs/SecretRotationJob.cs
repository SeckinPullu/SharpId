using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>Re-encrypts every stored encrypted value with the master secret's key, resuming from the cursor the rotation record keeps.</summary>
internal sealed class SecretRotationJob(
    IServiceScopeFactory scopeFactory,
    DerivedKeys keys,
    TimeProvider timeProvider,
    ILogger<SecretRotationJob> logger) : IBackgroundJob
{
    public const string JobName = "secret-rotation";

    internal const int BatchSize = 500;

    // A sign-in changing a user in the batch is another writer's progress; a few rereads get past it.
    internal const int MaxAttempts = 3;

    public string Name => JobName;

    public TimeSpan Interval => TimeSpan.FromHours(1);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!await PrepareAsync(cancellationToken))
        {
            return;
        }

        var target = keys.Current.HexId;
        var count = 0L;

        while (true)
        {
            var step = await RotateBatchAsync(cancellationToken);
            count += step.Count;

            if (step.EntityTypeFinished)
            {
                logger.LogInformation("Secret rotation re-encrypted {Count} {EntityType} records with key {KeyId}", count, step.EntityType, target);
                count = 0;
            }

            if (step.Completed)
            {
                logger.LogInformation(
                    "Secret rotation to key {KeyId} finished; Encryption__PreviousSecrets can now be removed", target);

                return;
            }
        }
    }

    // True when records are left to re-encrypt; a completed rotation for the current key reads one row and stops.
    private async Task<bool> PrepareAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var rotations = scope.ServiceProvider.GetRequiredService<ISecretRotationRepository>();
        var rotation = await rotations.FindAsync(cancellationToken);
        var target = keys.Current.HexId;
        var now = timeProvider.GetUtcNow();

        if (rotation is null)
        {
            // Without previous secrets everything was written with the current key, so a first run has nothing to scan.
            if (!keys.HasPrevious)
            {
                await rotations.AddAsync(SecretRotation.CreateCompleted(target, ConfiguredKeyIds(), now), cancellationToken);
                await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);

                return false;
            }

            await rotations.AddAsync(SecretRotation.Start(target, FirstEntityType(scope), now), cancellationToken);
        }
        // A previous key the completed rotation never saw may have written records, for example after swapping back to abort
        // before the job ran with the new secret; the secret removed after a normal end is simply no longer configured.
        else if (rotation.TargetKeyId != target || (rotation.IsCompleted && keys.All.Any(key => !rotation.Covers(key.HexId))))
        {
            rotation.Restart(target, FirstEntityType(scope), now);
        }
        else
        {
            return !rotation.IsCompleted;
        }

        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
        logger.LogInformation("Secret rotation to key {KeyId} started", target);

        return true;
    }

    // Each batch and the cursor past it are one save, so a failed run resumes where the last save left off.
    private async Task<Step> RotateBatchAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var rotation = await scope.ServiceProvider.GetRequiredService<ISecretRotationRepository>().FindAsync(cancellationToken)
                ?? throw new InvalidOperationException("The secret rotation record disappeared during the run.");

            if (rotation.TargetKeyId != keys.Current.HexId)
            {
                throw new InvalidOperationException(
                    $"Another replica moved the secret rotation to key {rotation.TargetKeyId} during the run.");
            }

            if (rotation.IsCompleted)
            {
                return new Step(string.Empty, 0, EntityTypeFinished: false, Completed: true);
            }

            var data = scope.ServiceProvider.GetRequiredService<IEncryptedDataRepository>();
            var types = data.EntityTypes;
            var index = IndexOf(types, rotation.EntityType);

            // An entity type a newer release no longer encrypts: walking every type again is safe, only slower.
            if (index < 0)
            {
                rotation.MoveTo(types[0]);
                index = 0;
            }

            var entityType = types[index];
            var batch = await ReencryptAsync(data, entityType, rotation.LastId, cancellationToken);
            var finished = batch.Count < BatchSize;

            if (!finished)
            {
                rotation.Advance(batch.LastId!.Value);
            }
            else if (index + 1 < types.Count)
            {
                rotation.MoveTo(types[index + 1]);
            }
            else
            {
                rotation.Complete(ConfiguredKeyIds(), timeProvider.GetUtcNow());
            }

            try
            {
                await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
            }
            catch (ConcurrencyConflictException) when (attempt < MaxAttempts)
            {
                logger.LogInformation("A {EntityType} record changed during secret rotation; reading the batch again", entityType);

                continue;
            }

            return new Step(entityType, batch.Count, finished, rotation.IsCompleted);
        }
    }

    private async Task<EncryptedBatch> ReencryptAsync(
        IEncryptedDataRepository data, string entityType, Guid? afterId, CancellationToken cancellationToken)
    {
        try
        {
            return await data.ReencryptBatchAsync(entityType, afterId, BatchSize, cancellationToken);
        }
        // The cursor stays put, so every later run stops at the same record until an operator restores a readable value.
        catch (UnreadableRecordException exception)
        {
            if (exception.Id is { } id)
            {
                logger.LogWarning("Secret rotation stopped: {EntityType} {Id} cannot be decrypted with the configured secrets", entityType, id);
            }
            else
            {
                logger.LogWarning(
                    "Secret rotation stopped: a {EntityType} record after {AfterId} cannot be decrypted with the configured secrets",
                    entityType,
                    afterId);
            }

            throw;
        }
    }

    private IEnumerable<string> ConfiguredKeyIds() => keys.All.Select(key => key.HexId);

    private static string FirstEntityType(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<IEncryptedDataRepository>().EntityTypes[0];

    private static int IndexOf(IReadOnlyList<string> types, string? entityType)
    {
        for (var index = 0; index < types.Count; index++)
        {
            if (types[index] == entityType)
            {
                return index;
            }
        }

        return -1;
    }

    private sealed record Step(string EntityType, int Count, bool EntityTypeFinished, bool Completed);
}
