using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace SharpId.Infrastructure.Jobs
{
    internal sealed class DistributedCacheConsumer(IDistributedCache cache)
    {
        public Task<byte[]?> ReadAsync() => cache.GetAsync("key");
    }

    internal sealed class RedisConsumer
    {
        public ConfigurationOptions Configure() => ConfigurationOptions.Parse("redis:6379");
    }
}

namespace SharpId.Infrastructure.Caching
{
    internal sealed class FixtureCacheService(IDistributedCache cache)
    {
        public Task<byte[]?> ReadAsync() => cache.GetAsync("key");
    }
}
