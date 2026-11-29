using System.Text;

namespace SharpId.Application.Users;

/// <summary>A user whose password was accepted: the session they get carries the stamp, unless they must confirm their email or pass the MFA challenge first.</summary>
public sealed record AuthenticatedUser(Guid Id, string SecurityStamp, bool MustConfirmEmail, bool MustChallengeMfa = false)
{
    // Leaves the stamp out of ToString, since it is security state.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Id = {Id}, MustConfirmEmail = {MustConfirmEmail}, MustChallengeMfa = {MustChallengeMfa}");

        return true;
    }
}
