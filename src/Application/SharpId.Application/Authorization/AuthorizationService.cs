using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.ClientMetadata;
using SharpId.Domain.Entities;

namespace SharpId.Application.Authorization;

/// <summary>Decides authorization requests and releases claims for the scopes a user granted.</summary>
public sealed class AuthorizationService(
    IUserRepository users,
    IClientDirectory clients,
    IConsentStore consents,
    IScopeDirectory scopes,
    IMetadataClientStore metadataClients,
    TimeProvider timeProvider,
    ILogger<AuthorizationService> logger)
{
    public async Task<AuthorizationDecision> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (client, user) = await FindClientAndUserAsync(request, cancellationToken);

        if (client is null)
        {
            return UnsupportedClient(request.ClientId);
        }

        var endSession = request.Session is not null && user is null;

        if (user is null || request.Prompts.Login || IsTooOld(request.Session!, request.MaxAge))
        {
            return request.Prompts.None
                ? new AuthorizationRejected(AuthorizationErrors.LoginRequired, "The user has to sign in.") { EndSession = endSession }
                : new SignInRequired { EndSession = endSession };
        }

        if (client.ConsentType == ConsentType.Implicit)
        {
            return Approve(user, client, request, consentId: null);
        }

        var consentId = request.Prompts.Consent
            ? null
            : await consents.FindAsync(user.Id, client.ClientId, request.Scopes, request.Resource, cancellationToken);

        if (consentId is not null)
        {
            return Approve(user, client, request, consentId);
        }

        return request.Prompts.None
            ? new AuthorizationRejected(AuthorizationErrors.ConsentRequired, "The user has to approve the requested scopes.")
            : await AskForConsentAsync(client, request, cancellationToken);
    }

    /// <summary>Records the user's approval and approves the request it was given for.</summary>
    public async Task<AuthorizationDecision> GrantConsentAsync(AuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (client, user) = await FindClientAndUserAsync(request, cancellationToken);

        if (client is null)
        {
            return UnsupportedClient(request.ClientId);
        }

        if (user is null)
        {
            return new SignInRequired { EndSession = request.Session is not null };
        }

        var consentId = await consents.GrantAsync(user.Id, client.ClientId, request.Scopes, request.Resource, cancellationToken);
        logger.LogInformation("User {UserId} granted consent to client {ClientId}", user.Id, client.ClientId);

        return Approve(user, client, request, consentId);
    }

    /// <summary>The userinfo claims for the scopes, or null when the user can no longer sign in.</summary>
    public async Task<IReadOnlyList<UserClaim>?> GetUserInfoAsync(
        Guid userId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default)
    {
        var user = await FindActiveUserAsync(userId, cancellationToken);

        if (user is null)
        {
            logger.LogInformation("Userinfo refused for user {UserId}, who can no longer sign in", userId);

            return null;
        }

        return [new UserClaim(UserClaims.Subject, SubjectIdentifier.For(user.Id)), .. UserClaims.For(user, scopes)];
    }

    private async Task<ConsentRequired> AskForConsentAsync(
        ClientInfo client, AuthorizationRequest request, CancellationToken cancellationToken)
    {
        var described = await DescribeAsync(request.Scopes, cancellationToken);

        if (!ClientMetadataUrl.TryParse(client.ClientId, out var url))
        {
            return new ConsentRequired(client.DisplayName, described);
        }

        // Read from the store, since the user decides by these values and the cached client can be older.
        var document = (await metadataClients.FindAsync(client.ClientId, cancellationToken))?.Document
            ?? throw new InvalidOperationException($"The metadata client {client.ClientId} is not stored.");
        var redirectUri = new Uri(request.RedirectUri ?? document.RedirectUris.Single(), UriKind.Absolute);

        return new ConsentRequired(document.ClientName, described)
        {
            Origin = new MetadataClientOrigin(url.IdnHost, redirectUri.IdnHost, document.RedirectsOnlyToLoopback),
        };
    }

    private async Task<IReadOnlyList<ConsentScope>> DescribeAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        var described = new List<ConsentScope>(names.Count);

        foreach (var name in names)
        {
            if (StandardScopes.All.Contains(name))
            {
                described.Add(new ConsentScope(name, null, null, Standard: true));
            }
            else
            {
                var stored = await scopes.FindAsync(name, cancellationToken);
                described.Add(new ConsentScope(name, stored?.DisplayName, stored?.Description, Standard: false));
            }
        }

        return described;
    }

    private AuthorizationApproved Approve(User user, ClientInfo client, AuthorizationRequest request, string? consentId)
    {
        logger.LogInformation("Authorization approved for user {UserId} and client {ClientId}", user.Id, client.ClientId);

        return new AuthorizationApproved(new AuthorizationGrant(
            user.Id,
            request.Scopes,
            consentId,
            request.Session!.AuthenticatedAt,
            UserClaims.ForTokens(user, request.Scopes))
        {
            Amr = request.Session.Amr,
        });
    }

    private AuthorizationRejected UnsupportedClient(string clientId)
    {
        logger.LogWarning("Client {ClientId} is unknown or uses an unsupported consent type", clientId);

        return new AuthorizationRejected(AuthorizationErrors.UnauthorizedClient, "The client cannot use this endpoint.");
    }

    private bool IsTooOld(UserSession session, TimeSpan? maxAge) =>
        maxAge is { } limit && session.IsOlderThan(limit, timeProvider.GetUtcNow());

    // The client comes first, so a client that cannot use this endpoint never sends the user to sign in.
    private async Task<(ClientInfo? Client, User? User)> FindClientAndUserAsync(
        AuthorizationRequest request, CancellationToken cancellationToken)
    {
        var client = await clients.FindAsync(request.ClientId, cancellationToken);

        return client is null ? (null, null) : (client, await FindSessionUserAsync(request.Session, cancellationToken));
    }

    private async Task<User?> FindActiveUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await users.FindWithRolesAsync(userId, cancellationToken) is { IsActive: true } user ? user : null;

    // A session started before the password last changed ends here, where the user is read anyway.
    private async Task<User?> FindSessionUserAsync(UserSession? session, CancellationToken cancellationToken)
    {
        if (session is null || await FindActiveUserAsync(session.UserId, cancellationToken) is not { } user)
        {
            return null;
        }

        if (user.SecurityStamp != session.SecurityStamp)
        {
            logger.LogInformation("Session of user {UserId} ended because their password changed", user.Id);

            return null;
        }

        return user;
    }
}
