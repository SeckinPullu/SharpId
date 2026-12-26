using OpenIddict.Abstractions;
using OpenIddict.Server;
using SharpId.Application.Authorization;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers.Exchange;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Answers invalid_scope to client credentials requests for user-only scopes, before OpenIddict's permission checks answer otherwise.</summary>
internal sealed class RejectUserOnlyScopesForClientCredentials(TokenService tokens) : IOpenIddictServerHandler<ValidateTokenRequestContext>
{
    // After the client is authenticated, before grant type and scope permissions reject offline_access or email differently.
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenRequestContext>()
            .UseScopedHandler<RejectUserOnlyScopesForClientCredentials>()
            .SetOrder(ValidateEndpointPermissions.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Request.IsClientCredentialsGrantType())
        {
            return;
        }

        var result = await tokens.AuthorizeClientAsync(
            context.ClientId!, [.. context.Request.GetScopes()], context.CancellationToken);

        if (!result.IsSuccess)
        {
            context.Reject(error: result.Errors[0].Code, description: result.Errors[0].Message);
        }
    }
}
