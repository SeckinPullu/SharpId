using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlerFilters;
using static OpenIddict.Server.OpenIddictServerHandlers.Protection;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Logs a reused refresh token right before OpenIddict rejects it and revokes the tokens of its authorization.</summary>
internal sealed class LogRefreshTokenReuse(IOpenIddictTokenManager tokens, ILogger<LogRefreshTokenReuse> logger)
    : IOpenIddictServerHandler<ValidateTokenContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenContext>()
            .AddFilter<RequireDegradedModeDisabled>()
            .AddFilter<RequireTokenStorageEnabled>()
            .AddFilter<RequireTokenIdResolved>()
            .UseScopedHandler<LogRefreshTokenReuse>()
            .SetOrder(ValidateTokenEntry.Descriptor.Order - 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateTokenContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Principal is not { } principal
            || !principal.HasTokenType(TokenTypeIdentifiers.RefreshToken)
            || await tokens.FindByIdAsync(context.TokenId!, context.CancellationToken) is not { } token
            || !await tokens.HasStatusAsync(token, Statuses.Redeemed, context.CancellationToken))
        {
            return;
        }

        // Only the subject, which is a user ID, client and authorization; never the token itself.
        logger.LogWarning(
            "A redeemed refresh token of user {UserId} and client {ClientId} was used again; revoking the tokens of authorization {AuthorizationId}",
            principal.GetClaim(Claims.Subject),
            principal.GetPresenters().FirstOrDefault(),
            context.AuthorizationId);
    }
}
