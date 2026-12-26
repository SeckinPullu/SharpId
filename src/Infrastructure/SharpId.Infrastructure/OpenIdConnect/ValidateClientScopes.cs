using OpenIddict.Abstractions;
using OpenIddict.Server;
using SharpId.Application.ClientMetadata;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Checks a registered client's scopes against its permissions, as OpenIddict does, and a metadata client's against the configuration.</summary>
// Replaces OpenIddict's own handlers, which would refuse a metadata client's every scope since its row has no scope permissions.
internal sealed class ValidateClientScopes(IOpenIddictApplicationManager applications, ClientMetadataService metadataClients)
    : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>, IOpenIddictServerHandler<ValidateTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor AuthorizationDescriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateAuthorizationRequestContext>()
            .Import(Authentication.ValidateScopePermissions.Descriptor)
            .UseScopedHandler<ValidateClientScopes>()
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public static OpenIddictServerHandlerDescriptor TokenDescriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenRequestContext>()
            .Import(Exchange.ValidateScopePermissions.Descriptor)
            .UseScopedHandler<ValidateClientScopes>()
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!ClientMetadataUrl.IsMetadataUrl(context.ClientId))
        {
            await new Authentication.ValidateScopePermissions(applications).HandleAsync(context);

            return;
        }

        RejectOnRefusal(context, metadataClients.CheckRequestedScopes(context.ClientId, context.Request.GetScopes()));
    }

    public async ValueTask HandleAsync(ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!ClientMetadataUrl.IsMetadataUrl(context.ClientId))
        {
            await new Exchange.ValidateScopePermissions(applications).HandleAsync(context);

            return;
        }

        // The whole grant counts even when a refresh names fewer scopes, since the id_token and aud still follow the grant.
        var granted = (context.AuthorizationCodePrincipal ?? context.RefreshTokenPrincipal)?.GetScopes() ?? [];

        RejectOnRefusal(
            context,
            metadataClients.CheckGrantedScopes(context.ClientId, granted)
                ?? metadataClients.CheckRequestedScopes(context.ClientId, context.Request.GetScopes()));
    }

    private static void RejectOnRefusal(BaseValidatingContext context, ClientMetadataRefusal? refusal)
    {
        if (refusal is not null)
        {
            context.Reject(error: refusal.Error, description: refusal.Description);
        }
    }
}
