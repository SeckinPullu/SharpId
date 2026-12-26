namespace SharpId.Application.Abstractions.Authorization;

/// <summary>Remembers which scopes a user granted to a client, separately for each resource.</summary>
public interface IConsentStore
{
    /// <summary>The id of a valid consent covering every scope for the same resource, or null; no resource matches only no resource.</summary>
    Task<string?> FindAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, string? resource, CancellationToken cancellationToken = default);

    /// <summary>Records a permanent consent and returns its id.</summary>
    Task<string> GrantAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, string? resource, CancellationToken cancellationToken = default);
}
