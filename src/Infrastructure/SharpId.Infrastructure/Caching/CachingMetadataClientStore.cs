using SharpId.Application.Abstractions.Caching;
using SharpId.Application.Abstractions.ClientMetadata;

namespace SharpId.Infrastructure.Caching;

/// <summary>Drops the cached client after every save; reads never come from the cache, since freshness decides who may sign in.</summary>
internal sealed class CachingMetadataClientStore(IMetadataClientStore inner, ICacheService cache) : IMetadataClientStore
{
    public Task<StoredMetadataClient?> FindAsync(string clientId, CancellationToken cancellationToken = default) =>
        inner.FindAsync(clientId, cancellationToken);

    public async Task<MetadataClientSaveResult> SaveAsync(
        string clientId, StoredMetadataClient client, bool mayCreate, CancellationToken cancellationToken = default)
    {
        var result = await inner.SaveAsync(clientId, client, mayCreate, cancellationToken);
        await cache.RemoveAsync(CacheKeys.Client(clientId), cancellationToken);

        return result;
    }

    // The cached name and consent type are the same for an invalid client.
    public Task InvalidateAsync(string clientId, DateTimeOffset checkedAt, CancellationToken cancellationToken = default) =>
        inner.InvalidateAsync(clientId, checkedAt, cancellationToken);
}
