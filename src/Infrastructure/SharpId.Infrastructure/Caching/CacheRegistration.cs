using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SharpId.Application.Abstractions.Authorization;
using SharpId.Application.Abstractions.Caching;
using SharpId.Application.Abstractions.ClientMetadata;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Caching;

public static class CacheRegistration
{
    /// <summary>Registers <see cref="ICacheService"/> over the provider that <see cref="CacheOptions"/> selects.</summary>
    public static IServiceCollection AddCache(this IServiceCollection services)
    {
        services.AddSingleton<IValidateOptions<CacheOptions>, RedisConnectionStringValidator>();
        services.AddSingleton<IDistributedCache>(provider => CreateCache(provider.GetRequiredService<IOptions<CacheOptions>>().Value));
        services.AddSingleton<ICacheService, DistributedCacheService>();

        return services;
    }

    /// <summary>Wraps the registered client directory and registry so client reads are cached and writes drop them.</summary>
    public static IServiceCollection AddClientCaching(this IServiceCollection services)
    {
        Decorate<IClientDirectory>(services, (inner, cache) => new CachingClientDirectory(inner, cache));
        Decorate<IClientRegistry>(services, (inner, cache) => new CachingClientRegistry(inner, cache));
        Decorate<IMetadataClientStore>(services, (inner, cache) => new CachingMetadataClientStore(inner, cache));

        return services;
    }

    /// <summary>Wraps the registered scope directory and registry so scope reads are cached and writes drop them.</summary>
    public static IServiceCollection AddScopeCaching(this IServiceCollection services)
    {
        Decorate<IScopeDirectory>(services, (inner, cache) => new CachingScopeDirectory(inner, cache));
        Decorate<IScopeRegistry>(services, (inner, cache) => new CachingScopeRegistry(inner, cache));

        return services;
    }

    private static IDistributedCache CreateCache(CacheOptions options) => options.Provider switch
    {
        CacheProvider.Memory => new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
        CacheProvider.Redis => new RedisCache(Options.Create(new RedisCacheOptions
        {
            ConfigurationOptions = RedisConfiguration.Parse(options.ConnectionString!),
            InstanceName = options.InstanceName,
        })),
        _ => throw new InvalidOperationException($"Unsupported cache provider '{options.Provider}'."),
    };

    private static void Decorate<TService>(IServiceCollection services, Func<TService, ICacheService, TService> decorate)
        where TService : class
    {
        var registered = services.Last(descriptor => descriptor.ServiceType == typeof(TService));
        var implementation = registered.ImplementationType
            ?? throw new InvalidOperationException($"{typeof(TService).Name} must be registered by type to be cached.");

        services.Remove(registered);
        services.Add(new ServiceDescriptor(implementation, implementation, registered.Lifetime));
        services.Add(new ServiceDescriptor(
            typeof(TService),
            provider => decorate((TService)provider.GetRequiredService(implementation), provider.GetRequiredService<ICacheService>()),
            registered.Lifetime));
    }
}
