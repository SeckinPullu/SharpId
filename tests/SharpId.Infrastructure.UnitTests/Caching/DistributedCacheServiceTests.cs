using System.Text;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Options;
using SharpId.Infrastructure.Caching;

namespace SharpId.Infrastructure.UnitTests.Caching;

public sealed class DistributedCacheServiceTests
{
    private static readonly ClientInfo Client = new("web", "Web", ConsentType.Explicit);

    private readonly MemoryDistributedCache _memory = new(Microsoft.Extensions.Options.Options.Create(new MemoryDistributedCacheOptions()));
    private int _loads;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_miss_loads_the_value_and_later_reads_come_from_the_cache()
    {
        var cache = Service(_memory);

        var first = await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);
        var second = await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        Assert.Equal(Client, first);
        Assert.Equal(Client, second);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task Entries_are_versioned_json_that_expires_after_the_entry_lifetime()
    {
        var store = Substitute.For<IDistributedCache>();
        var cache = Service(store, TimeSpan.FromSeconds(42));

        await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        await store.Received(1).SetAsync(
            "v1:client:web",
            Arg.Is<byte[]>(bytes => Encoding.UTF8.GetString(bytes).Contains("\"consentType\":0", StringComparison.Ordinal)),
            Arg.Is<DistributedCacheEntryOptions>(entry => entry.AbsoluteExpirationRelativeToNow == TimeSpan.FromSeconds(42)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_null_value_is_not_cached()
    {
        var cache = Service(_memory);

        Assert.Null(await cache.GetOrCreateAsync("client:gone", Load<ClientInfo>(null), Cancellation));
        Assert.Null(await cache.GetOrCreateAsync("client:gone", Load<ClientInfo>(null), Cancellation));

        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task Removing_an_entry_makes_the_next_read_load_again()
    {
        var cache = Service(_memory);
        await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        await cache.RemoveAsync("client:web", Cancellation);
        await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        Assert.Equal(2, _loads);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"clientId\":\"web\"}")]
    [InlineData("{\"clientId\":null,\"displayName\":\"Web\",\"consentType\":0}")]
    public async Task An_unreadable_entry_counts_as_a_miss(string stored)
    {
        await _memory.SetAsync("v1:client:web", Encoding.UTF8.GetBytes(stored), Cancellation);

        var value = await Service(_memory).GetOrCreateAsync("client:web", Load(Client), Cancellation);

        Assert.Equal(Client, value);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task A_failing_cache_falls_back_to_the_source()
    {
        var store = Substitute.For<IDistributedCache>();
        store.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));
        store.SetAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<DistributedCacheEntryOptions>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("down"));
        store.RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));
        var cache = Service(store);

        var value = await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);
        await cache.RemoveAsync("client:web", Cancellation);

        Assert.Equal(Client, value);
    }

    [Fact]
    public async Task A_failed_read_skips_the_write()
    {
        var store = Substitute.For<IDistributedCache>();
        store.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));

        await Service(store).GetOrCreateAsync("client:web", Load(Client), Cancellation);

        await store.DidNotReceiveWithAnyArgs().SetAsync(default!, default!, default!, Cancellation);
    }

    [Fact]
    public async Task Cancellation_is_not_mistaken_for_a_cache_failure()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var store = Substitute.For<IDistributedCache>();
        store.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new OperationCanceledException(cancelled.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service(store).GetOrCreateAsync("client:web", Load(Client), cancelled.Token));
        Assert.Equal(0, _loads);
    }

    private static DistributedCacheService Service(IDistributedCache store, TimeSpan? lifetime = null) =>
        new(
            store,
            Microsoft.Extensions.Options.Options.Create(new CacheOptions { EntryLifetime = lifetime ?? TimeSpan.FromMinutes(5) }),
            NullLogger<DistributedCacheService>.Instance);

    private Func<CancellationToken, Task<T?>> Load<T>(T? value)
        where T : class =>
        _ =>
        {
            _loads++;

            return Task.FromResult(value);
        };
}
