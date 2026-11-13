using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using SharpId.Infrastructure.Logging;

namespace SharpId.Infrastructure.UnitTests;

public sealed class LogLevelTests
{
    [Theory]
    [InlineData("SharpId.Services", LogEventLevel.Information, true)]
    [InlineData("SharpId.Services", LogEventLevel.Debug, false)]
    [InlineData("Microsoft.AspNetCore", LogEventLevel.Information, false)]
    [InlineData("Microsoft.AspNetCore", LogEventLevel.Warning, true)]
    [InlineData("System.Net.Http", LogEventLevel.Information, false)]
    [InlineData("System.Net.Http", LogEventLevel.Warning, true)]
    [InlineData("OpenIddict.Server.OpenIddictServerDispatcher", LogEventLevel.Information, false)]
    [InlineData("OpenIddict.Server.OpenIddictServerDispatcher", LogEventLevel.Warning, true)]
    public void Default_levels_apply_without_configuration(string category, LogEventLevel level, bool enabled)
    {
        using var logger = CreateLogger([]);

        Assert.Equal(enabled, logger.ForContext(Constants.SourceContextPropertyName, category).IsEnabled(level));
    }

    [Fact]
    public void Configuration_overrides_the_defaults()
    {
        using var logger = CreateLogger(new Dictionary<string, string?>
        {
            ["Serilog:MinimumLevel:Default"] = "Debug",
            ["Serilog:MinimumLevel:Override:Microsoft"] = "Information",
        });

        Assert.True(logger.ForContext(Constants.SourceContextPropertyName, "SharpId.Services").IsEnabled(LogEventLevel.Debug));
        Assert.True(logger.ForContext(Constants.SourceContextPropertyName, "Microsoft.AspNetCore").IsEnabled(LogEventLevel.Information));
    }

    [Theory]
    [InlineData("NoXMLEncryptorConfiguredKeyMayBePersistedToStorageInUnencryptedForm", false)]
    [InlineData("SomeOtherWarning", true)]
    public void Only_the_unencrypted_key_warning_of_data_protection_is_dropped(string eventName, bool written)
    {
        var sink = new CollectingSink();
        var configuration = new ConfigurationBuilder().Build();
        using var logger = SharpIdLogging.ApplyDefaultsAndSettings(new LoggerConfiguration(), configuration).WriteTo.Sink(sink).CreateLogger();
        var eventId = new StructureValue([new LogEventProperty("Id", new ScalarValue(35)), new LogEventProperty("Name", new ScalarValue(eventName))]);

        logger.Write(new LogEvent(
            DateTimeOffset.UtcNow, LogEventLevel.Warning, null, MessageTemplate.Empty, [new LogEventProperty("EventId", eventId)]));

        Assert.Equal(written, sink.Events.Count == 1);
    }

    private static Logger CreateLogger(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        return SharpIdLogging.ApplyDefaultsAndSettings(new LoggerConfiguration(), configuration).CreateLogger();
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
