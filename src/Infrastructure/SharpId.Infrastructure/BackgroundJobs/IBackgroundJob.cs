namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>Work that one replica at a time runs on a schedule, under a database lease.</summary>
public interface IBackgroundJob
{
    /// <summary>The lease name, unique per job and stable across releases.</summary>
    string Name { get; }

    /// <summary>The time from one finished run to the next, across all replicas.</summary>
    TimeSpan Interval { get; }

    /// <summary>Runs the job once; the token is cancelled when the host stops or the lease is lost.</summary>
    Task RunAsync(CancellationToken cancellationToken);
}
