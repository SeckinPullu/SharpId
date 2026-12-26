using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Options;
using SharpId.Application.Scopes;
using SharpId.Infrastructure.Caching;

namespace SharpId.Infrastructure.UnitTests.Caching;

public sealed class ScopeCachingTests
{
    private static readonly ScopeInfo OrdersInfo = new("orders", "Orders", "Read your orders");
    private static readonly ScopeDto Orders = new() { Name = "orders", DisplayName = "Orders", Description = "Read your orders", Resources = ["orders-api"] };

    private readonly IScopeDirectory _directory = Substitute.For<IScopeDirectory>();
    private readonly IScopeRegistry _registry = Substitute.For<IScopeRegistry>();
    private readonly IDistributedCache _store = new MemoryDistributedCache(Microsoft.Extensions.Options.Options.Create(new MemoryDistributedCacheOptions()));
    private readonly CachingScopeDirectory _cachedDirectory;
    private readonly CachingScopeRegistry _cachedRegistry;

    public ScopeCachingTests()
    {
        var cache = Cache(_store);
        _cachedDirectory = new CachingScopeDirectory(_directory, cache);
        _cachedRegistry = new CachingScopeRegistry(_registry, cache);
        _directory.FindAsync("orders", Arg.Any<CancellationToken>()).Returns(OrdersInfo);
        _registry.FindAsync("orders", Arg.Any<CancellationToken>()).Returns(Orders);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string> Writes => new("create", "update", "delete");

    [Fact]
    public async Task A_scope_is_read_once_while_cached_under_its_versioned_key()
    {
        await _cachedDirectory.FindAsync("orders", Cancellation);
        var scope = await _cachedDirectory.FindAsync("orders", Cancellation);

        Assert.Equal(OrdersInfo, scope);
        await _directory.Received(1).FindAsync("orders", Arg.Any<CancellationToken>());
        Assert.NotNull(await _store.GetAsync("v1:scope:orders", Cancellation));
    }

    [Fact]
    public async Task An_unknown_scope_is_read_every_time_and_never_cached()
    {
        await _cachedDirectory.FindAsync("nothing", Cancellation);
        await _cachedDirectory.FindAsync("nothing", Cancellation);

        await _directory.Received(2).FindAsync("nothing", Arg.Any<CancellationToken>());
        Assert.Null(await _store.GetAsync("v1:scope:nothing", Cancellation));
    }

    [Fact]
    public async Task Registry_reads_for_the_admin_api_go_to_the_store_every_time()
    {
        await _cachedRegistry.FindAsync("orders", Cancellation);
        var scope = await _cachedRegistry.FindAsync("orders", Cancellation);

        Assert.Equivalent(Orders, scope);
        await _registry.Received(2).FindAsync("orders", Arg.Any<CancellationToken>());
        Assert.Null(await _store.GetAsync("v1:scope:orders", Cancellation));
    }

    [Fact]
    public async Task Scopes_and_resources_read_for_security_decisions_go_to_the_store_every_time()
    {
        _registry.FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([Orders]);
        _registry.HasResourceAsync("orders-api", Arg.Any<CancellationToken>()).Returns(true, false);

        await _cachedRegistry.FindManyAsync(["orders"], Cancellation);
        Assert.Equal([Orders], await _cachedRegistry.FindManyAsync(["orders"], Cancellation));
        Assert.True(await _cachedRegistry.HasResourceAsync("orders-api", Cancellation));
        Assert.False(await _cachedRegistry.HasResourceAsync("orders-api", Cancellation));

        await _registry.Received(2).FindManyAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>());
        Assert.Null(await _store.GetAsync("v1:scope:orders", Cancellation));
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task Every_write_drops_the_cached_scope(string write)
    {
        await _cachedDirectory.FindAsync("orders", Cancellation);

        await WriteAsync(write);
        await _cachedDirectory.FindAsync("orders", Cancellation);

        await _directory.Received(2).FindAsync("orders", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_write_returns_the_result_of_the_registry()
    {
        _registry.DeleteAsync("orders", Arg.Any<CancellationToken>()).Returns(false);

        Assert.False(await _cachedRegistry.DeleteAsync("orders", Cancellation));
    }

    [Fact]
    public async Task A_failing_cache_reads_the_directory_and_lets_writes_succeed()
    {
        var store = Substitute.For<IDistributedCache>();
        store.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));
        store.RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));
        _registry.UpdateAsync(Orders, Arg.Any<CancellationToken>()).Returns(true);
        var cache = Cache(store);

        var scope = await new CachingScopeDirectory(_directory, cache).FindAsync("orders", Cancellation);
        var updated = await new CachingScopeRegistry(_registry, cache).UpdateAsync(Orders, Cancellation);

        Assert.Equal(OrdersInfo, scope);
        Assert.True(updated);
    }

    [Fact]
    public async Task An_unreadable_entry_counts_as_a_miss()
    {
        await _store.SetAsync("v1:scope:orders", "not json"u8.ToArray(), Cancellation);

        var scope = await _cachedDirectory.FindAsync("orders", Cancellation);

        Assert.Equal(OrdersInfo, scope);
        await _directory.Received(1).FindAsync("orders", Arg.Any<CancellationToken>());
    }

    private static DistributedCacheService Cache(IDistributedCache store) =>
        new(store, Microsoft.Extensions.Options.Options.Create(new CacheOptions()), NullLogger<DistributedCacheService>.Instance);

    private Task WriteAsync(string write) => write switch
    {
        "create" => _cachedRegistry.TryCreateAsync(Orders, Cancellation),
        "update" => _cachedRegistry.UpdateAsync(Orders, Cancellation),
        "delete" => _cachedRegistry.DeleteAsync("orders", Cancellation),
        _ => throw new ArgumentOutOfRangeException(nameof(write)),
    };
}
