using SharpId.Domain.Entities;

namespace SharpId.Domain.UnitTests;

public sealed class JobLeaseTests
{
    private const string Holder = "host-a";
    private const string Other = "host-b";

    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Lock = TimeSpan.FromMinutes(5);

    [Fact]
    public void A_new_lease_is_due_and_unlocked()
    {
        var lease = JobLease.Create("token-pruning", Now);

        Assert.Equal("token-pruning", lease.Name);
        Assert.Null(lease.Holder);
        Assert.Equal(Now, lease.NextRunAt);
        Assert.True(lease.LockedUntil <= Now);
        Assert.NotEqual(Guid.Empty, lease.Version);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Create_rejects_a_blank_name(string name) =>
        Assert.ThrowsAny<ArgumentException>(() => JobLease.Create(name, Now));

    [Fact]
    public void Create_rejects_a_name_longer_than_the_column() =>
        Assert.ThrowsAny<ArgumentException>(() => JobLease.Create(new string('j', JobLease.MaxNameLength + 1), Now));

    [Fact]
    public void Acquiring_a_due_lease_locks_it_for_the_holder_and_changes_the_version()
    {
        var lease = JobLease.Create("job", Now);
        var version = lease.Version;

        Assert.True(lease.TryAcquire(Holder, Now, Lock));

        Assert.Equal(Holder, lease.Holder);
        Assert.Equal(Now + Lock, lease.LockedUntil);
        Assert.NotEqual(version, lease.Version);
    }

    [Fact]
    public void A_lease_that_is_not_due_cannot_be_acquired()
    {
        var lease = JobLease.Create("job", Now.AddHours(1));
        var version = lease.Version;

        Assert.False(lease.TryAcquire(Holder, Now, Lock));
        Assert.Null(lease.Holder);
        Assert.Equal(version, lease.Version);
    }

    [Fact]
    public void A_locked_lease_cannot_be_acquired_by_anyone_until_the_lock_expires()
    {
        var lease = Acquired();

        Assert.False(lease.TryAcquire(Other, Now.AddMinutes(4), Lock));
        Assert.False(lease.TryAcquire(Holder, Now.AddMinutes(4), Lock));
        Assert.True(lease.TryAcquire(Other, Now + Lock, Lock));
        Assert.Equal(Other, lease.Holder);
    }

    [Fact]
    public void Renewing_extends_the_lock_for_the_holder_only()
    {
        var lease = Acquired();
        var version = lease.Version;

        Assert.False(lease.TryRenew(Other, Now.AddMinutes(1), Lock));
        Assert.Equal(version, lease.Version);

        Assert.True(lease.TryRenew(Holder, Now.AddMinutes(1), Lock));
        Assert.Equal(Now.AddMinutes(1) + Lock, lease.LockedUntil);
        Assert.NotEqual(version, lease.Version);
    }

    [Fact]
    public void An_expired_lock_cannot_be_renewed()
    {
        var lease = Acquired();

        Assert.False(lease.TryRenew(Holder, Now + Lock, Lock));
    }

    [Fact]
    public void Completing_unlocks_and_schedules_the_next_run()
    {
        var lease = Acquired();
        var finished = Now.AddMinutes(2);

        Assert.True(lease.TryComplete(Holder, finished, finished.AddHours(1)));

        Assert.Null(lease.Holder);
        Assert.Equal(finished, lease.LockedUntil);
        Assert.Equal(finished.AddHours(1), lease.NextRunAt);
        Assert.False(lease.TryAcquire(Other, finished.AddMinutes(59), Lock));
        Assert.True(lease.TryAcquire(Other, finished.AddHours(1), Lock));
    }

    [Fact]
    public void Releasing_unlocks_and_keeps_the_job_due()
    {
        var lease = Acquired();

        Assert.True(lease.TryRelease(Holder, Now.AddMinutes(1)));

        Assert.Null(lease.Holder);
        Assert.True(lease.TryAcquire(Other, Now.AddMinutes(1), Lock));
    }

    [Fact]
    public void Only_the_holder_can_complete_or_release()
    {
        var lease = Acquired();

        Assert.False(lease.TryComplete(Other, Now, Now.AddHours(1)));
        Assert.False(lease.TryRelease(Other, Now));
        Assert.Equal(Holder, lease.Holder);
    }

    [Fact]
    public void Holder_names_longer_than_the_column_are_rejected() =>
        Assert.ThrowsAny<ArgumentException>(() =>
            JobLease.Create("job", Now).TryAcquire(new string('h', JobLease.MaxHolderLength + 1), Now, Lock));

    private static JobLease Acquired()
    {
        var lease = JobLease.Create("job", Now);
        Assert.True(lease.TryAcquire(Holder, Now, Lock));

        return lease;
    }
}
