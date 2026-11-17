using Testcontainers.Redis;

[assembly: AssemblyFixture(typeof(SharpId.Api.IntegrationTests.Infrastructure.RedisFixture))]

namespace SharpId.Api.IntegrationTests.Infrastructure;

/// <summary>One Redis for the test assembly; each test isolates its keys with its own instance name.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer _container = new RedisBuilder("redis:7-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public static string NewInstanceName() => "t" + Guid.NewGuid().ToString("N") + ":";

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}
