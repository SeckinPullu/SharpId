namespace SharpId.Application.Authorization;

/// <summary>What the authorization endpoint answers to a request.</summary>
public abstract record AuthorizationDecision
{
    /// <summary>The session belongs to a user who can no longer sign in, so its cookie must go.</summary>
    public bool EndSession { get; init; }
}

/// <summary>The user has to sign in, or sign in again, before the request can continue.</summary>
public sealed record SignInRequired : AuthorizationDecision;

/// <summary>The request fails with an OpenID Connect error returned to the client.</summary>
public sealed record AuthorizationRejected(string Error, string Description) : AuthorizationDecision;

/// <summary>The user has to approve the scopes on the consent page.</summary>
public sealed record ConsentRequired(string ClientDisplayName, IReadOnlyList<ConsentScope> Scopes) : AuthorizationDecision
{
    /// <summary>Set for a metadata client, whose name nobody has checked.</summary>
    public MetadataClientOrigin? Origin { get; init; }
}

/// <summary>What a user can trust about a metadata client: where its document is and where the sign-in goes.</summary>
public sealed record MetadataClientOrigin(string ClientHost, string RedirectHost, bool RedirectsOnlyToLoopback);

/// <summary>A scope on the consent page: an OpenID Connect scope, whose text the UI supplies, or a stored one with its own.</summary>
public sealed record ConsentScope(string Name, string? DisplayName, string? Description, bool Standard);

/// <summary>Tokens can be issued for the grant.</summary>
public sealed record AuthorizationApproved(AuthorizationGrant Grant) : AuthorizationDecision;

/// <summary>Everything the tokens of an approved request carry.</summary>
public sealed record AuthorizationGrant(
    Guid UserId,
    IReadOnlyCollection<string> Scopes,
    string? ConsentId,
    DateTimeOffset? AuthenticatedAt,
    UserTokenClaims Claims)
{
    /// <summary>The <c>amr</c> of the id_token.</summary>
    public IReadOnlyList<string> Amr { get; init; } = AuthenticationMethods.Password;
}

/// <summary>What the tokens say about the user: identity claims for the id_token, and roles for the access token.</summary>
public sealed record UserTokenClaims(IReadOnlyList<UserClaim> IdentityClaims, IReadOnlyList<string> Roles);

public static class AuthorizationErrors
{
    public const string LoginRequired = "login_required";
    public const string ConsentRequired = "consent_required";
    public const string UnauthorizedClient = "unauthorized_client";
}
