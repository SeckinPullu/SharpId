using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.ClientMetadata;
using SharpId.Application.Clients;
using SharpId.Application.Options;
using SharpId.Infrastructure.Caching;

namespace SharpId.Infrastructure.UnitTests.Caching;

public sealed class ClientCachingTests
{
    private static readonly ClientDto Web = new() { ClientId = "web" };

    private readonly IClientDirectory _directory = Substitute.For<IClientDirectory>();
    private readonly IClientRegistry _registry = Substitute.For<IClientRegistry>();
    private readonly DistributedCacheService _cache;
    private readonly CachingClientDirectory _cachedDirectory;
    private readonly CachingClientRegistry _cachedRegistry;

    public ClientCachingTests()
    {
        _cache = new DistributedCacheService(
            new MemoryDistributedCache(Microsoft.Extensions.Options.Options.Create(new MemoryDistributedCacheOptions())),
            Microsoft.Extensions.Options.Options.Create(new CacheOptions()),
            NullLogger<DistributedCacheService>.Instance);
        _cachedDirectory = new CachingClientDirectory(_directory, _cache);
        _cachedRegistry = new CachingClientRegistry(_registry, _cache);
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

    [Fact]
    public async Task Saving_a_metadata_client_drops_the_cached_client_and_reading_one_never_uses_the_cache()
    {
        var store = Substitute.For<IMetadataClientStore>();
        var cachedStore = new CachingMetadataClientStore(store, _cache);
        var client = new StoredMetadataClient(new ClientMetadataDocument("Web", [], IsNative: false), default, default);
        await _cachedDirectory.FindAsync("web", Cancellation);

        await cachedStore.SaveAsync("web", client, mayCreate: true, Cancellation);
        await _cachedDirectory.FindAsync("web", Cancellation);
        await cachedStore.FindAsync("web", Cancellation);
        await cachedStore.FindAsync("web", Cancellation);

        await _directory.Received(2).FindAsync("web", Arg.Any<CancellationToken>());
        await store.Received(2).FindAsync("web", Arg.Any<CancellationToken>());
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
    public async Task A_failing_cache_reads_the_directory_and_lets_writes_succeed()
    {
        var store = Substitute.For<IDistributedCache>();
        store.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));
        store.RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));
        var cache = new DistributedCacheService(
            store, Microsoft.Extensions.Options.Options.Create(new CacheOptions()), NullLogger<DistributedCacheService>.Instance);
        _registry.UpdateAsync(Web, Arg.Any<CancellationToken>()).Returns(true);

        var client = await new CachingClientDirectory(_directory, cache).FindAsync("web", Cancellation);
        var updated = await new CachingClientRegistry(_registry, cache).UpdateAsync(Web, Cancellation);

        Assert.Equal(new ClientInfo("web", "Web", ConsentType.Explicit), client);
        Assert.True(updated);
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
