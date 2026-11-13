namespace SharpId.Application.Abstractions.Authorization;

/// <summary>Remembers which scopes a user granted to a client.</summary>
public interface IConsentStore
{
    /// <summary>The id of a valid consent covering every scope, or null.</summary>
    Task<string?> FindAsync(Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default);

    /// <summary>Records a permanent consent and returns its id.</summary>
    Task<string> GrantAsync(Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default);
}
