namespace SharpId.Domain.Entities;

/// <summary>A time-limited claim that lets one replica run a background job, and when the job is due next.</summary>
public sealed class JobLease
{
    public const int MaxNameLength = 64;
    public const int MaxHolderLength = 128;

    private JobLease()
    {
    }

    private JobLease(string name, DateTimeOffset nextRunAt)
    {
        Name = name;
        NextRunAt = nextRunAt;
        // Unlocked from the moment the job is due; avoids storing DateTimeOffset.MinValue.
        LockedUntil = nextRunAt;
        Version = Guid.NewGuid();
    }

    public string Name { get; private set; } = string.Empty;

    /// <summary>The replica running the job, or null while nobody does.</summary>
    public string? Holder { get; private set; }

    public DateTimeOffset LockedUntil { get; private set; }

    public DateTimeOffset NextRunAt { get; private set; }

    /// <summary>Changes on every write, so a replica saving a lease another replica changed meanwhile fails.</summary>
    public Guid Version { get; private set; }

    /// <summary>A lease for a job that has never run, due at <paramref name="nextRunAt"/>.</summary>
    public static JobLease Create(string name, DateTimeOffset nextRunAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, MaxNameLength, nameof(name));

        return new JobLease(name, nextRunAt);
    }

    /// <summary>Takes the lease when the job is due and nobody holds it; false otherwise.</summary>
    public bool TryAcquire(string holder, DateTimeOffset now, TimeSpan lockDuration)
    {
        RequireHolderName(holder);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lockDuration, TimeSpan.Zero);

        // An expired lock belongs to a replica that stopped without releasing it.
        if (NextRunAt > now || LockedUntil > now)
        {
            return false;
        }

        Holder = holder;
        LockedUntil = now + lockDuration;
        Version = Guid.NewGuid();

        return true;
    }

    /// <summary>Extends the lock while the job runs; false when <paramref name="holder"/> no longer holds it.</summary>
    public bool TryRenew(string holder, DateTimeOffset now, TimeSpan lockDuration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lockDuration, TimeSpan.Zero);

        if (!IsHeldBy(holder, now))
        {
            return false;
        }

        LockedUntil = now + lockDuration;
        Version = Guid.NewGuid();

        return true;
    }

    /// <summary>Releases the lease after a run and schedules the next one; false when <paramref name="holder"/> no longer holds it.</summary>
    public bool TryComplete(string holder, DateTimeOffset now, DateTimeOffset nextRunAt)
    {
        if (!IsHeldBy(holder, now))
        {
            return false;
        }

        NextRunAt = nextRunAt;
        Unlock(now);

        return true;
    }

    /// <summary>Releases the lease without a finished run, so the job stays due; false when <paramref name="holder"/> no longer holds it.</summary>
    public bool TryRelease(string holder, DateTimeOffset now)
    {
        if (!IsHeldBy(holder, now))
        {
            return false;
        }

        Unlock(now);

        return true;
    }

    private bool IsHeldBy(string holder, DateTimeOffset now)
    {
        RequireHolderName(holder);

        return Holder == holder && LockedUntil > now;
    }

    private void Unlock(DateTimeOffset now)
    {
        Holder = null;
        LockedUntil = now;
        Version = Guid.NewGuid();
    }

    private static void RequireHolderName(string holder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(holder);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(holder.Length, MaxHolderLength, nameof(holder));
    }
}
