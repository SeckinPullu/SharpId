using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Common;

namespace SharpId.Application.Clients;

/// <summary>A client to create, or the full replacement of one; the server maps it to protocol permissions.</summary>
public record ClientRequest
{
    public string? ClientId { get; init; }

    public string? DisplayName { get; init; }

    public ClientType? Type { get; init; }

    /// <summary>Explicit when left out.</summary>
    public ConsentType? ConsentType { get; init; }

    public IReadOnlyList<string>? GrantTypes { get; init; }

    public IReadOnlyList<string>? Scopes { get; init; }

    public IReadOnlyList<string>? RedirectUris { get; init; }

    public IReadOnlyList<string>? PostLogoutRedirectUris { get; init; }

    internal ClientDto ToDto() => new()
    {
        ClientId = ClientId!,
        DisplayName = Normalized.Text(DisplayName),
        Type = Type!.Value,
        ConsentType = ConsentType ?? Abstractions.Authorization.ConsentType.Explicit,
        GrantTypes = [.. Clients.GrantTypes.All.Where(grantType => GrantTypes?.Contains(grantType) == true)],
        Scopes = Normalized.Names(Scopes),
        RedirectUris = Normalized.Names(RedirectUris),
        PostLogoutRedirectUris = Normalized.Names(PostLogoutRedirectUris),
    };
}
