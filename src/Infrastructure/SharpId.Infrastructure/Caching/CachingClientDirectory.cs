using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Caching;

namespace SharpId.Infrastructure.Caching;

/// <summary>Caches the clients the authorize endpoint reads; unknown clients are not cached.</summary>
internal sealed class CachingClientDirectory(IClientDirectory inner, ICacheService cache) : IClientDirectory
{
    public Task<ClientInfo?> FindAsync(string clientId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientId);

        return cache.GetOrCreateAsync(CacheKeys.Client(clientId), token => inner.FindAsync(clientId, token), cancellationToken);
    }
}
