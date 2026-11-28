using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Authorization;

namespace SharpId.Application.Users;

internal static class PasswordChangeRevocation
{
    /// <summary>Revokes the user's tokens once a new password is saved; the saved password stands even when this fails.</summary>
    public static async Task RevokeAfterPasswordChangeAsync(this IUserGrantStore grants, Guid userId, ILogger logger)
    {
        // Called after the save, so no session holding the old stamp can be issued new tokens once these are revoked.
        // Not the request's token: a client that hangs up must not leave the old tokens valid.
        try
        {
            await grants.RevokeTokensAsync(userId, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Revoking the tokens of user {UserId} after a password change failed", userId);
        }
    }
}
