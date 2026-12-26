using OpenIddict.Server;
using SharpId.Application.ClientMetadata;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Makes sure a client_id that is a metadata URL is an allowed, stored and valid client before OpenIddict looks it up.</summary>
internal sealed class ResolveMetadataClient(ClientMetadataService clients)
    : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>, IOpenIddictServerHandler<ValidateTokenRequestContext>
{
    /// <summary>The transaction property that carries a refusal to <see cref="SetMetadataClientErrorStatus"/>.</summary>
    public const string RefusalProperty = "sharpid_metadata_client_refusal";

    // ValidateAuthentication finds the client, and nothing before it redirects, so a refusal always stays on this server.
    public static OpenIddictServerHandlerDescriptor AuthorizationDescriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateAuthorizationRequestContext>()
            .UseScopedHandler<ResolveMetadataClient>()
            .SetOrder(Authentication.ValidateAuthentication.Descriptor.Order - 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public static OpenIddictServerHandlerDescriptor TokenDescriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenRequestContext>()
            .UseScopedHandler<ResolveMetadataClient>()
            .SetOrder(Exchange.ValidateAuthentication.Descriptor.Order - 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (ClientMetadataUrl.IsMetadataUrl(context.ClientId))
        {
            RejectOnRefusal(context, await clients.AuthorizeAsync(context.ClientId, context.CancellationToken));
        }
    }

    public async ValueTask HandleAsync(ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (ClientMetadataUrl.IsMetadataUrl(context.ClientId))
        {
            RejectOnRefusal(context, await clients.ExchangeAsync(context.ClientId, context.CancellationToken));
        }
    }

    private static void RejectOnRefusal(BaseValidatingContext context, ClientMetadataRefusal? refusal)
    {
        if (refusal is not null)
        {
            context.Transaction.SetProperty(RefusalProperty, refusal);
            context.Reject(error: refusal.Error, description: refusal.Description);
        }
    }
}
