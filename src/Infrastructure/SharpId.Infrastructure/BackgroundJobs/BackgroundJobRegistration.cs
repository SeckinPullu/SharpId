using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace SharpId.Infrastructure.BackgroundJobs;

public static class BackgroundJobRegistration
{
    /// <summary>Registers token pruning, key rotation, secret rotation and log retention, each under its own lease.</summary>
    public static IServiceCollection AddBackgroundJobs(this IServiceCollection services) =>
        services
            .AddBackgroundJob<TokenPruningJob>()
            .AddBackgroundJob<KeyRotationJob>()
            .AddBackgroundJob<SecretRotationJob>()
            .AddBackgroundJob<LogRetentionJob>();

    /// <summary>Runs <typeparamref name="TJob"/> on every replica's schedule, one replica at a time.</summary>
    public static IServiceCollection AddBackgroundJob<TJob>(this IServiceCollection services)
        where TJob : class, IBackgroundJob
    {
        services.TryAddSingleton(BackgroundJobTimings.Default);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<JobLeases>();
        services.AddSingleton<TJob>();
        services.AddSingleton<IBackgroundJob>(provider => provider.GetRequiredService<TJob>());
        services.AddSingleton<IHostedService>(provider =>
            ActivatorUtilities.CreateInstance<BackgroundJobService>(provider, provider.GetRequiredService<TJob>()));

        return services;
    }
}
