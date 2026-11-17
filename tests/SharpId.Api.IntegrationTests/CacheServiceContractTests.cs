using System.Text;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using SharpId.Api.IntegrationTests.Infrastructure;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Caching;
using SharpId.Application.Options;
using SharpId.Infrastructure.Caching;

namespace SharpId.Api.IntegrationTests;

/// <summary>The behaviour every cache provider shares, run against each of them.</summary>
public abstract class CacheServiceContractTests
{
    private static readonly ClientInfo Client = new("web", "Web", ConsentType.Implicit);

    private readonly string _instanceName = RedisFixture.NewInstanceName();
    private int _loads;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    protected abstract void UseProvider(CacheOptions options);

    [Fact]
    public async Task A_miss_loads_once_and_later_reads_come_from_the_cache()
    {
        await using var services = Build();
        var cache = services.GetRequiredService<ICacheService>();

        await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);
        var cached = await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        Assert.Equal(Client, cached);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task A_null_value_is_not_cached()
    {
        await using var services = Build();
        var cache = services.GetRequiredService<ICacheService>();

        await cache.GetOrCreateAsync("client:gone", Load<ClientInfo>(null), Cancellation);
        await cache.GetOrCreateAsync("client:gone", Load<ClientInfo>(null), Cancellation);

        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task A_removed_entry_is_loaded_again()
    {
        await using var services = Build();
        var cache = services.GetRequiredService<ICacheService>();
        await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        await cache.RemoveAsync("client:web", Cancellation);
        await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task An_entry_expires_after_the_entry_lifetime()
    {
        await using var services = Build(options => options.EntryLifetime = TimeSpan.FromSeconds(1));
        var cache = services.GetRequiredService<ICacheService>();
        await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        await Task.Delay(TimeSpan.FromSeconds(2), Cancellation);
        await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task An_unreadable_entry_counts_as_a_miss_and_is_replaced()
    {
        await using var services = Build();
        var cache = services.GetRequiredService<ICacheService>();
        await services.GetRequiredService<IDistributedCache>().SetAsync("v1:client:web", Encoding.UTF8.GetBytes("{"), Cancellation);

        var first = await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);
        var second = await cache.GetOrCreateAsync("client:web", Load(Client), Cancellation);

        Assert.Equal(Client, first);
        Assert.Equal(Client, second);
        Assert.Equal(1, _loads);
    }

    private ServiceProvider Build(Action<CacheOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<CacheOptions>().Configure(options =>
        {
            options.InstanceName = _instanceName;
            UseProvider(options);
            configure?.Invoke(options);
        });
        services.AddCache();

        return services.BuildServiceProvider();
    }

    private Func<CancellationToken, Task<T?>> Load<T>(T? value)
        where T : class =>
        _ =>
        {
            Interlocked.Increment(ref _loads);

            return Task.FromResult(value);
        };
}

public sealed class MemoryCacheServiceContractTests : CacheServiceContractTests
{
    protected override void UseProvider(CacheOptions options) => options.Provider = CacheProvider.Memory;
}

public sealed class RedisCacheServiceContractTests(RedisFixture redis) : CacheServiceContractTests
{
    protected override void UseProvider(CacheOptions options)
    {
        options.Provider = CacheProvider.Redis;
        options.ConnectionString = redis.ConnectionString;
    }
}
