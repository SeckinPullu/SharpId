using OpenIddict.Abstractions;
using OpenIddict.Server;
using SharpId.Application.Authorization;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers.Exchange;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Answers invalid_scope to client credentials requests for user scopes, before OpenIddict's permission checks answer otherwise.</summary>
internal sealed class RejectUserScopesForClientCredentials(TokenService tokens) : IOpenIddictServerHandler<ValidateTokenRequestContext>
{
    // After the client is authenticated, before grant type and scope permissions reject offline_access or email differently.
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenRequestContext>()
            .UseScopedHandler<RejectUserScopesForClientCredentials>()
            .SetOrder(ValidateEndpointPermissions.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Request.IsClientCredentialsGrantType())
        {
            return ValueTask.CompletedTask;
        }

        var result = tokens.AuthorizeClient(context.ClientId!, [.. context.Request.GetScopes()]);

        if (!result.IsSuccess)
        {
            context.Reject(error: result.Errors[0].Code, description: result.Errors[0].Message);
        }

        return ValueTask.CompletedTask;
    }
}
