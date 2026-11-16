using OpenIddict.Abstractions;
using OpenIddict.Server;
using SharpId.Application.Authorization;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Sets the resources, which become the access token's aud, to those of the granted scopes as they are now.</summary>
internal sealed class AttachResourcesFromScopes(IOpenIddictScopeManager scopes) : IOpenIddictServerHandler<ProcessSignInContext>
{
    // After OpenIddict restores the claims of a redeemed code or refresh token, before it prepares the access token.
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ProcessSignInContext>()
            .UseScopedHandler<AttachResourcesFromScopes>()
            .SetOrder(OpenIddictServerHandlers.InferResources.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ProcessSignInContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Principal is not { } principal)
        {
            return;
        }

        var granted = principal.GetScopes();
        var resources = new List<string>();

        // The admin scope is built in, so its resource lives here rather than in the scope store.
        if (granted.Contains(AdminApi.Scope))
        {
            resources.Add(AdminApi.Resource);
        }

        await foreach (var resource in scopes.ListResourcesAsync(granted, context.CancellationToken))
        {
            resources.Add(resource);
        }

        // Scopes without resources leave aud out of the access token.
        principal.SetResources(resources);
    }
}
