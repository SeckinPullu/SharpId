using Microsoft.AspNetCore;
using Microsoft.Extensions.Localization;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using SharpId.Api.Localization;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SharpId.Api.Hosting;

/// <summary>Shows a page for the authorization errors that cannot go back to the client, in place of OpenIddict's plain text.</summary>
internal sealed class AuthorizationErrorPage(IStringLocalizer<UiText> text) : IOpenIddictServerHandler<ApplyAuthorizationResponseContext>
{
    // After the handlers that redirect, which end the event, and before OpenIddict's own error output. The status is set by then.
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyAuthorizationResponseContext>()
            .UseSingletonHandler<AuthorizationErrorPage>()
            .SetOrder(Math.Min(
                OpenIddictServerAspNetCoreHandlers.ProcessStatusCodePagesErrorResponse<ApplyAuthorizationResponseContext>.Descriptor.Order,
                OpenIddictServerAspNetCoreHandlers.ProcessLocalErrorResponse<ApplyAuthorizationResponseContext>.Descriptor.Order) - 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ApplyAuthorizationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.Response.Error))
        {
            return;
        }

        var httpContext = context.Transaction.GetHttpRequest()?.HttpContext
            ?? throw new InvalidOperationException("The authorization response has no HTTP context.");
        var advice = context.Response.Error == Errors.TemporarilyUnavailable ? text["AuthorizationError.TryLater"] : text["AuthorizationError.Text"];

        // The code and description are for the client's developer, so they stay in English as in every OAuth answer.
        await StandalonePage.WriteAsync(
            httpContext,
            text["AuthorizationError.Title"],
            advice,
            string.IsNullOrEmpty(context.Response.ErrorDescription)
                ? context.Response.Error
                : $"{context.Response.Error}: {context.Response.ErrorDescription}",
            context.CancellationToken);
        context.HandleRequest();
    }
}

internal static class AuthorizationErrorPageRegistration
{
    public static IServiceCollection AddAuthorizationErrorPage(this IServiceCollection services)
    {
        services.AddOpenIddict().AddServer(server => server.AddEventHandler(AuthorizationErrorPage.Descriptor));

        return services;
    }
}
