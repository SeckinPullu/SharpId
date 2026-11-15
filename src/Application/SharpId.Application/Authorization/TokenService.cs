using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Common;

namespace SharpId.Application.Authorization;

/// <summary>Decides token endpoint requests: code and refresh token exchanges for users, and client credentials.</summary>
public sealed class TokenService(IUserRepository users, ILogger<TokenService> logger)
{
    /// <summary>Scopes that describe a user, which a client acting for itself cannot request.</summary>
    private static readonly HashSet<string> UserScopes = new(StringComparer.Ordinal)
    {
        StandardScopes.OpenId, StandardScopes.Email, StandardScopes.Profile, StandardScopes.Phone, StandardScopes.OfflineAccess,
    };

    /// <summary>Fresh identity claims for a code or refresh token exchange, or null when the user can no longer sign in.</summary>
    public async Task<IReadOnlyList<UserClaim>?> ExchangeForUserAsync(
        Guid userId, string clientId, IReadOnlyCollection<string> scopes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scopes);

        if (await users.FindByIdAsync(userId, cancellationToken) is not { IsActive: true } user)
        {
            logger.LogInformation("Token exchange refused for user {UserId} and client {ClientId}; the user can no longer sign in", userId, clientId);

            return null;
        }

        return UserClaims.For(user, scopes);
    }

    /// <summary>Approves a client credentials request unless it asks for scopes that describe a user.</summary>
    public Result<IReadOnlyCollection<string>> AuthorizeClient(string clientId, IReadOnlyCollection<string> scopes)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientId);
        ArgumentNullException.ThrowIfNull(scopes);

        var userScopes = scopes.Where(UserScopes.Contains).ToList();

        if (userScopes.Count > 0)
        {
            logger.LogInformation("Client {ClientId} asked for user scopes with client credentials", clientId);

            return Result.Failure<IReadOnlyCollection<string>>(new Error(
                TokenErrors.InvalidScope, $"Client credentials cannot request {string.Join(", ", userScopes)}."));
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
