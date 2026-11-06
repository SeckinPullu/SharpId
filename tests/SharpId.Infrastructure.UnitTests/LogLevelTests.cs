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

    private static Logger CreateLogger(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        return SharpIdLogging.ApplyDefaultsAndSettings(new LoggerConfiguration(), configuration).CreateLogger();
    }
}
