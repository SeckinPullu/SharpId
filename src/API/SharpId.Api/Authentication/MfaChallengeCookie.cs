using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using SharpId.Application.Authorization;
using SharpId.Application.Options;

namespace SharpId.Api.Authentication;

/// <summary>Carries a user who gave the right password from the login page to the MFA challenge, for a few minutes only.</summary>
public sealed class MfaChallengeCookie(IDataProtectionProvider provider, ServerOptions server, TimeProvider timeProvider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private const string BaseName = "sharpid-mfa";

    // The expiry sits in the payload and is read against the application clock, which Data Protection's own lifetimes would not follow.
    private readonly IDataProtector _protector = provider.CreateProtector("SharpId.Account.MfaChallenge");

    // The __Host- prefix needs the Secure flag, so plain HTTP local development drops both, as the session cookie does.
    public string Name => server.RequireHttps ? "__Host-" + BaseName : BaseName;

    public void Issue(HttpContext context, Guid userId, string securityStamp, string returnUrl)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrEmpty(securityStamp);

        var payload = JsonSerializer.Serialize(new Payload(
            SubjectIdentifier.For(userId), securityStamp, returnUrl, (timeProvider.GetUtcNow() + Lifetime).ToUnixTimeSeconds()));
        context.Response.Cookies.Append(Name, _protector.Protect(payload), Options(context, Lifetime));
    }

    /// <summary>The challenge the cookie carries, or null when it is missing, altered or expired.</summary>
    public MfaChallenge? Read(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Request.Cookies.TryGetValue(Name, out var value) || string.IsNullOrEmpty(value))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(value));

            return payload is { SecurityStamp.Length: > 0 }
                && timeProvider.GetUtcNow().ToUnixTimeSeconds() < payload.ExpiresAt
                && SubjectIdentifier.Parse(payload.Subject) is { } userId
                ? new MfaChallenge(userId, payload.SecurityStamp, payload.ReturnUrl ?? "/")
                : null;
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            return null;
        }
    }

    public void Drop(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.Cookies.Delete(Name, Options(context, null));
    }

    private CookieOptions Options(HttpContext context, TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = server.RequireHttps || context.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = maxAge,
        IsEssential = true,
    };

    private sealed record Payload(string Subject, string SecurityStamp, string? ReturnUrl, long ExpiresAt);
}

/// <summary>The user an MFA challenge is for, the stamp they had when they gave the password, and where they were going.</summary>
public sealed record MfaChallenge(Guid UserId, string SecurityStamp, string ReturnUrl)
{
    // Leaves the stamp out of ToString, since it is security state.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"UserId = {UserId}");

        return true;
    }
}
