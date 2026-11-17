using Microsoft.Extensions.Caching.Distributed;

namespace SharpId.Infrastructure.Jobs
{
    internal sealed class DistributedCacheConsumer(IDistributedCache cache)
    {
        public Task<byte[]?> ReadAsync() => cache.GetAsync("key");
    }
}

namespace SharpId.Infrastructure.Caching
{
    internal sealed class FixtureCacheService(IDistributedCache cache)
    {
        public Task<byte[]?> ReadAsync() => cache.GetAsync("key");
    }
}
