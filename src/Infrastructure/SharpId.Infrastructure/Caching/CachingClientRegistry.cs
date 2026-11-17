using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Caching;
using SharpId.Application.Clients;
using SharpId.Application.Common;

namespace SharpId.Infrastructure.Caching;

/// <summary>Drops the cached client after every write, so no write path can forget it.</summary>
internal sealed class CachingClientRegistry(IClientRegistry inner, ICacheService cache) : IClientRegistry
{
    public Task<ClientDto?> FindAsync(string clientId, CancellationToken cancellationToken = default) =>
        inner.FindAsync(clientId, cancellationToken);

    public Task<Page<ClientDto>> ListAsync(PageRequest page, CancellationToken cancellationToken = default) =>
        inner.ListAsync(page, cancellationToken);

    public Task<bool> TryCreateAsync(ClientDto client, string? secret, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        return WriteAsync(client.ClientId, () => inner.TryCreateAsync(client, secret, cancellationToken), cancellationToken);
    }

    public Task<bool> UpdateAsync(ClientDto client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        return WriteAsync(client.ClientId, () => inner.UpdateAsync(client, cancellationToken), cancellationToken);
    }

    public Task<bool> HasSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default) =>
        inner.HasSecretAsync(clientId, secret, cancellationToken);

    public Task<bool> SetSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default) =>
        WriteAsync(clientId, () => inner.SetSecretAsync(clientId, secret, cancellationToken), cancellationToken);

    public Task<bool> DeleteAsync(string clientId, CancellationToken cancellationToken = default) =>
        WriteAsync(clientId, () => inner.DeleteAsync(clientId, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<string>> ListUsingScopeAsync(string scope, CancellationToken cancellationToken = default) =>
        inner.ListUsingScopeAsync(scope, cancellationToken);

    // Removal follows the saved write. A read that began before it can still cache the old client, which then lives out its entry lifetime.
    private async Task<bool> WriteAsync(string clientId, Func<Task<bool>> write, CancellationToken cancellationToken)
    {
        var result = await write();
        await cache.RemoveAsync(CacheKeys.Client(clientId), cancellationToken);

        return result;
    }
}
