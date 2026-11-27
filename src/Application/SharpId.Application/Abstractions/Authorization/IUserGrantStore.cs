namespace SharpId.Application.Abstractions.Authorization;

/// <summary>Everything the server holds for a user: their consents and the tokens issued to them.</summary>
public interface IUserGrantStore
{
    /// <summary>Deletes every consent of the user and every token issued to them.</summary>
    Task DeleteAllAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Revokes every token issued to the user and their ad-hoc authorizations; permanent consents stay.</summary>
    Task RevokeTokensAsync(Guid userId, CancellationToken cancellationToken = default);
}
