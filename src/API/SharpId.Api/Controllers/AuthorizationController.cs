using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using SharpId.Api.Authentication;
using SharpId.Api.Filters;
using SharpId.Api.Models;
using SharpId.Application.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;
using AuthorizationRequest = SharpId.Application.Authorization.AuthorizationRequest;

namespace SharpId.Api.Controllers;

/// <summary>The OpenID Connect endpoints that need the login UI; OpenIddict serves the others itself.</summary>
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AuthorizationController(AuthorizationService authorization, ILogger<AuthorizationController> logger) : Controller
{
    private const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;
    private const string AcceptButton = "submit.accept";
    private const string DenyButton = "submit.deny";
    private const string SignOutButton = "submit.signout";
    private const string AntiforgeryField = "__RequestVerificationToken";
    private const string LoginPath = "/account/login";

    [HttpGet("~/connect/authorize")]
    [HttpPost("~/connect/authorize")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Authorize(CancellationToken cancellationToken)
    {
        var request = await ReadRequestAsync();

        return await RespondAsync(await authorization.AuthorizeAsync(request, cancellationToken));
    }

    [Authorize]
    [HttpPost("~/connect/authorize")]
    [FormValueRequired(AcceptButton)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(CancellationToken cancellationToken)
    {
        var request = await ReadRequestAsync();

        return await RespondAsync(await authorization.GrantConsentAsync(request, cancellationToken));
    }

    [Authorize]
    [HttpPost("~/connect/authorize")]
    [FormValueRequired(DenyButton)]
    [ValidateAntiForgeryToken]
    public IActionResult Deny()
    {
        logger.LogInformation("User {UserId} denied consent", SessionCookie.UserId(User));

        // OpenIddict answers access_denied to the client.
        return Forbid(Scheme);
    }

    [Authorize(AuthenticationSchemes = Scheme)]
    [HttpGet("~/connect/userinfo")]
    [HttpPost("~/connect/userinfo")]
    [IgnoreAntiforgeryToken]
    [Produces("application/json")]
    public async Task<IActionResult> UserInfo(CancellationToken cancellationToken)
    {
        var claims = Guid.TryParse(User.GetClaim(Claims.Subject), out var userId)
            ? await authorization.GetUserInfoAsync(userId, [.. User.GetScopes()], cancellationToken)
            : null;

        if (claims is null)
        {
            return Challenge(Error(Errors.InvalidToken, "The access token belongs to a user who can no longer sign in."), Scheme);
        }

        return Ok(claims.ToDictionary(claim => claim.Type, JsonValue, StringComparer.Ordinal));
    }

    [HttpGet("~/connect/endsession")]
    [HttpPost("~/connect/endsession")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> EndSession()
    {
        var session = await SessionCookie.ReadAsync(HttpContext);

        // For end session requests, OpenIddict authenticates the id_token_hint it already validated.
        var hint = await HttpContext.AuthenticateAsync(Scheme);

        if (session is null || AuthorizationService.CanSignOutSilently(session.UserId, hint.Principal?.GetClaim(Claims.Subject)))
        {
            return await SignOutAsync();
        }

        return View("SignOut", new SignOutViewModel { Parameters = FormParameters() });
    }

    [HttpPost("~/connect/endsession")]
    [FormValueRequired(SignOutButton)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> ConfirmSignOut() => SignOutAsync();

    private async Task<IActionResult> SignOutAsync()
    {
        var userId = SessionCookie.UserId(User);
        await SessionCookie.SignOutAsync(HttpContext);

        if (userId is not null)
        {
            logger.LogInformation("User {UserId} signed out", userId);
        }

        // OpenIddict prefers the client's registered post_logout_redirect_uri over this one.
        return SignOut(new AuthenticationProperties { RedirectUri = LoginPath }, Scheme);
    }

    private async Task<AuthorizationRequest> ReadRequestAsync()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        return new AuthorizationRequest
        {
            ClientId = request.ClientId!,
            Scopes = [.. request.GetScopes()],
            Session = await SessionCookie.ReadAsync(HttpContext),
            PromptNone = request.HasPromptValue(PromptValues.None),
            PromptLogin = request.HasPromptValue(PromptValues.Login),
            PromptConsent = request.HasPromptValue(PromptValues.Consent),
            MaxAge = request.MaxAge is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
        };
    }

    private async Task<IActionResult> RespondAsync(AuthorizationDecision decision)
    {
        if (decision.EndSession)
        {
            await SessionCookie.SignOutAsync(HttpContext);
        }

        return decision switch
        {
            SignInRequired => Challenge(new AuthenticationProperties { RedirectUri = ReturnUrlWithoutLoginPrompt() }, SessionCookie.Scheme),
            AuthorizationRejected rejected => Forbid(Error(rejected.Error, rejected.Description), Scheme),
            ConsentRequired consent => View("Consent", new ConsentViewModel
            {
                ClientName = consent.ClientDisplayName,
                Scopes = consent.Scopes,
                Parameters = FormParameters(),
            }),
            AuthorizationApproved approved => SignIn(CreatePrincipal(approved.Grant), Scheme),
            _ => throw new InvalidOperationException($"Unknown authorization decision {decision.GetType().Name}."),
        };
    }

    private static ClaimsPrincipal CreatePrincipal(AuthorizationGrant grant)
    {
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, grant.UserId.ToString());

        if (grant.AuthenticatedAt is { } authenticatedAt)
        {
            identity.SetClaim(Claims.AuthenticationTime, authenticatedAt.ToUnixTimeSeconds());
        }

        foreach (var claim in grant.IdentityClaims)
        {
            identity.AddClaim(new Claim(claim.Type, claim.Value, ClaimValueType(claim.ValueType)));
        }

        identity.SetScopes(grant.Scopes);

        if (grant.ConsentId is not null)
        {
            identity.SetAuthorizationId(grant.ConsentId);
        }

        // Access tokens carry sub and the scopes only; personal data reaches the id_token alone.
        identity.SetDestinations(claim => claim.Type == Claims.Subject
            ? [Destinations.AccessToken, Destinations.IdentityToken]
            : [Destinations.IdentityToken]);

        return new ClaimsPrincipal(identity);
    }

    // After signing in, coming back with prompt=login would ask for the password forever.
    private string ReturnUrlWithoutLoginPrompt()
    {
        var parameters = RequestParameters()
            .Select(parameter => parameter.Key == Parameters.Prompt
                ? new KeyValuePair<string, StringValues>(parameter.Key, WithoutLogin(parameter.Value))
                : parameter)
            .Where(parameter => !StringValues.IsNullOrEmpty(parameter.Value));

        return Request.PathBase + Request.Path + QueryString.Create(parameters);
    }

    private static StringValues WithoutLogin(StringValues prompt) =>
        string.Join(' ', prompt.SelectMany(value => (value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(value => value != PromptValues.Login));

    private List<KeyValuePair<string, string?>> FormParameters() =>
        [.. RequestParameters().SelectMany(parameter => parameter.Value.Select(value => new KeyValuePair<string, string?>(parameter.Key, value)))];

    private IEnumerable<KeyValuePair<string, StringValues>> RequestParameters() =>
        (Request.HasFormContentType ? (IEnumerable<KeyValuePair<string, StringValues>>)Request.Form : Request.Query)
            .Where(parameter => parameter.Key is not (AntiforgeryField or AcceptButton or DenyButton or SignOutButton));

    private static AuthenticationProperties Error(string error, string description) => new(new Dictionary<string, string?>
    {
        [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
    });

    private static string ClaimValueType(UserClaimValueType type) => type switch
    {
        UserClaimValueType.Boolean => ClaimValueTypes.Boolean,
        UserClaimValueType.Integer => ClaimValueTypes.Integer64,
        _ => ClaimValueTypes.String,
    };

    private static object JsonValue(UserClaim claim) => claim.ValueType switch
    {
        UserClaimValueType.Boolean => bool.Parse(claim.Value),
        UserClaimValueType.Integer => long.Parse(claim.Value, CultureInfo.InvariantCulture),
        _ => claim.Value,
    };
}
