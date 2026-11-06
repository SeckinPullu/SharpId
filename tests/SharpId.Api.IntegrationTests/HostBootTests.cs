using System.Net;
using SharpId.Api.IntegrationTests.Infrastructure;

namespace SharpId.Api.IntegrationTests;

public sealed class HostBootTests
{
    [Fact]
    public async Task Host_starts_and_answers_requests_without_a_database()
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

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
