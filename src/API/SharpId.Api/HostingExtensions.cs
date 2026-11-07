using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using SharpId.Application.Options;
using SharpId.Infrastructure.Logging;
using SharpId.Infrastructure.Security;
using SharpId.Persistence.Context;

namespace SharpId.Api;

internal static class HostingExtensions
{
    private const string ReadyTag = "ready";

    public static WebApplicationBuilder AddSharpIdServices(this WebApplicationBuilder builder)
    {
        builder.Services
            .AddValidatedOptions<DatabaseOptions>(builder.Configuration, DatabaseOptions.SectionName)
            .AddValidatedOptions<ServerOptions>(builder.Configuration, ServerOptions.SectionName)
            .AddValidatedOptions<LoggingOptions>(builder.Configuration, LoggingOptions.SectionName)
            .AddValidatedOptions<EncryptionOptions>(builder.Configuration, EncryptionOptions.SectionName);

        builder.Services.AddSharpIdLogging(builder.Configuration);
        builder.Services.AddFieldEncryption();
        builder.Services.AddPersistence();
        builder.Services.AddHealthChecks().AddDatabaseCheck(ReadyTag);
        builder.Services.AddControllersWithViews();

        return builder;
    }

    public static WebApplication UseSharpIdPipeline(this WebApplication app)
    {
        app.UseHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.UseHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) });
        app.MapControllers();
        app.Lifetime.ApplicationStarted.Register(() => WarnAboutInsecureSettings(app));

        return app;
    }

    private static void WarnAboutInsecureSettings(WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<ServerOptions>>().Value.RequireHttps)
        {
            app.Logger.LogWarning("Server:RequireHttps is off, which is safe for local development only");
        }
    }

    private static IServiceCollection AddValidatedOptions<TOptions>(
        this IServiceCollection services, IConfiguration configuration, string sectionName)
        where TOptions : class
    {
        services.AddOptions<TOptions>()
            .Bind(configuration.GetSection(sectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }
}
