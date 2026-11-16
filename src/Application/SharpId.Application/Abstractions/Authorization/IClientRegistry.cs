using SharpId.Application.Clients;
using SharpId.Application.Common;

namespace SharpId.Application.Abstractions.Authorization;

/// <summary>Stores clients without exposing the protocol library; secrets are kept hashed.</summary>
public interface IClientRegistry
{
    Task<ClientDto?> FindAsync(string clientId, CancellationToken cancellationToken = default);

    Task<Page<ClientDto>> ListAsync(PageRequest page, CancellationToken cancellationToken = default);

    /// <summary>False when a client with the same ID exists, including one created concurrently.</summary>
    Task<bool> TryCreateAsync(ClientDto client, string? secret, CancellationToken cancellationToken = default);

    /// <summary>Replaces everything but the ID, type and secret; false when the client is gone.</summary>
    Task<bool> UpdateAsync(ClientDto client, CancellationToken cancellationToken = default);

    /// <summary>True when the client exists and <paramref name="secret"/> is its secret.</summary>
    Task<bool> HasSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default);

    /// <summary>False when the client is gone.</summary>
    Task<bool> SetSecretAsync(string clientId, string secret, CancellationToken cancellationToken = default);

    /// <summary>Deletes the client with its authorizations and tokens; false when it is gone.</summary>
    Task<bool> DeleteAsync(string clientId, CancellationToken cancellationToken = default);

    /// <summary>The IDs of the clients allowed to request <paramref name="scope"/>.</summary>
    Task<IReadOnlyList<string>> ListUsingScopeAsync(string scope, CancellationToken cancellationToken = default);
}
