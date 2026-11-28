namespace SharpId.Domain;

/// <summary>How many wrong passwords within the failure window lock a user, and for how long.</summary>
public sealed record LockoutPolicy
{
    public LockoutPolicy(int maxFailedAttempts, TimeSpan failureWindow, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFailedAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(failureWindow, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);

        MaxFailedAttempts = maxFailedAttempts;
        FailureWindow = failureWindow;
        Duration = duration;
    }

    public int MaxFailedAttempts { get; }

    /// <summary>A failure older than this, measured from the last one, no longer counts.</summary>
    public TimeSpan FailureWindow { get; }

    public TimeSpan Duration { get; }
}
