namespace SharpId.Application.Abstractions.Authorization;

/// <summary>Reads registered clients without exposing the protocol library.</summary>
public interface IClientDirectory
{
    /// <summary>Null for an unknown client or one whose consent type SharpId does not support.</summary>
    Task<ClientInfo?> FindAsync(string clientId, CancellationToken cancellationToken = default);
}

public sealed record ClientInfo(string ClientId, string DisplayName, ConsentType ConsentType);

public enum ConsentType
{
    /// <summary>The user approves the requested scopes once, on the consent page.</summary>
    Explicit,

    /// <summary>A first-party client that never shows the consent page.</summary>
    Implicit,
}
