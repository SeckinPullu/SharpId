using System.Text;

namespace SharpId.Application.Users;

/// <summary>A user whose credentials were accepted: the session they get carries the stamp, unless they must confirm their email first.</summary>
public sealed record AuthenticatedUser(Guid Id, string SecurityStamp, bool MustConfirmEmail)
{
    // Leaves the stamp out of ToString, since it is security state.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Id = {Id}, MustConfirmEmail = {MustConfirmEmail}");

        return true;
    }
}
