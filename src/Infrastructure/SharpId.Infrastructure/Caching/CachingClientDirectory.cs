using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Caching;

namespace SharpId.Infrastructure.Caching;

/// <summary>Caches the clients the authorize endpoint reads; unknown clients are not cached.</summary>
internal sealed class CachingClientDirectory(IClientDirectory inner, ICacheService cache) : IClientDirectory
{
    public static string KeyFor(string clientId) => "client:" + clientId;

    public Task<ClientInfo?> FindAsync(string clientId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientId);

        return cache.GetOrCreateAsync(KeyFor(clientId), token => inner.FindAsync(clientId, token), cancellationToken);
    }
}
