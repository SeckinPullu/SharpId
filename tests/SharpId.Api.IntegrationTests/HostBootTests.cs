using System.Net;
using SharpId.Api.IntegrationTests.Infrastructure;

namespace SharpId.Api.IntegrationTests;

public sealed class HostBootTests
{
    [Fact]
    public async Task Host_starts_without_a_database_and_answers_503_until_the_keys_load()
    {
        await using var factory = new SharpIdFactory(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "PostgreSql",
            ["Database:ConnectionString"] = ApiProcess.UnreachablePostgreSql,
            ["Database:AutoMigrate"] = "false",
            ["Logging:Database:Enabled"] = "false",
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/does-not-exist", TestContext.Current.CancellationToken);
        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }
}
