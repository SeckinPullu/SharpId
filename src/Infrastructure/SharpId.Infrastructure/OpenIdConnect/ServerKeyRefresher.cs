using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using OpenIddict.Validation;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Reads the server keys, creates any that must exist now, and swaps them into the key ring and OpenIddict.</summary>
internal sealed class ServerKeyRefresher(
    IServiceScopeFactory scopeFactory,
    ServerKeyRing ring,
    SigningCertificates certificates,
    IOptionsMonitorCache<OpenIddictServerOptions> openIddictOptions,
    IOptionsMonitorCache<OpenIddictValidationOptions> validationOptions,
    TimeProvider timeProvider,
    ILogger<ServerKeyRefresher> logger)
{
    private readonly SemaphoreSlim _refreshing = new(1, 1);

    // Keeps parsed credentials across refreshes, so an hourly refresh imports no key that is already in memory.
    private readonly ConcurrentDictionary<Guid, object> _parsed = new();

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await _refreshing.WaitAsync(cancellationToken);

        try
        {
            var keys = await ReadAsync(cancellationToken);
            var missing = PurposesManaged().Where(purpose => ServerKeySchedule.NeedsImmediateKey(keys, purpose, timeProvider.GetUtcNow())).ToList();

            if (missing.Count > 0)
            {
                await CreateAsync(keys, missing, cancellationToken);
                keys = await ReadAsync(cancellationToken);
            }

            Load(keys);
        }
        finally
        {
            _refreshing.Release();
        }
    }

    /// <summary>The purposes kept in the database; a mounted certificate takes signing over.</summary>
    public IReadOnlyList<ServerKeyPurpose> PurposesManaged() =>
        certificates.IsConfigured ? [ServerKeyPurpose.Encryption] : [ServerKeyPurpose.Signing, ServerKeyPurpose.Encryption];

    private void Load(IReadOnlyList<ServerKey> keys)
    {
        var now = timeProvider.GetUtcNow();
        var signing = certificates.IsConfigured
            ? certificates.Credentials
            : [.. ServerKeySchedule.InUseOrder(keys, ServerKeyPurpose.Signing, now).Select(key => Parsed(key, ServerKeyMaterial.ToSigningCredentials))];
        var encrypting = ServerKeySchedule.InUseOrder(keys, ServerKeyPurpose.Encryption, now)
            .Select(key => Parsed(key, ServerKeyMaterial.ToEncryptingCredentials))
            .ToList();

        foreach (var removed in _parsed.Keys.Except(keys.Select(key => key.Id)))
        {
            _parsed.TryRemove(removed, out _);
        }

        if (!ring.Load(signing, encrypting))
        {
            return;
        }

        // OpenIddict reads its options per request, so dropping the cached ones makes the next request use the new keys.
        // Validation copies the server's keys when its options are built, so it is rebuilt after the server's.
        openIddictOptions.TryRemove(Options.DefaultName);
        validationOptions.TryRemove(Options.DefaultName);
        logger.LogInformation(
            "Server keys loaded; signing with {SigningKeyId} and encrypting with {EncryptionKeyId}",
            signing[0].Key.KeyId,
            encrypting[0].Key.KeyId);
    }

    private TCredentials Parsed<TCredentials>(ServerKey key, Func<ServerKey, TCredentials> parse)
        where TCredentials : class =>
        (TCredentials)_parsed.GetOrAdd(key.Id, _ => parse(key));

    private async Task<IReadOnlyList<ServerKey>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<IServerKeyRepository>().ListAsync(cancellationToken);
    }

    private async Task CreateAsync(
        IReadOnlyList<ServerKey> existing, IReadOnlyList<ServerKeyPurpose> purposes, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IServerKeyRepository>();

        foreach (var purpose in purposes)
        {
            await repository.AddAsync(ServerKeySchedule.NextKey(existing, purpose), cancellationToken);
        }

        try
        {
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);
            logger.LogInformation("Created server keys for {Purposes}, used at once", string.Join(", ", purposes));
        }
        // Another replica created them first; reading again picks up its keys.
        catch (UniqueConstraintViolationException)
        {
            logger.LogInformation("Another replica created the missing server keys first");
        }
    }
}
