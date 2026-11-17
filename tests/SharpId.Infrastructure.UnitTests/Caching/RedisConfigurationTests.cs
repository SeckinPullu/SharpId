using System.Net;
using SharpId.Application.Options;
using SharpId.Infrastructure.Caching;
using StackExchange.Redis;

namespace SharpId.Infrastructure.UnitTests.Caching;

public sealed class RedisConfigurationTests
{
    [Fact]
    public void Redis_keeps_the_server_running_without_delays_while_it_is_down()
    {
        var options = RedisConfiguration.Parse("redis:6379");

        Assert.False(options.AbortOnConnectFail);
        Assert.Equal(500, options.AsyncTimeout);
        Assert.Same(BacklogPolicy.FailFast, options.BacklogPolicy);
        var endpoint = Assert.IsType<DnsEndPoint>(Assert.Single(options.EndPoints));
        Assert.Equal(("redis", 6379), (endpoint.Host, endpoint.Port));
    }

    [Fact]
    public void Settings_in_the_connection_string_win() =>
        Assert.Equal(2000, RedisConfiguration.Parse("redis:6379,asyncTimeout=2000").AsyncTimeout);

    [Theory]
    [InlineData("password=only")]
    [InlineData("redis:6379,Port=never-log-this")]
    public void A_malformed_connection_string_fails_validation_without_echoing_it(string connectionString)
    {
        var result = new RedisConnectionStringValidator().Validate(
            name: null, new CacheOptions { Provider = CacheProvider.Redis, ConnectionString = connectionString });

        Assert.True(result.Failed);
        Assert.Equal("ConnectionString is not a valid Redis connection string.", result.FailureMessage);
    }

    [Fact]
    public void The_memory_provider_skips_connection_string_validation() =>
        Assert.True(new RedisConnectionStringValidator().Validate(name: null, new CacheOptions { ConnectionString = "Port=1" }).Skipped);
}
