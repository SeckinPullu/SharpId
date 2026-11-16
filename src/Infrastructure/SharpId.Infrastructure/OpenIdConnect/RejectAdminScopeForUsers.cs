using OpenIddict.Abstractions;
using OpenIddict.Server;
using SharpId.Application.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers.Authentication;

namespace SharpId.Infrastructure.OpenIdConnect;

/// <summary>Answers invalid_scope to authorization requests for the admin scope, which no user grants.</summary>
internal sealed class RejectAdminScopeForUsers : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>
{
    // Before scope permissions answer invalid_request for a client that lacks the scope.
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateAuthorizationRequestContext>()
            .UseSingletonHandler<RejectAdminScopeForUsers>()
            .SetOrder(ValidateScopePermissions.Descriptor.Order - 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Request.HasScope(AdminApi.Scope))
        {
            context.Reject(error: Errors.InvalidScope, description: $"{AdminApi.Scope} is only granted through client credentials.");
        }

        return ValueTask.CompletedTask;
    }
}
