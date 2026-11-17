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

    public async Task<bool> TryCreateAsync(ClientDto client, string? secret, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        var created = await inner.TryCreateAsync(client, secret, cancellationToken);
        await RemoveAsync(client.ClientId, cancellationToken);

        return created;
    }

    public async Task<bool> UpdateAsync(ClientDto client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        var updated = await inner.UpdateAsync(client, cancellationToken);
        await RemoveAsync(client.ClientId, cancellationToken);

        return updated;
    }

    public Task<bool> HasSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default) =>
        inner.HasSecretAsync(clientId, secret, cancellationToken);

    public async Task<bool> SetSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default)
    {
        var replaced = await inner.SetSecretAsync(clientId, secret, cancellationToken);
        await RemoveAsync(clientId, cancellationToken);

        return replaced;
    }

    public async Task<bool> DeleteAsync(string clientId, CancellationToken cancellationToken = default)
    {
        var deleted = await inner.DeleteAsync(clientId, cancellationToken);
        await RemoveAsync(clientId, cancellationToken);

        return deleted;
    }

    public Task<IReadOnlyList<string>> ListUsingScopeAsync(string scope, CancellationToken cancellationToken = default) =>
        inner.ListUsingScopeAsync(scope, cancellationToken);

    // Removal follows the saved write. A read that began before it can still cache the old client, which then lives out its entry lifetime.
    private Task RemoveAsync(string clientId, CancellationToken cancellationToken) =>
        cache.RemoveAsync(CachingClientDirectory.KeyFor(clientId), cancellationToken);
}
