using SharpId.Application.Common;

namespace SharpId.Application.Clients;

public static class ClientErrors
{
    public const string InvalidCode = "client.invalid";

    public static Error NotFound { get; } = new("client.not_found", "The client does not exist.", Kind: ErrorKind.NotFound);

    public static Error Exists { get; } =
        new("client.exists", "A client with this ID already exists.", nameof(ClientRequest.ClientId), ErrorKind.Conflict);

    public static Error Reserved { get; } =
        new("client.reserved", "The admin client cannot be changed through the Admin API.", nameof(ClientRequest.ClientId));

    public static Error ClientIdChanged { get; } =
        new("client.client_id_immutable", "The client ID cannot change.", nameof(ClientRequest.ClientId));

    public static Error TypeChanged { get; } =
        new("client.type_immutable", "The client type cannot change; create a new client instead.", nameof(ClientRequest.Type));

    public static Error PublicHasNoSecret { get; } =
        new("client.public_has_no_secret", "A public client has no secret.", nameof(ClientRequest.Type));

    public static Error FromMetadata { get; } = new(
        "client.metadata_client",
        "The client comes from its metadata document, so only its owner can change it there.",
        nameof(ClientRequest.ClientId),
        ErrorKind.Conflict);

    /// <summary>A client acting for itself has no user who could grant these scopes.</summary>
    public static Error UserOnlyScopes(IEnumerable<string> scopes) =>
        new(InvalidCode, $"Without the authorization code grant a client cannot have {string.Join(", ", scopes)}.", nameof(ClientRequest.Scopes));

    public static Error UnknownScope(string scope) =>
        new("client.scope_unknown", $"The scope {scope} does not exist.", nameof(ClientRequest.Scopes));
}
