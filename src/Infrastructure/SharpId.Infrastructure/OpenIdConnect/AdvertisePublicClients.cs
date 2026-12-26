using OpenIddict.Server;
using SharpId.Application.Options;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Tells clients through discovery that public ones are welcome and, when on, that a metadata URL works as client_id.</summary>
internal sealed class AdvertisePublicClients(ClientMetadataOptions options) : IOpenIddictServerHandler<HandleConfigurationRequestContext>
{
    private const string ClientMetadataSupported = "client_id_metadata_document_supported";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleConfigurationRequestContext>()
            .UseSingletonHandler<AdvertisePublicClients>()
            .SetOrder(OpenIddictServerHandlers.Discovery.AttachAdditionalMetadata.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(HandleConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.TokenEndpointAuthenticationMethods.Add(ClientAuthenticationMethods.None);

        if (options.Enabled)
        {
            context.Metadata[ClientMetadataSupported] = true;
        }

        return ValueTask.CompletedTask;
    }
}
