using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Caching;

namespace SharpId.Infrastructure.Caching;

/// <summary>Caches the scopes the consent page reads; unknown scopes are not cached.</summary>
internal sealed class CachingScopeDirectory(IScopeDirectory inner, ICacheService cache) : IScopeDirectory
{
    public Task<ScopeInfo?> FindAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        return cache.GetOrCreateAsync(CacheKeys.Scope(name), token => inner.FindAsync(name, token), cancellationToken);
    }
}
