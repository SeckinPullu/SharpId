using FluentValidation;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Authorization;
using SharpId.Application.Common;
using SharpId.Application.Options;

namespace SharpId.Application.Clients;

/// <summary>Checks a client on its own; whether its scopes exist is checked by <see cref="ClientService"/>.</summary>
internal sealed class ClientRequestValidator : AbstractValidator<ClientRequest>
{
    public const int MaxDisplayNameLength = 200;

    private static readonly string[] UserScopes = [.. StandardScopes.All];

    public ClientRequestValidator(ServerOptions server)
    {
        ArgumentNullException.ThrowIfNull(server);

        RuleFor(request => request.ClientId)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode(ClientErrors.InvalidCode).WithMessage("Enter a client ID.")
            .Matches(NameRules.ClientIdPattern).WithErrorCode(ClientErrors.InvalidCode)
            .WithMessage("A client ID is 1 to 100 lowercase letters, digits, dots, hyphens or underscores, starting with a letter or digit.")
            .NotEqual(AdminApi.ClientId).WithErrorCode(ClientErrors.Reserved.Code).WithMessage("The client ID is reserved.");

        RuleFor(request => request.DisplayName)
            .MaximumLength(MaxDisplayNameLength).WithErrorCode(ClientErrors.InvalidCode)
            .WithMessage($"A display name is at most {MaxDisplayNameLength} characters long.");

        RuleFor(request => request.Type)
            .NotNull().WithErrorCode(ClientErrors.InvalidCode).WithMessage("Choose Public or Confidential.")
            .IsInEnum().WithErrorCode(ClientErrors.InvalidCode).WithMessage("Choose Public or Confidential.");

        RuleFor(request => request.ConsentType)
            .IsInEnum().WithErrorCode(ClientErrors.InvalidCode).WithMessage("Choose Explicit or Implicit.");

        RuleFor(request => request.GrantTypes)
            .NotEmpty().WithErrorCode(ClientErrors.InvalidCode).WithMessage("Allow at least one grant type.");

        RuleForEach(request => request.GrantTypes)
            .Must(grantType => GrantTypes.All.Contains(grantType)).WithErrorCode(ClientErrors.InvalidCode)
            .WithMessage($"A grant type is one of {string.Join(", ", GrantTypes.All)}.");

        RuleFor(request => request)
            .Must(request => request.Type == ClientType.Confidential || !Has(request, GrantTypes.ClientCredentials))
            .OverridePropertyName(nameof(ClientRequest.GrantTypes))
            .WithErrorCode(ClientErrors.InvalidCode).WithMessage("Client credentials need a confidential client.");

        RuleFor(request => request)
            .Must(request => !Has(request, GrantTypes.AuthorizationCode) || request.RedirectUris is { Count: > 0 })
            .OverridePropertyName(nameof(ClientRequest.RedirectUris))
            .WithErrorCode(ClientErrors.InvalidCode).WithMessage("The authorization code grant needs a redirect URI.");

        RuleFor(request => request)
            .Must(request => !Has(request, GrantTypes.RefreshToken) || Has(request, GrantTypes.AuthorizationCode))
            .OverridePropertyName(nameof(ClientRequest.GrantTypes))
            .WithErrorCode(ClientErrors.InvalidCode).WithMessage("The refresh token grant needs the authorization code grant.");

        // A client acting for itself has no user whose data these scopes would release.
        RuleFor(request => request)
            .Must(request => Has(request, GrantTypes.AuthorizationCode) || !(request.Scopes ?? []).Intersect(UserScopes).Any())
            .OverridePropertyName(nameof(ClientRequest.Scopes))
            .WithErrorCode(ClientErrors.InvalidCode)
            .WithMessage($"Without the authorization code grant a client cannot have {string.Join(", ", UserScopes)}.");

        RuleForEach(request => request.Scopes)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithErrorCode(ClientErrors.InvalidCode).WithMessage("A scope name cannot be empty.")
            .Matches(NameRules.ScopePattern).WithErrorCode(ClientErrors.InvalidCode).WithMessage("A scope name is not valid.")
            .NotEqual(AdminApi.Scope).WithErrorCode(ClientErrors.Reserved.Code).WithMessage("Only the admin client has this scope.");

        RuleForEach(request => request.RedirectUris)
            .Must(uri => RedirectUriRules.IsAllowed(uri, server.RequireHttps)).WithErrorCode(ClientErrors.InvalidCode)
            .WithMessage(RedirectUriMessage(server.RequireHttps));

        RuleForEach(request => request.PostLogoutRedirectUris)
            .Must(uri => RedirectUriRules.IsAllowed(uri, server.RequireHttps)).WithErrorCode(ClientErrors.InvalidCode)
            .WithMessage(RedirectUriMessage(server.RequireHttps));
    }

    private static bool Has(ClientRequest request, string grantType) => request.GrantTypes?.Contains(grantType) == true;

    private static string RedirectUriMessage(bool requireHttps) => requireHttps
        ? "A redirect URI is absolute, has no fragment, and uses https, http on a loopback host, or a private-use scheme such as com.example.app."
        : "A redirect URI is absolute, has no fragment, and uses https, http, or a private-use scheme such as com.example.app.";
}
