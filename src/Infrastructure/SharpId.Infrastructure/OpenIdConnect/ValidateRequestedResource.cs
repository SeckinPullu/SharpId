using OpenIddict.Abstractions;
using OpenIddict.Server;
using SharpId.Application.Authorization;
using SharpId.Application.Common;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Checks the resource parameter of every authorization and token request.</summary>
internal sealed class ValidateRequestedResource(ResourceService resources)
    : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>, IOpenIddictServerHandler<ValidateTokenRequestContext>
{
    // Where OpenIddict would check resource permissions: after the scope permissions, so a refusal names no scope the client cannot request.
    public static OpenIddictServerHandlerDescriptor AuthorizationDescriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateAuthorizationRequestContext>()
            .UseScopedHandler<ValidateRequestedResource>()
            .SetOrder(Authentication.ValidateResourcePermissions.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    // Last, once the code or refresh token, its client and a narrowed scope are validated. OpenIddict redeems the token
    // only when it signs in, so a refused request can be repeated with the right resource.
    public static OpenIddictServerHandlerDescriptor TokenDescriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenRequestContext>()
            .UseScopedHandler<ValidateRequestedResource>()
            .SetOrder(Exchange.ValidateGrantedScopes.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var result = await resources.AuthorizeAsync(
            context.ClientId!, [.. context.Request.GetScopes()], Requested(context.Request), context.CancellationToken);

        RejectOnFailure(context, result);
    }

    public async ValueTask HandleAsync(ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var requested = Requested(context.Request);
        var result = context.Request.IsClientCredentialsGrantType()
            ? await resources.AuthorizeAsync(context.ClientId!, [.. context.Request.GetScopes()], requested, context.CancellationToken)
            : await ExchangeAsync(context, requested);

        RejectOnFailure(context, result);
    }

    private Task<Result> ExchangeAsync(ValidateTokenRequestContext context, List<string> requested)
    {
        var principal = (context.Request.IsAuthorizationCodeGrantType() ? context.AuthorizationCodePrincipal : context.RefreshTokenPrincipal)
            ?? throw new InvalidOperationException($"The {context.Request.GrantType} request has no validated grant.");

        // A refresh may narrow the scopes; OpenIddict already checked that it only names granted ones.
        var scopes = context.Request.IsRefreshTokenGrantType() && !string.IsNullOrEmpty(context.Request.Scope)
            ? context.Request.GetScopes()
            : principal.GetScopes();

        return resources.ExchangeAsync(
            context.ClientId!, principal.GetClaim(AttachResources.BoundResourceClaim), [.. scopes], requested, context.CancellationToken);
    }

    // GetResources drops duplicates, and a repeated parameter is still more than one.
    private static List<string> Requested(OpenIddictRequest request) =>
        [.. (request.Resources ?? []).Where(resource => !string.IsNullOrEmpty(resource)).Select(resource => resource!)];

    private static void RejectOnFailure(BaseValidatingContext context, Result result)
    {
        if (!result.IsSuccess)
        {
            context.Reject(error: result.Errors[0].Code, description: result.Errors[0].Message);
        }
    }
}
