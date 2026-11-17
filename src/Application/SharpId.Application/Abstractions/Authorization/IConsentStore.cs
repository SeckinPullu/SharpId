namespace SharpId.Application.Abstractions.Authorization;

/// <summary>Remembers which scopes a user granted to a client, along with the tokens issued under them.</summary>
public interface IConsentStore
{
    /// <summary>The id of a valid consent covering every scope, or null.</summary>
    Task<string?> FindAsync(Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default);

    /// <summary>Records a permanent consent and returns its id.</summary>
    Task<string> GrantAsync(Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default);

    /// <summary>Deletes every consent of the user and every token issued to them.</summary>
    Task DeleteAllForUserAsync(Guid userId, CancellationToken cancellationToken = default);
}
