using Microsoft.Extensions.DependencyInjection;

namespace SharpId.Infrastructure.Bootstrap;

public static class BootstrapRegistration
{
    /// <summary>Runs the bootstrap at startup; register it after persistence and before the OpenID Connect server.</summary>
    public static IServiceCollection AddBootstrap(this IServiceCollection services) =>
        services.AddHostedService<BootstrapHostedService>();
}
