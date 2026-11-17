using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Caching;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Caching;

/// <summary>Stores JSON in the configured distributed cache and falls back to the source when the cache fails.</summary>
internal sealed class DistributedCacheService(
    IDistributedCache cache,
    IOptions<CacheOptions> options,
    ILogger<DistributedCacheService> logger) : ICacheService
{
    // Bumped when a cached shape changes, so replicas of different versions never read each other's entries.
    private const string KeyVersion = "v1:";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public async Task<T?> GetOrCreateAsync<T>(
        string key, Func<CancellationToken, Task<T?>> factory, CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(factory);

        var cacheKey = KeyVersion + key;
        var (cached, reachable) = await ReadAsync<T>(cacheKey, cancellationToken);

        if (cached is not null)
        {
            return cached;
        }

        var value = await factory(cancellationToken);

        // A cache that just failed a read would fail the write too, and log it a second time.
        if (value is not null && reachable)
        {
            await WriteAsync(cacheKey, value, cancellationToken);
        }

        return value;
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        var cacheKey = KeyVersion + key;

        try
        {
            await cache.RemoveAsync(cacheKey, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Removing cache entry {CacheKey} failed; it expires within its lifetime", cacheKey);
        }
    }

    private async Task<(T? Value, bool Reachable)> ReadAsync<T>(string key, CancellationToken cancellationToken)
        where T : class
    {
        byte[]? bytes;

        try
        {
            bytes = await cache.GetAsync(key, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Reading cache entry {CacheKey} failed; reading from the source", key);

            return (null, false);
        }

        if (bytes is null)
        {
            return (null, true);
        }

        try
        {
            return (JsonSerializer.Deserialize<T>(bytes, SerializerOptions), true);
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "Cache entry {CacheKey} is unreadable; reading from the source", key);

            return (null, true);
        }
    }

    private async Task WriteAsync<T>(string key, T value, CancellationToken cancellationToken)
    {
        var entry = new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = options.Value.EntryLifetime };

        try
        {
            await cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(value, SerializerOptions), entry, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Writing cache entry {CacheKey} failed", key);
        }
    }
}
