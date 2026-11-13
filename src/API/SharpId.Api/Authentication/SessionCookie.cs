using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using SharpId.Application.Authorization;

namespace SharpId.Api.Authentication;

/// <summary>Writes and reads the session cookie, which holds <c>sub</c> and the time of sign-in only.</summary>
internal static class SessionCookie
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string LoginPath = "/account/login";

    private const string SubjectClaim = UserClaims.Subject;

    // Kept outside the claims because sliding expiration renews IssuedUtc on every refresh.
    private const string AuthenticatedAtItem = "sharpid.authenticated_at";

    public static Task SignInAsync(HttpContext context, Guid userId, DateTimeOffset now)
    {
        var identity = new ClaimsIdentity(
            [new Claim(SubjectClaim, SubjectIdentifier.For(userId))], Scheme, SubjectClaim, ClaimsIdentity.DefaultRoleClaimType);
        var properties = new AuthenticationProperties { IsPersistent = false };
        properties.Items[AuthenticatedAtItem] = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        return context.SignInAsync(Scheme, new ClaimsPrincipal(identity), properties);
    }

    /// <summary>Ends the session and logs which user it belonged to.</summary>
    public static async Task SignOutAsync(HttpContext context, ILogger logger)
    {
        var userId = UserId(context.User);
        await context.SignOutAsync(Scheme);

        if (userId is not null)
        {
            logger.LogInformation("User {UserId} signed out", userId);
        }
    }

    public static Guid? UserId(ClaimsPrincipal principal) => SubjectIdentifier.Parse(principal.FindFirstValue(SubjectClaim));

    /// <summary>The session behind the cookie, or null when there is none.</summary>
    public static async Task<UserSession?> ReadAsync(HttpContext context)
    {
        var result = await context.AuthenticateAsync(Scheme);

        if (!result.Succeeded || UserId(result.Principal) is not { } userId)
        {
            return null;
        }

        var authenticatedAt = result.Properties.Items.TryGetValue(AuthenticatedAtItem, out var value)
            && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : (DateTimeOffset?)null;

        return new UserSession(userId, authenticatedAt);
    }
}
