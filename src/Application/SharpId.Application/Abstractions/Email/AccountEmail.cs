using System.Text;
using SharpId.Domain.Entities;

namespace SharpId.Application.Abstractions.Email;

/// <summary>An email that carries a user token: a confirmation link or a password reset link.</summary>
public sealed record AccountEmail(UserTokenPurpose Purpose, Guid UserId, string To, string Token)
{
    // Leaves the address and the token out of ToString, so neither reaches a log or an exception message.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Purpose = {Purpose}, UserId = {UserId}");

        return true;
    }
}
