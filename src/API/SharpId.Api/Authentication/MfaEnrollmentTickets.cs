using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using SharpId.Application.Authorization;

namespace SharpId.Api.Authentication;

/// <summary>Carries the secret of an enrollment in a page's hidden field, bound to the user and valid for a short while only.</summary>
public sealed class MfaEnrollmentTickets(IDataProtectionProvider provider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private const char Separator = '|';

    private readonly ITimeLimitedDataProtector _protector =
        provider.CreateProtector("SharpId.Account.MfaEnrollment").ToTimeLimitedDataProtector();

    public string Issue(Guid userId, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);

        return _protector.Protect(SubjectIdentifier.For(userId) + Separator + secret, Lifetime);
    }

    /// <summary>The secret the ticket carries for this user, or null when it is missing, altered, expired or another user's.</summary>
    public string? Read(string? ticket, Guid userId)
    {
        if (string.IsNullOrEmpty(ticket))
        {
            return null;
        }

        try
        {
            var parts = _protector.Unprotect(ticket).Split(Separator, 2);

            return parts.Length == 2 && SubjectIdentifier.Parse(parts[0]) == userId && parts[1].Length > 0 ? parts[1] : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
