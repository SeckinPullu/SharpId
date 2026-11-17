using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Common;

namespace SharpId.Application.Authorization;

/// <summary>Decides token endpoint requests: code and refresh token exchanges for users, and client credentials.</summary>
public sealed class TokenService(IUserRepository users, ILogger<TokenService> logger)
{
    /// <summary>Fresh claims and roles for a code or refresh token exchange, or null when the user can no longer sign in.</summary>
    public async Task<UserTokenClaims?> ExchangeForUserAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scopes);

        if (await users.FindWithRolesAsync(userId, cancellationToken) is not { IsActive: true } user)
        {
            logger.LogInformation("Token exchange refused for user {UserId} and client {ClientId}; the user can no longer sign in", userId, clientId);

            return null;
        }

        return new UserTokenClaims(UserClaims.For(user, scopes), UserClaims.RolesOf(user));
    }

    /// <summary>Approves a client credentials request unless it asks for scopes that describe a user.</summary>
    public Result<IReadOnlyCollection<string>> AuthorizeClient(string clientId, IReadOnlyCollection<string> scopes)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientId);
        ArgumentNullException.ThrowIfNull(scopes);

        // Every standard scope describes a user, which a client acting for itself is not.
        var userScopes = scopes.Where(StandardScopes.All.Contains).ToList();

        if (userScopes.Count > 0)
        {
            logger.LogInformation("Client {ClientId} asked for user scopes with client credentials", clientId);

            return Result.Failure<IReadOnlyCollection<string>>(new Error(
                TokenErrors.InvalidScope, $"Client credentials cannot request {string.Join(", ", userScopes)}."));
        }

        // Client permissions already keep the scope to the admin client; this answers invalid_scope instead.
        if (clientId != AdminApi.ClientId && scopes.Contains(AdminApi.Scope))
        {
            logger.LogInformation("Client {ClientId} asked for the admin scope", clientId);

            return Result.Failure<IReadOnlyCollection<string>>(new Error(
                TokenErrors.InvalidScope, $"Only the admin client can request {AdminApi.Scope}."));
        }

        logger.LogInformation("Client credentials approved for client {ClientId}", clientId);

        return Result.Success(scopes);
    }
}

public static class TokenErrors
{
    public const string InvalidScope = "invalid_scope";
    public const string InvalidGrant = "invalid_grant";
}
