using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.BackgroundJobs;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Infrastructure.UnitTests;

public sealed class BackgroundJobServiceTests
{
    private const string JobName = "test-job";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static readonly BackgroundJobTimings Timings = new()
    {
        PollInterval = TimeSpan.FromMilliseconds(20),
        PollJitter = TimeSpan.Zero,
        LockDuration = TimeSpan.FromSeconds(5),
        RenewInterval = TimeSpan.FromMilliseconds(20),
        RetryDelay = TimeSpan.FromHours(1),
    };

    private readonly Dictionary<string, JobLease> _leases = [];
    private readonly IRepository<JobLease> _repository = Substitute.For<IRepository<JobLease>>();
    private readonly ServerKeyRing _ring = new();

    public BackgroundJobServiceTests()
    {
        _repository.FindByIdAsync(Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(call => _leases.GetValueOrDefault((string)call.Arg<object>()));
        _repository.AddAsync(Arg.Any<JobLease>(), Arg.Any<CancellationToken>())
            .Returns(call => { _leases.Add(call.Arg<JobLease>().Name, call.Arg<JobLease>()); return Task.CompletedTask; });
        _ring.Load(
            [ServerKeyMaterial.ToSigningCredentials(ServerKeyMaterial.Generate(ServerKeyPurpose.Signing))],
            [ServerKeyMaterial.ToEncryptingCredentials(ServerKeyMaterial.Generate(ServerKeyPurpose.Encryption))]);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_due_job_runs_once_and_is_scheduled_after_its_interval()
    {
        var job = new TestJob(TimeSpan.FromHours(1), _ => Task.CompletedTask);

        await RunUntilAsync(job, () => job.Runs == 1 && _leases[JobName].Holder is null);

        var lease = _leases[JobName];
        Assert.InRange(lease.NextRunAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
        Assert.Equal(1, job.Runs);
    }

    [Fact]
    public async Task A_job_that_is_not_due_does_not_run()
    {
        _leases[JobName] = JobLease.Create(JobName, DateTimeOffset.UtcNow.AddHours(1));
        var job = new TestJob(TimeSpan.FromHours(1), _ => Task.CompletedTask);

        await RunForAsync(job, TimeSpan.FromMilliseconds(300));

        Assert.Equal(0, job.Runs);
    }

    [Fact]
    public async Task A_job_held_by_another_replica_does_not_run()
    {
        var lease = JobLease.Create(JobName, DateTimeOffset.UtcNow);
        lease.TryAcquire("other-replica", DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        _leases[JobName] = lease;
        var job = new TestJob(TimeSpan.FromHours(1), _ => Task.CompletedTask);

        await RunForAsync(job, TimeSpan.FromMilliseconds(300));

        Assert.Equal(0, job.Runs);
    }

    [Fact]
    public async Task A_failing_job_is_tried_again_after_the_retry_delay()
    {
        var job = new TestJob(TimeSpan.FromMinutes(1), _ => throw new InvalidOperationException("boom"));

        await RunUntilAsync(job, () => job.Runs == 1 && _leases[JobName].Holder is null);

        Assert.InRange(_leases[JobName].NextRunAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task A_job_whose_lease_another_replica_took_is_cancelled()
    {
        var cancelled = new TaskCompletionSource();
        var job = new TestJob(TimeSpan.FromHours(1), async token =>
        {
            // Another replica takes the lease after this one's lock looked expired to it.
            var lease = _leases[JobName];
            typeof(JobLease).GetProperty(nameof(JobLease.Holder))!.SetValue(lease, "other-replica");

            try
            {
                await Task.Delay(Timeout, token);
            }
            catch (OperationCanceledException)
            {
                cancelled.SetResult();
                throw;
            }
        });

        await RunUntilAsync(job, () => cancelled.Task.IsCompleted);

        Assert.Equal("other-replica", _leases[JobName].Holder);
    }

    [Fact]
    public async Task A_renewal_that_fails_cancels_the_run()
    {
        var cancelled = new TaskCompletionSource();
        var job = new TestJob(TimeSpan.FromHours(1), async token =>
        {
            // The database stops answering while the job runs.
            _repository.FindByIdAsync(Arg.Any<object>(), Arg.Any<CancellationToken>())
                .Returns<JobLease?>(_ => throw new InvalidOperationException("database down"));

            try
            {
                await Task.Delay(Timeout, token);
            }
            catch (OperationCanceledException)
            {
                cancelled.SetResult();
                throw;
            }
        });

        await RunUntilAsync(job, () => cancelled.Task.IsCompleted);
    }

    [Fact]
    public async Task Stopping_during_a_run_gives_the_lease_back_and_keeps_the_job_due()
    {
        var started = new TaskCompletionSource();
        var job = new TestJob(TimeSpan.FromHours(1), async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout, token);
        });
        using var service = Service(job);

        await service.StartAsync(Cancellation);
        await started.Task.WaitAsync(Timeout, Cancellation);
        await service.StopAsync(Cancellation);

        var lease = _leases[JobName];
        Assert.Null(lease.Holder);
        Assert.True(lease.NextRunAt <= DateTimeOffset.UtcNow);
    }

    private async Task RunUntilAsync(TestJob job, Func<bool> done)
    {
        using var service = Service(job);
        await service.StartAsync(Cancellation);

        var deadline = DateTimeOffset.UtcNow + Timeout;

        while (!done() && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(10, Cancellation);
        }

        await service.StopAsync(Cancellation);
        Assert.True(done(), "The job did not reach the expected state in time.");
    }

    private async Task RunForAsync(TestJob job, TimeSpan duration)
    {
        using var service = Service(job);
        await service.StartAsync(Cancellation);
        await Task.Delay(duration, Cancellation);
        await service.StopAsync(Cancellation);
    }

    private BackgroundJobService Service(IBackgroundJob job)
    {
        var services = new ServiceCollection()
            .AddScoped(_ => _repository)
            .AddScoped(_ => Substitute.For<IUnitOfWork>())
            .BuildServiceProvider();
        var leases = new JobLeases(services.GetRequiredService<IServiceScopeFactory>(), Timings, TimeProvider.System);

        return new BackgroundJobService(job, leases, _ring, Timings, TimeProvider.System, NullLogger<BackgroundJobService>.Instance);
    }

    private sealed class TestJob(TimeSpan interval, Func<CancellationToken, Task> run) : IBackgroundJob
    {
        private int _runs;

        public int Runs => _runs;

        public string Name => JobName;

        public TimeSpan Interval => interval;

        public Task RunAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _runs);

            return run(cancellationToken);
        }
    }
}
