using System.Globalization;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using SharpId.Application.ClientMetadata;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Gives refused metadata clients the status codes OpenIddict has no rule for.</summary>
internal sealed class SetMetadataClientErrorStatus
    : IOpenIddictServerHandler<ApplyAuthorizationResponseContext>, IOpenIddictServerHandler<ApplyTokenResponseContext>
{
    // After OpenIddict chose its own status and headers, before anything writes the body.
    public static OpenIddictServerHandlerDescriptor AuthorizationDescriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyAuthorizationResponseContext>()
            .UseSingletonHandler<SetMetadataClientErrorStatus>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.AttachWwwAuthenticateHeader<ApplyAuthorizationResponseContext>.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public static OpenIddictServerHandlerDescriptor TokenDescriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyTokenResponseContext>()
            .UseSingletonHandler<SetMetadataClientErrorStatus>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.AttachWwwAuthenticateHeader<ApplyTokenResponseContext>.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ApplyAuthorizationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (Refusal(context) is not { } refusal)
        {
            return ValueTask.CompletedTask;
        }

        var response = Response(context);

        if (refusal.RetryAfter is { } retryAfter)
        {
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }
        else if (refusal.Error == ClientMetadataErrors.TemporarilyUnavailable)
        {
            response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        else
        {
            // OpenIddict answers 401 to invalid_client, but a browser has no client credentials to try again with.
            response.StatusCode = StatusCodes.Status400BadRequest;
            response.Headers.Remove(HeaderNames.WWWAuthenticate);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask HandleAsync(ApplyTokenResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (Refusal(context)?.Error == ClientMetadataErrors.TemporarilyUnavailable)
        {
            Response(context).StatusCode = StatusCodes.Status503ServiceUnavailable;
        }

        return ValueTask.CompletedTask;
    }

    private static ClientMetadataRefusal? Refusal(BaseContext context) =>
        context.Transaction.GetProperty<ClientMetadataRefusal>(ResolveMetadataClient.RefusalProperty);

    private static HttpResponse Response(BaseContext context) =>
        context.Transaction.GetHttpRequest()?.HttpContext.Response
            ?? throw new InvalidOperationException("The OpenID Connect response has no HTTP context.");
}
