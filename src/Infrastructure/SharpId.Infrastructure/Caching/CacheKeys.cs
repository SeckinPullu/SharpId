namespace SharpId.Infrastructure.Caching;

/// <summary>The keys of cached values, without the version and instance prefixes the cache adds.</summary>
internal static class CacheKeys
{
    public static string Client(string clientId) => "client:" + clientId;

    public static string Scope(string name) => "scope:" + name;
}
