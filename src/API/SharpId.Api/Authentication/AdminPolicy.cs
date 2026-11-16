using Microsoft.AspNetCore.Authorization;
using OpenIddict.Abstractions;
using SharpId.Application.Authorization;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Api.Authentication;

/// <summary>Bearer tokens for the Admin API: issued here for the sharpid resource, with the admin scope.</summary>
internal static class AdminPolicy
{
    public const string Name = "AdminApi";

    public static void Configure(AuthorizationPolicyBuilder policy) =>
        policy
            .AddAuthenticationSchemes(OpenIdConnectServerRegistration.ValidationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.HasScope(AdminApi.Scope));
}
