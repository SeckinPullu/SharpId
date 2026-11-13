using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Persistence;
using SharpId.Domain.Entities;
using SharpId.Infrastructure.OpenIdConnect;

namespace SharpId.Infrastructure.UnitTests;

public sealed class ServerKeyLoaderTests
{
    private readonly IServerKeyRepository _repository = Substitute.For<IServerKeyRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ServerKeyRing _ring = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Missing_keys_are_created_once_and_loaded()
    {
        var created = new List<ServerKey>();
        await _repository.AddAsync(Arg.Do<ServerKey>(created.Add), Arg.Any<CancellationToken>());
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([], created);

        using var loader = CreateLoader();
        await loader.StartAsync(Cancellation);

        Assert.True(_ring.IsLoaded);
        Assert.Equal([ServerKeyPurpose.Signing, ServerKeyPurpose.Encryption], created.Select(key => key.Purpose));
        Assert.All(created, key => Assert.Equal(1, key.Generation));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Existing_keys_are_loaded_without_creating_any()
    {
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns(Keys());

        using var loader = CreateLoader();
        await loader.StartAsync(Cancellation);

        Assert.True(_ring.IsLoaded);
        await _repository.DidNotReceiveWithAnyArgs().AddAsync(default!, Cancellation);
    }

    [Fact]
    public async Task Losing_the_race_to_another_replica_loads_the_winners_keys()
    {
        var winners = Keys();
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([], winners);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new UniqueConstraintViolationException());

        using var loader = CreateLoader();
        await loader.StartAsync(Cancellation);

        Assert.True(_ring.IsLoaded);
        Assert.Equal(winners[0].Id.ToString("N"), _ring.SigningCredentials.Key.KeyId);
    }

    [Fact]
    public async Task A_missing_purpose_is_created_even_when_another_has_several_generations()
    {
        var signing = ServerKeyMaterial.Generate(ServerKeyPurpose.Signing);
        var newerSigning = ServerKey.Create(
            ServerKeyPurpose.Signing, 2, ServerKeyMaterial.SigningAlgorithm, ServerKeyMaterial.Generate(ServerKeyPurpose.Signing).Material);
        var stored = new List<ServerKey> { signing, newerSigning };
        var created = new List<ServerKey>();
        await _repository.AddAsync(Arg.Do<ServerKey>(key => { created.Add(key); stored.Add(key); }), Arg.Any<CancellationToken>());
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([signing, newerSigning], stored);

        using var loader = CreateLoader();
        await loader.StartAsync(Cancellation);

        Assert.True(_ring.IsLoaded);
        Assert.Equal([ServerKeyPurpose.Encryption], created.Select(key => key.Purpose));
    }

    [Fact]
    public async Task The_newest_generation_of_each_purpose_is_used()
    {
        var keys = Keys();
        var newer = ServerKey.Create(
            ServerKeyPurpose.Signing, 2, ServerKeyMaterial.SigningAlgorithm, ServerKeyMaterial.Generate(ServerKeyPurpose.Signing).Material);
        _repository.ListAsync(Arg.Any<CancellationToken>()).Returns([.. keys, newer]);

        using var loader = CreateLoader();
        await loader.StartAsync(Cancellation);

        Assert.Equal(newer.Id.ToString("N"), _ring.SigningCredentials.Key.KeyId);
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

    private static List<ServerKey> Keys() =>
        [ServerKeyMaterial.Generate(ServerKeyPurpose.Signing), ServerKeyMaterial.Generate(ServerKeyPurpose.Encryption)];

    private ServerKeyLoader CreateLoader()
    {
        var services = new ServiceCollection()
            .AddScoped(_ => _repository)
            .AddScoped(_ => _unitOfWork)
            .BuildServiceProvider();

        return new ServerKeyLoader(services.GetRequiredService<IServiceScopeFactory>(), _ring, NullLogger<ServerKeyLoader>.Instance);
    }
}
