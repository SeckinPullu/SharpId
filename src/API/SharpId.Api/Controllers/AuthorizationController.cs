using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using SharpId.Api.Authentication;
using SharpId.Api.Filters;
using SharpId.Api.Hosting;
using SharpId.Api.Models;
using SharpId.Application.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;
using AuthorizationRequest = SharpId.Application.Authorization.AuthorizationRequest;

namespace SharpId.Api.Controllers;

/// <summary>The OpenID Connect endpoints SharpId decides on; OpenIddict serves discovery and JWKS itself.</summary>
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AuthorizationController(
    AuthorizationService authorization,
    TokenService tokens,
    ILogger<AuthorizationController> logger) : Controller
{
    private const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;
    private const string AcceptButton = "submit.accept";
    private const string DenyButton = "submit.deny";
    private const string SignOutButton = "submit.signout";
    private const string AntiforgeryField = "__RequestVerificationToken";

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

    [HttpPost("~/connect/token")]
    [EnableRateLimiting(RateLimiting.TokenPolicy)]
    [IgnoreAntiforgeryToken]
    [Produces("application/json")]
    public async Task<IActionResult> Exchange(CancellationToken cancellationToken)
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        if (request.IsClientCredentialsGrantType())
        {
            return ExchangeClientCredentials(request);
        }

        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
        {
            throw new InvalidOperationException($"The grant type {request.GrantType} is not enabled.");
        }

        // OpenIddict already validated the code or refresh token; its principal carries the grant.
        var principal = (await HttpContext.AuthenticateAsync(Scheme)).Principal
            ?? throw new InvalidOperationException("The token principal cannot be retrieved.");
        var claims = SubjectIdentifier.Parse(principal.GetClaim(Claims.Subject)) is { } userId
            ? await tokens.ExchangeForUserAsync(userId, request.ClientId!, [.. principal.GetScopes()], cancellationToken)
            : null;

        if (claims is null)
        {
            return Forbid(Error(TokenErrors.InvalidGrant, "The grant belongs to a user who can no longer sign in."), Scheme);
        }

        return SignIn(WithFreshClaims(principal, claims), Scheme);
    }

    [Authorize(AuthenticationSchemes = Scheme)]
    [HttpGet("~/connect/userinfo")]
    [HttpPost("~/connect/userinfo")]
    [IgnoreAntiforgeryToken]
    [Produces("application/json")]
    public async Task<IActionResult> UserInfo(CancellationToken cancellationToken)
    {
        var claims = SubjectIdentifier.Parse(User.GetClaim(Claims.Subject)) is { } userId
            ? await authorization.GetUserInfoAsync(userId, [.. User.GetScopes()], cancellationToken)
            : null;

        if (claims is null)
        {
            return Challenge(Error(Errors.InvalidToken, "The access token belongs to a user who can no longer sign in."), Scheme);
        }

        return Ok(claims.ToDictionary(claim => claim.Type, claim => Typed(claim).JsonValue, StringComparer.Ordinal));
    }

    [HttpGet("~/connect/endsession")]
    [HttpPost("~/connect/endsession")]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> EndSession()
    {
        var session = await SessionCookie.ReadAsync(HttpContext);

        // For end session requests, OpenIddict authenticates the id_token_hint it already validated.
        var hint = await HttpContext.AuthenticateAsync(Scheme);

        if (session is null || session.HasSubject(hint.Principal?.GetClaim(Claims.Subject)))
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
        await SessionCookie.SignOutAsync(HttpContext, logger);

        // OpenIddict prefers the client's registered post_logout_redirect_uri over this one.
        return SignOut(new AuthenticationProperties { RedirectUri = SessionCookie.LoginPath }, Scheme);
    }

    // TokenService already refused user-only scopes while OpenIddict validated the request.
    private SignInResult ExchangeClientCredentials(OpenIddictRequest request)
    {
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);

        // The client acts for itself, so it is the subject.
        identity.SetClaim(Claims.Subject, request.ClientId);
        identity.SetScopes(request.GetScopes());
        identity.SetDestinations(_ => [Destinations.AccessToken]);

        return SignIn(new ClaimsPrincipal(identity), Scheme);
    }

    // Keeps the grant, its scopes, authorization, auth_time and amr, and replaces the personal data and roles with what the user has now.
    private static ClaimsPrincipal WithFreshClaims(ClaimsPrincipal principal, UserTokenClaims claims)
    {
        var identity = new ClaimsIdentity(
            principal.Claims.Where(claim => !UserClaims.ScopedTypes.Contains(claim.Type) && claim.Type != Claims.Role),
            TokenValidationParameters.DefaultAuthenticationType,
            Claims.Name,
            Claims.Role);

        AddUserClaims(identity, claims);

        return new ClaimsPrincipal(identity);
    }

    private async Task<AuthorizationRequest> ReadRequestAsync()
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        return new AuthorizationRequest
        {
            ClientId = request.ClientId!,
            Scopes = [.. request.GetScopes()],
            Resource = request.GetResources().SingleOrDefault(),
            RedirectUri = request.RedirectUri,
            Session = await SessionCookie.ReadAsync(HttpContext),
            Prompts = new RequestedPrompts(
                None: request.HasPromptValue(PromptValues.None),
                Login: request.HasPromptValue(PromptValues.Login),
                Consent: request.HasPromptValue(PromptValues.Consent)),
            MaxAge = request.MaxAge is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
        };
    }

    private async Task<IActionResult> RespondAsync(AuthorizationDecision decision)
    {
        if (decision.EndSession)
        {
            await SessionCookie.SignOutAsync(HttpContext, logger);
        }

        return decision switch
        {
            SignInRequired => Challenge(new AuthenticationProperties { RedirectUri = ReturnUrlAfterSignIn() }, SessionCookie.Scheme),
            AuthorizationRejected rejected => Forbid(Error(rejected.Error, rejected.Description), Scheme),
            ConsentRequired consent => View("Consent", new ConsentViewModel
            {
                ClientName = consent.ClientDisplayName,
                Origin = consent.Origin,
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
        identity.SetClaim(Claims.Subject, SubjectIdentifier.For(grant.UserId));

        if (grant.AuthenticatedAt is { } authenticatedAt)
        {
            identity.SetClaim(Claims.AuthenticationTime, authenticatedAt.ToUnixTimeSeconds());
        }

        // A JSON array like role, which the destinations below keep in the id_token alone.
        identity.AddClaim(new Claim(Claims.AuthenticationMethodReference, JsonSerializer.Serialize(grant.Amr), JsonClaimValueTypes.JsonArray));
        identity.SetScopes(grant.Scopes);

        if (grant.ConsentId is not null)
        {
            identity.SetAuthorizationId(grant.ConsentId);
        }

        AddUserClaims(identity, grant.Claims);

        return new ClaimsPrincipal(identity);
    }

    private static void AddUserClaims(ClaimsIdentity identity, UserTokenClaims claims)
    {
        foreach (var claim in claims.IdentityClaims)
        {
            identity.AddClaim(new Claim(claim.Type, claim.Value, Typed(claim).ClaimValueType));
        }

        // A JSON array even for one role, so resource servers always read a list.
        if (claims.Roles.Count > 0)
        {
            identity.AddClaim(new Claim(Claims.Role, JsonSerializer.Serialize(claims.Roles), JsonClaimValueTypes.JsonArray));
        }

        // Access tokens carry sub, the scopes and the roles; personal data reaches the id_token alone.
        identity.SetDestinations(claim => claim.Type switch
        {
            Claims.Subject => [Destinations.AccessToken, Destinations.IdentityToken],
            Claims.Role => [Destinations.AccessToken],
            _ => [Destinations.IdentityToken],
        });
    }

    // After signing in, coming back with prompt=login or max_age would ask for the password forever.
    private string ReturnUrlAfterSignIn()
    {
        var parameters = RequestParameters()
            .Where(parameter => parameter.Key != Parameters.MaxAge)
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

    private static (string ClaimValueType, object JsonValue) Typed(UserClaim claim) => claim.ValueType switch
    {
        UserClaimValueType.Boolean => (ClaimValueTypes.Boolean, bool.Parse(claim.Value)),
        UserClaimValueType.Integer => (ClaimValueTypes.Integer64, long.Parse(claim.Value, CultureInfo.InvariantCulture)),
        _ => (ClaimValueTypes.String, claim.Value),
    };
}
