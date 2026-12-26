using System.Collections.Immutable;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using SharpId.Application.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Sets the resources, which become the access token's aud: the requested one, or those of the granted scopes as they are now.</summary>
internal sealed class AttachResources(IOpenIddictScopeManager scopes) : IOpenIddictServerHandler<ProcessSignInContext>
{
    /// <summary>The resource a grant is bound to, kept in its code and refresh tokens and missing when the client named none.</summary>
    // OpenIddict keeps claims with its private prefix out of access tokens and id_tokens.
    public const string BoundResourceClaim = Claims.Prefixes.Private + "sharpid_resource";

    // After OpenIddict restores the claims of a redeemed code or refresh token, before it prepares the access token.
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ProcessSignInContext>()
            .UseScopedHandler<AttachResources>()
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

        // ValidateRequestedResource accepted the parameter, which in an exchange can only repeat the bound resource.
        if (principal.GetClaim(BoundResourceClaim) is null && context.Request.GetResources().SingleOrDefault() is { } requested)
        {
            principal.SetClaim(BoundResourceClaim, requested);
        }

        principal.SetResources(principal.GetClaim(BoundResourceClaim) is { } bound
            ? [bound]
            : await ResourcesOfAsync(principal.GetScopes(), context.CancellationToken));
    }

    private async Task<List<string>> ResourcesOfAsync(ImmutableArray<string> granted, CancellationToken cancellationToken)
    {
        var resources = new List<string>();

        // The admin scope is built in, so its resource lives here rather than in the scope store.
        if (granted.Contains(AdminApi.Scope))
        {
            resources.Add(AdminApi.Resource);
        }

        await foreach (var resource in scopes.ListResourcesAsync(granted, cancellationToken))
        {
            resources.Add(resource);
        }

        // Scopes without resources leave aud out of the access token.
        return resources;
    }
}
