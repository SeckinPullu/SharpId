using SharpId.Application.Abstractions.Authorization;

namespace SharpId.Application.Clients;

public sealed record ClientDto
{
    public string ClientId { get; init; } = string.Empty;

    public string? DisplayName { get; init; }

    public ClientType Type { get; init; }

    public ConsentType ConsentType { get; init; }

    public IReadOnlyList<string> GrantTypes { get; init; } = [];

    public IReadOnlyList<string> Scopes { get; init; } = [];

    public IReadOnlyList<string> RedirectUris { get; init; } = [];

    public IReadOnlyList<string> PostLogoutRedirectUris { get; init; } = [];

    /// <summary>True for a client that comes from its metadata document, whose scopes the configuration decides.</summary>
    public bool MetadataClient { get; init; }
}

/// <summary>A new client with its secret, which is shown this once.</summary>
public sealed record ClientCreatedDto(ClientDto Client, string? ClientSecret);

/// <summary>A rotated secret, which is shown this once.</summary>
public sealed record ClientSecretDto(string ClientId, string ClientSecret);
