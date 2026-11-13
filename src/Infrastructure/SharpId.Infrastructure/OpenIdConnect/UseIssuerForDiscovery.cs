using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Builds discovery URLs from the configured issuer instead of the request's Host header.</summary>
internal sealed class UseIssuerForDiscovery : IOpenIddictServerHandler<HandleConfigurationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleConfigurationRequestContext>()
            .UseSingletonHandler<UseIssuerForDiscovery>()
            .SetOrder(OpenIddictServerHandlers.Discovery.AttachEndpoints.Descriptor.Order - 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(HandleConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.BaseUri = context.Options.Issuer;

        return ValueTask.CompletedTask;
    }
}
