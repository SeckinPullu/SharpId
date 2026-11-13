using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Sends invalid end session requests, such as one with an unregistered redirect, to the login page.</summary>
internal sealed class SendEndSessionErrorsToLogin(PathString loginPath) : IOpenIddictServerHandler<ApplyEndSessionResponseContext>
{
    // Runs before OpenIddict renders its own error page.
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyEndSessionResponseContext>()
            .UseSingletonHandler<SendEndSessionErrorsToLogin>()
            .SetOrder(Math.Min(
                OpenIddictServerAspNetCoreHandlers.ProcessStatusCodePagesErrorResponse<ApplyEndSessionResponseContext>.Descriptor.Order,
                OpenIddictServerAspNetCoreHandlers.ProcessLocalErrorResponse<ApplyEndSessionResponseContext>.Descriptor.Order) - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ApplyEndSessionResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.Response.Error))
        {
            return ValueTask.CompletedTask;
        }

        var response = context.Transaction.GetHttpRequest()?.HttpContext.Response
            ?? throw new InvalidOperationException("The end session response has no HTTP context.");
        response.Redirect(loginPath);
        context.HandleRequest();

        return ValueTask.CompletedTask;
    }
}
