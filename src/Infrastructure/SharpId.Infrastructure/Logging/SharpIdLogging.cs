using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Core;
using Serilog.Debugging;
using Serilog.Events;
using Serilog.Formatting.Compact;
using SharpId.Application.Options;

namespace SharpId.Infrastructure.Logging;

public static class SharpIdLogging
{
    public static Logger CreateBootstrapLogger() =>
        new LoggerConfiguration().WriteTo.Console(new RenderedCompactJsonFormatter()).CreateLogger();

    public static IServiceCollection AddSharpIdLogging(this IServiceCollection services, IConfiguration configuration)
    {
        // A failing sink reports here instead of affecting requests.
        SelfLog.Enable(Console.Error);

        return services.AddSerilog(
            (provider, logger) =>
            {
                // The logger is built before the host validates options, and one error should name every bad setting.
                provider.GetRequiredService<IStartupValidator>().Validate();

                ApplyDefaultsAndSettings(logger, configuration)
                    .ReadFrom.Services(provider)
                    .Enrich.FromLogContext()
                    .WriteTo.Console(new RenderedCompactJsonFormatter());

                if (provider.GetRequiredService<IOptions<LoggingOptions>>().Value.Database.Enabled)
                {
                    DatabaseLogSink.AddTo(logger, provider.GetRequiredService<IOptions<DatabaseOptions>>().Value);
                }
            },
            preserveStaticLogger: true);
    }

    public static LoggerConfiguration ApplyDefaultsAndSettings(LoggerConfiguration logger, IConfiguration configuration) =>
        logger.MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)

            // OpenIddict logs whole requests and responses, codes and tokens included, below Warning.
            .MinimumLevel.Override("OpenIddict", LogEventLevel.Warning)
            .Filter.ByExcluding(IsUnencryptedKeyWarning)
            .ReadFrom.Configuration(configuration);

    // Data Protection warns that its keys are stored unencrypted, but the database column holding them is encrypted.
    private static bool IsUnencryptedKeyWarning(LogEvent logEvent) =>
        logEvent.Properties.TryGetValue("EventId", out var eventId)
        && eventId is StructureValue structure
        && structure.Properties.Any(property =>
            property is { Name: "Name", Value: ScalarValue { Value: UnencryptedKeyWarning } });

    private const string UnencryptedKeyWarning = "NoXMLEncryptorConfiguredKeyMayBePersistedToStorageInUnencryptedForm";
}
