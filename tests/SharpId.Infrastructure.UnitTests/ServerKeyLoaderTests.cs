using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenIddict.Server;
using OpenIddict.Validation;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Options;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.OpenIdConnect;
using SharpId.Infrastructure.Security;

namespace SharpId.Infrastructure.UnitTests;

public sealed class ServerKeyLoaderTests
{
    private readonly IServerKeyRepository _repository = Substitute.For<IServerKeyRepository>();
    private readonly ISecretRotationRepository _rotations = Substitute.For<ISecretRotationRepository>();
    private readonly IHostApplicationLifetime _lifetime = Substitute.For<IHostApplicationLifetime>();
    private readonly ServerKeyRing _ring = new();

    public ServerKeyLoaderTests() =>
        _rotations.FindAsync(Arg.Any<CancellationToken>()).Returns((SecretRotation?)null);

    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Keys_are_loaded_during_startup_when_the_database_answers()
    {
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns(TestServerKeys.Fresh(DateTimeOffset.UtcNow));

        using var loader = CreateLoader();
        await loader.StartAsync(Cancellation);
        await loader.StopAsync(Cancellation);

        Assert.True(_ring.IsLoaded);
    }

    [Fact]
    public async Task A_failing_database_leaves_the_ring_empty_without_failing_startup()
    {
        _repository.ListAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("database down"));

        using var loader = CreateLoader();
        await loader.StartAsync(Cancellation);
        await loader.StopAsync(Cancellation);

        Assert.False(_ring.IsLoaded);
    }

    [Fact]
    public async Task Stopping_after_the_host_disposed_the_loader_does_not_throw()
    {
        // WebApplicationFactory stops the host again after Program's RunAsync has stopped and disposed it.
        _repository.ListAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("database down"));
        var loader = CreateLoader();
        await loader.StartAsync(Cancellation);
        await loader.StopAsync(Cancellation);
        loader.Dispose();

        await loader.StopAsync(Cancellation);
    }

    [Fact]
    public async Task Secrets_that_cannot_read_the_stored_data_stop_startup_before_the_keys_load()
    {
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns(TestServerKeys.Fresh(DateTimeOffset.UtcNow));
        _rotations.FindAsync(Arg.Any<CancellationToken>())
            .Returns(SecretRotation.CreateCompleted(DerivedKeys.HexIdOf(TestSecrets.Other), [], DateTimeOffset.UtcNow));

        using var loader = CreateLoader();

        await Assert.ThrowsAsync<SecretMismatchException>(() => loader.StartAsync(Cancellation));
        Assert.False(_ring.IsLoaded);
        await _repository.DidNotReceive().ListAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Matching_secrets_let_the_keys_load()
    {
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns(TestServerKeys.Fresh(DateTimeOffset.UtcNow));
        _rotations.FindAsync(Arg.Any<CancellationToken>())
            .Returns(SecretRotation.CreateCompleted(DerivedKeys.HexIdOf(TestSecrets.Primary), [], DateTimeOffset.UtcNow));

        using var loader = CreateLoader();
        await loader.StartAsync(Cancellation);
        await loader.StopAsync(Cancellation);

        Assert.True(_ring.IsLoaded);
    }

    [Fact]
    public async Task A_database_failing_the_secret_check_is_retried_and_the_keys_load_once_it_answers()
    {
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns(TestServerKeys.Fresh(DateTimeOffset.UtcNow));
        _rotations.FindAsync(Arg.Any<CancellationToken>()).Returns(
            _ => Task.FromException<SecretRotation?>(new InvalidOperationException("database down")),
            _ => Task.FromResult<SecretRotation?>(SecretRotation.CreateCompleted(DerivedKeys.HexIdOf(TestSecrets.Primary), [], DateTimeOffset.UtcNow)));
        var time = new FakeTimeProvider();

        using var loader = CreateLoader(time);
        await loader.StartAsync(Cancellation);
        Assert.False(_ring.IsLoaded);

        time.Advance(ServerKeyLoader.RetryDelay);
        await _ring.WhenLoaded.WaitAsync(WaitTimeout, Cancellation);
        await loader.StopAsync(Cancellation);

        _lifetime.DidNotReceive().StopApplication();
    }

    [Fact]
    public async Task Secrets_found_wrong_on_a_retry_after_startup_stop_the_application_with_a_failing_exit_code()
    {
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns(TestServerKeys.Fresh(DateTimeOffset.UtcNow));
        _rotations.FindAsync(Arg.Any<CancellationToken>()).Returns(
            _ => Task.FromException<SecretRotation?>(new InvalidOperationException("database down")),
            _ => Task.FromResult<SecretRotation?>(SecretRotation.CreateCompleted(DerivedKeys.HexIdOf(TestSecrets.Other), [], DateTimeOffset.UtcNow)));
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _lifetime.When(lifetime => lifetime.StopApplication()).Do(_ => stopped.TrySetResult());
        var time = new FakeTimeProvider();
        var exitCode = Environment.ExitCode;

        try
        {
            using var loader = CreateLoader(time);
            await loader.StartAsync(Cancellation);

            time.Advance(ServerKeyLoader.RetryDelay);
            await stopped.Task.WaitAsync(WaitTimeout, Cancellation);
            await loader.StopAsync(Cancellation);

            Assert.Equal(1, Environment.ExitCode);
            Assert.False(_ring.IsLoaded);
            await _repository.DidNotReceive().ListAsync(Arg.Any<CancellationToken>());
        }
        finally
        {
            // The exit code belongs to the test process, which must not fail because of this test.
            Environment.ExitCode = exitCode;
        }
    }

    private ServerKeyLoader CreateLoader(TimeProvider? time = null)
    {
        var services = new ServiceCollection()
            .AddScoped(_ => _repository)
            .AddScoped(_ => _rotations)
            .AddScoped(_ => Substitute.For<IUnitOfWork>())
            .BuildServiceProvider();
        var refresher = new ServerKeyRefresher(
            services.GetRequiredService<IServiceScopeFactory>(),
            _ring,
            new SigningCertificates(Options.Create(new KeyOptions()), TimeProvider.System),
            new OptionsCache<OpenIddictServerOptions>(),
            new OptionsCache<OpenIddictValidationOptions>(),
            TimeProvider.System,
            NullLogger<ServerKeyRefresher>.Instance);

        var guard = new SecretRotationGuard(services.GetRequiredService<IServiceScopeFactory>(), DerivedKeys.From(TestSecrets.Primary));

        return new ServerKeyLoader(refresher, guard, _ring, _lifetime, time ?? TimeProvider.System, NullLogger<ServerKeyLoader>.Instance);
    }
}
