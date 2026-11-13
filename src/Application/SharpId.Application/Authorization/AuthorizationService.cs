using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;

namespace SharpId.Application.Authorization;

/// <summary>Decides authorization requests and releases claims for the scopes a user granted.</summary>
public sealed class AuthorizationService(
    IUserRepository users,
    IClientDirectory clients,
    IConsentStore consents,
    TimeProvider timeProvider,
    ILogger<AuthorizationService> logger)
{
    public async Task<AuthorizationDecision> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await FindActiveUserAsync(request.Session, cancellationToken);
        var endSession = request.Session is not null && user is null;

        if (user is null || request.PromptLogin || IsTooOld(request.Session!, request.MaxAge))
        {
            return request.PromptNone
                ? new AuthorizationRejected(AuthorizationErrors.LoginRequired, "The user has to sign in.") { EndSession = endSession }
                : new SignInRequired { EndSession = endSession };
        }

        var client = await clients.FindAsync(request.ClientId, cancellationToken);

        if (client is null)
        {
            return UnsupportedClient(request.ClientId);
        }

        if (client.ConsentType == ConsentType.Implicit)
        {
            return Approve(user, client, request, consentId: null);
        }

        var consentId = request.PromptConsent
            ? null
            : await consents.FindAsync(user.Id, client.ClientId, request.Scopes, cancellationToken);

        if (consentId is not null)
        {
            return Approve(user, client, request, consentId);
        }

        return request.PromptNone
            ? new AuthorizationRejected(AuthorizationErrors.ConsentRequired, "The user has to approve the requested scopes.")
            : new ConsentRequired(client.DisplayName, [.. request.Scopes.Select(StandardScopes.Describe)]);
    }

    /// <summary>Records the user's approval and approves the request it was given for.</summary>
    public async Task<AuthorizationDecision> GrantConsentAsync(AuthorizationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await FindActiveUserAsync(request.Session, cancellationToken);

        if (user is null)
        {
            return new SignInRequired { EndSession = request.Session is not null };
        }

        var client = await clients.FindAsync(request.ClientId, cancellationToken);

        if (client is null)
        {
            return UnsupportedClient(request.ClientId);
        }

        var consentId = await consents.GrantAsync(user.Id, client.ClientId, request.Scopes, cancellationToken);
        logger.LogInformation("User {UserId} granted consent to client {ClientId}", user.Id, client.ClientId);

        return Approve(user, client, request, consentId);
    }

    /// <summary>The userinfo claims for the scopes, or null when the user can no longer sign in.</summary>
    public async Task<IReadOnlyList<UserClaim>?> GetUserInfoAsync(
        Guid userId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default)
    {
        var user = await FindActiveUserAsync(new UserSession(userId, null), cancellationToken);

        if (user is null)
        {
            logger.LogInformation("Userinfo refused for user {UserId}, who can no longer sign in", userId);

            return null;
        }

        return [new UserClaim(UserClaims.Subject, user.Id.ToString()), .. UserClaims.For(user, scopes)];
    }

    /// <summary>True when the id_token_hint names the signed-in user, so signing out needs no confirmation.</summary>
    public static bool CanSignOutSilently(Guid? sessionUserId, string? hintSubject) =>
        sessionUserId is { } userId && Guid.TryParse(hintSubject, out var hinted) && hinted == userId;

    private AuthorizationApproved Approve(User user, ClientInfo client, AuthorizationRequest request, string? consentId)
    {
        logger.LogInformation("Authorization approved for user {UserId} and client {ClientId}", user.Id, client.ClientId);

        return new AuthorizationApproved(new AuthorizationGrant(
            user.Id,
            request.Scopes,
            consentId,
            request.Session!.AuthenticatedAt,
            UserClaims.For(user, request.Scopes)));
    }

    private AuthorizationRejected UnsupportedClient(string clientId)
    {
        logger.LogWarning("Client {ClientId} is unknown or uses an unsupported consent type", clientId);

        return new AuthorizationRejected(AuthorizationErrors.UnauthorizedClient, "The client cannot use this endpoint.");
    }

    private bool IsTooOld(UserSession session, TimeSpan? maxAge) =>
        maxAge is { } limit
        && (session.AuthenticatedAt is not { } authenticatedAt || timeProvider.GetUtcNow() - authenticatedAt > limit);

    private async Task<User?> FindActiveUserAsync(UserSession? session, CancellationToken cancellationToken) =>
        session is null ? null : await users.FindByIdAsync(session.UserId, cancellationToken) is { IsActive: true } user ? user : null;
}
