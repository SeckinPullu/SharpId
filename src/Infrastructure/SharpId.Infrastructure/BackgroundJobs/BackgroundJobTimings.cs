namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>How often replicas look for due jobs and how leases are held; fixed in production and shortened by tests.</summary>
public sealed record BackgroundJobTimings
{
    public static BackgroundJobTimings Default { get; } = new();

    /// <summary>How often each replica checks whether a job is due.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>The largest random delay added to each check, so replicas do not ask at the same moment.</summary>
    public TimeSpan PollJitter { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>How long a lease stays locked without renewal; also absorbs clock differences between replicas.</summary>
    public TimeSpan LockDuration { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan RenewInterval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>How long a failed job waits before the next attempt.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMinutes(5);
}
