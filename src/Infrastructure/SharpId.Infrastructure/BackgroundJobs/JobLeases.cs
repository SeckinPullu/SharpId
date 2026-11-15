using Microsoft.Extensions.DependencyInjection;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;

namespace SharpId.Infrastructure.BackgroundJobs;

/// <summary>Takes, renews and gives back job leases for this replica, each change in a scope and save of its own.</summary>
internal sealed class JobLeases(IServiceScopeFactory scopeFactory, BackgroundJobTimings timings, TimeProvider timeProvider)
{
    /// <summary>Identifies this replica in the lease table; neither secret nor personal data.</summary>
    public string Holder { get; } = HolderName();

    /// <summary>True when this replica took the lease; false when the job is not due or another replica holds or won it.</summary>
    public async Task<bool> TryAcquireAsync(string name, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRepository<JobLease>>();
        var now = timeProvider.GetUtcNow();
        var lease = await repository.FindByIdAsync(name, cancellationToken);

        if (lease is null)
        {
            // A job without a row has never run anywhere, so it is due at once; racing inserts collide on the name.
            lease = JobLease.Create(name, now);
            await repository.AddAsync(lease, cancellationToken);
        }

        return lease.TryAcquire(Holder, now, timings.LockDuration) && await TrySaveAsync(scope, cancellationToken);
    }

    public Task<bool> TryRenewAsync(string name, CancellationToken cancellationToken) =>
        TryChangeAsync(name, (lease, now) => lease.TryRenew(Holder, now, timings.LockDuration), cancellationToken);

    /// <summary>Gives the lease back after a run, due again after <paramref name="delay"/>.</summary>
    public Task<bool> TryCompleteAsync(string name, TimeSpan delay, CancellationToken cancellationToken) =>
        TryChangeAsync(name, (lease, now) => lease.TryComplete(Holder, now, now + delay), cancellationToken);

    /// <summary>Gives the lease back without a finished run, so another replica can run the job soon.</summary>
    public Task<bool> TryReleaseAsync(string name, CancellationToken cancellationToken) =>
        TryChangeAsync(name, (lease, now) => lease.TryRelease(Holder, now), cancellationToken);

    private async Task<bool> TryChangeAsync(string name, Func<JobLease, DateTimeOffset, bool> change, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var lease = await scope.ServiceProvider.GetRequiredService<IRepository<JobLease>>().FindByIdAsync(name, cancellationToken);

        return lease is not null && change(lease, timeProvider.GetUtcNow()) && await TrySaveAsync(scope, cancellationToken);
    }

    private static async Task<bool> TrySaveAsync(AsyncServiceScope scope, CancellationToken cancellationToken)
    {
        try
        {
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(cancellationToken);

            return true;
        }
        // Another replica changed or created the lease since it was read.
        catch (Exception exception) when (exception is ConcurrencyConflictException or UniqueConstraintViolationException)
        {
            return false;
        }
    }

    private static string HolderName()
    {
        var name = $"{Environment.MachineName}:{Guid.NewGuid():N}";

        return name.Length <= JobLease.MaxHolderLength ? name : name[^JobLease.MaxHolderLength..];
    }
}
