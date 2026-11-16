using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenIddict.Server;
using OpenIddict.Validation;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Application.Options;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Infrastructure.UnitTests;

public sealed class ServerKeyLoaderTests
{
    private readonly IServerKeyRepository _repository = Substitute.For<IServerKeyRepository>();
    private readonly ServerKeyRing _ring = new();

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

    private ServerKeyLoader CreateLoader()
    {
        var services = new ServiceCollection()
            .AddScoped(_ => _repository)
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

        return new ServerKeyLoader(refresher, _ring, TimeProvider.System, NullLogger<ServerKeyLoader>.Instance);
    }
}
