using Microsoft.Extensions.Logging;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Options;
using SharpId.Domain;
using SharpId.Domain.Entities;

namespace SharpId.Application.Users;

/// <summary>The writes sign-in and the MFA flows share: counting a failure and saving after concurrent changes to the user.</summary>
internal sealed class UserWrites(IUserRepository users, IUnitOfWork unitOfWork, LockoutOptions lockout, ILogger logger)
{
    /// <summary>How often a write that follows a successful check is tried again after a concurrent write to the same user.</summary>
    public const int SuccessRetries = 3;

    public LockoutPolicy LockoutPolicy { get; } = new(lockout.MaxFailedAttempts, lockout.FailureWindow, lockout.Duration);

    public async Task RecordFailureAsync(User user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lockedOut = false;

        // Every conflict is another writer's progress, so within the attempts allowed a reread finds the lockout.
        await SaveWithRetryAsync(
            user,
            current =>
            {
                if (!current.IsActive || current.IsLockedOut(now))
                {
                    return false;
                }

                lockedOut = current.RecordFailedSignIn(now, LockoutPolicy);

                return true;
            },
            LockoutPolicy.MaxFailedAttempts,
            cancellationToken);

        if (lockedOut)
        {
            logger.LogInformation("User {UserId} locked out", user.Id);
        }
    }

    /// <summary>Applies the change and saves it, reading the user again after each concurrent write, and returns false when it could not settle.</summary>
    public async Task<bool> SaveWithRetryAsync(User user, Func<User, bool> change, int retries, CancellationToken cancellationToken)
    {
        for (var retry = 0; ; retry++)
        {
            // The change returns false when the user, as read, needs no write.
            if (!change(user))
            {
                return true;
            }

            try
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);

                return true;
            }
            catch (ConcurrencyConflictException)
            {
                // A failure here only for existing users would tell accounts apart, so the caller answers as for bad credentials.
                if (retry == retries)
                {
                    logger.LogWarning("Write for user {UserId} lost {Count} races in a row and was given up", user.Id, retries + 1);

                    return false;
                }

                if (!await users.ReloadAsync(user, cancellationToken))
                {
                    return false;
                }
            }
        }
    }
}
