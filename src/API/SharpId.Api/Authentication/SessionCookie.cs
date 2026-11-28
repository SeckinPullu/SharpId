using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using SharpId.Application.Authorization;

namespace SharpId.Api.Authentication;

/// <summary>Writes and reads the session cookie, which holds <c>sub</c>, the security stamp and the time of sign-in only.</summary>
internal static class SessionCookie
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string LoginPath = "/account/login";

    private const string SubjectClaim = UserClaims.Subject;
    private const string SecurityStampClaim = "sharpid.security_stamp";

    // Kept outside the claims because sliding expiration renews IssuedUtc on every refresh.
    private const string AuthenticatedAtItem = "sharpid.authenticated_at";

    public static Task SignInAsync(HttpContext context, Guid userId, string securityStamp, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(securityStamp);

        var identity = new ClaimsIdentity(
            [new Claim(SubjectClaim, SubjectIdentifier.For(userId)), new Claim(SecurityStampClaim, securityStamp)],
            Scheme,
            SubjectClaim,
            ClaimsIdentity.DefaultRoleClaimType);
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

    /// <summary>Rejects cookies written before sessions carried the stamp, so they cannot outlive a password change.</summary>
    public static async Task RejectWithoutStampAsync(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.Principal?.FindFirstValue(SecurityStampClaim)))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(Scheme);
        }
    }

    public static Guid? UserId(ClaimsPrincipal principal) => SubjectIdentifier.Parse(principal.FindFirstValue(SubjectClaim));

    /// <summary>The session behind the cookie, or null when there is none.</summary>
    public static async Task<UserSession?> ReadAsync(HttpContext context)
    {
        var result = await context.AuthenticateAsync(Scheme);

        if (!result.Succeeded
            || UserId(result.Principal) is not { } userId
            || result.Principal.FindFirstValue(SecurityStampClaim) is not { Length: > 0 } securityStamp)
        {
            return null;
        }

        var authenticatedAt = result.Properties.Items.TryGetValue(AuthenticatedAtItem, out var value)
            && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : (DateTimeOffset?)null;

        return new UserSession(userId, authenticatedAt, securityStamp);
    }
}
