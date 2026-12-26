using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Caching;
using SharpId.Application.Common;
using SharpId.Application.Scopes;

namespace SharpId.Infrastructure.Caching;

/// <summary>Drops the cached scope after every write, so no write path can forget it.</summary>
internal sealed class CachingScopeRegistry(IScopeRegistry inner, ICacheService cache) : IScopeRegistry
{
    public Task<ScopeDto?> FindAsync(string name, CancellationToken cancellationToken = default) =>
        inner.FindAsync(name, cancellationToken);

    public Task<Page<ScopeDto>> ListAsync(PageRequest page, CancellationToken cancellationToken = default) =>
        inner.ListAsync(page, cancellationToken);

    public Task<IReadOnlyList<ScopeDto>> FindManyAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) =>
        inner.FindManyAsync(names, cancellationToken);

    public Task<bool> HasResourceAsync(string resource, CancellationToken cancellationToken = default) =>
        inner.HasResourceAsync(resource, cancellationToken);

    public Task<bool> TryCreateAsync(ScopeDto scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return WriteAsync(scope.Name, () => inner.TryCreateAsync(scope, cancellationToken), cancellationToken);
    }

    public Task<bool> UpdateAsync(ScopeDto scope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return WriteAsync(scope.Name, () => inner.UpdateAsync(scope, cancellationToken), cancellationToken);
    }

    public Task<bool> DeleteAsync(string name, CancellationToken cancellationToken = default) =>
        WriteAsync(name, () => inner.DeleteAsync(name, cancellationToken), cancellationToken);

    // Removal follows the saved write. A read that began before it can still cache the old scope, which then lives out its entry lifetime.
    private async Task<bool> WriteAsync(string name, Func<Task<bool>> write, CancellationToken cancellationToken)
    {
        var result = await write();
        await cache.RemoveAsync(CacheKeys.Scope(name), cancellationToken);

        return result;
    }
}
