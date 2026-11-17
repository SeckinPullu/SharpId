namespace SharpId.Application.Abstractions.Caching;

/// <summary>Caches re-readable values; a failing cache behaves like an empty one.</summary>
/// <remarks>Personal data, secrets, tokens and security state never go in, since the cache is not encrypted.</remarks>
public interface ICacheService
{
    /// <summary>The cached value, or the result of <paramref name="factory"/>, which is stored unless it is null.</summary>
    Task<T?> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T?>> factory, CancellationToken cancellationToken = default)
        where T : class;

    Task RemoveAsync(string key, CancellationToken cancellationToken = default);
}
