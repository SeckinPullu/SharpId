using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Clients;
using SharpId.Application.Options;
using SharpId.Infrastructure.Caching;

namespace SharpId.Infrastructure.UnitTests.Caching;

public sealed class ClientCachingTests
{
    private static readonly ClientDto Web = new() { ClientId = "web" };

    private readonly IClientDirectory _directory = Substitute.For<IClientDirectory>();
    private readonly IClientRegistry _registry = Substitute.For<IClientRegistry>();
    private readonly CachingClientDirectory _cachedDirectory;
    private readonly CachingClientRegistry _cachedRegistry;

    public ClientCachingTests()
    {
        var cache = new DistributedCacheService(
            new MemoryDistributedCache(Microsoft.Extensions.Options.Options.Create(new MemoryDistributedCacheOptions())),
            Microsoft.Extensions.Options.Options.Create(new CacheOptions()),
            NullLogger<DistributedCacheService>.Instance);
        _cachedDirectory = new CachingClientDirectory(_directory, cache);
        _cachedRegistry = new CachingClientRegistry(_registry, cache);
        _directory.FindAsync("web", Arg.Any<CancellationToken>()).Returns(new ClientInfo("web", "Web", ConsentType.Explicit));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string> Writes => new("create", "update", "secret", "delete");

    [Fact]
    public async Task A_client_is_read_once_while_cached()
    {
        await _cachedDirectory.FindAsync("web", Cancellation);
        var client = await _cachedDirectory.FindAsync("web", Cancellation);

        Assert.Equal(new ClientInfo("web", "Web", ConsentType.Explicit), client);
        await _directory.Received(1).FindAsync("web", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_unknown_client_is_read_every_time()
    {
        await _cachedDirectory.FindAsync("nobody", Cancellation);
        await _cachedDirectory.FindAsync("nobody", Cancellation);

        await _directory.Received(2).FindAsync("nobody", Arg.Any<CancellationToken>());
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task Every_write_drops_the_cached_client(string write)
    {
        await _cachedDirectory.FindAsync("web", Cancellation);

        await WriteAsync(write);
        await _cachedDirectory.FindAsync("web", Cancellation);

        await _directory.Received(2).FindAsync("web", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_write_returns_the_result_of_the_registry()
    {
        _registry.UpdateAsync(Web, Arg.Any<CancellationToken>()).Returns(false);

        Assert.False(await _cachedRegistry.UpdateAsync(Web, Cancellation));
    }

    [Fact]
    public async Task A_failed_write_keeps_the_cached_client()
    {
        _registry.UpdateAsync(Web, Arg.Any<CancellationToken>()).Returns<bool>(_ => throw new InvalidOperationException("conflict"));
        await _cachedDirectory.FindAsync("web", Cancellation);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _cachedRegistry.UpdateAsync(Web, Cancellation));
        await _cachedDirectory.FindAsync("web", Cancellation);

        await _directory.Received(1).FindAsync("web", Arg.Any<CancellationToken>());
    }

    private Task WriteAsync(string write) => write switch
    {
        "create" => _cachedRegistry.TryCreateAsync(Web, secret: null, Cancellation),
        "update" => _cachedRegistry.UpdateAsync(Web, Cancellation),
        "secret" => _cachedRegistry.SetSecretAsync("web", "secret", Cancellation),
        "delete" => _cachedRegistry.DeleteAsync("web", Cancellation),
        _ => throw new ArgumentOutOfRangeException(nameof(write)),
    };
}
