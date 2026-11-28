using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using SharpId.Application.Authorization;

namespace SharpId.Api.Authentication;

/// <summary>Names the user on the resend button of a page shown without a session, for a short while only.</summary>
public sealed class ConfirmationTickets(IDataProtectionProvider provider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly ITimeLimitedDataProtector _protector =
        provider.CreateProtector("SharpId.Account.ConfirmationTicket").ToTimeLimitedDataProtector();

    public string Issue(Guid userId) => _protector.Protect(SubjectIdentifier.For(userId), Lifetime);

    /// <summary>The user the ticket names, or null when it is missing, altered or expired.</summary>
    public Guid? Read(string? ticket)
    {
        if (string.IsNullOrEmpty(ticket))
        {
            return null;
        }

        try
        {
            return SubjectIdentifier.Parse(_protector.Unprotect(ticket));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
